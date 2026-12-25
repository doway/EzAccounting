using System.Runtime.InteropServices;

namespace EzAccounting.Desktop;

/// <summary>呼叫 macOS 系統框架需要的最少功能。只能在 macOS 上使用。</summary>
internal static unsafe partial class ObjectiveC
{
    private const string Library = "/usr/lib/libobjc.A.dylib";
    private const int BlockIsGlobal = 1 << 28;

    private static readonly nint GlobalBlockClass = NativeLibrary.GetExport(NativeLibrary.Load("/usr/lib/libSystem.B.dylib"), "_NSConcreteGlobalBlock");
    private static readonly BlockDescriptor* Descriptor = CreateDescriptor();

    [LibraryImport(Library, EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint Class(string name);

    [LibraryImport(Library, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint Selector(string name);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial nint SendCore(nint receiver, nint selector, nint first, nint second, nint third);

    [LibraryImport(Library, EntryPoint = "objc_autoreleasePoolPush")]
    private static partial nint PushPool();

    [LibraryImport(Library, EntryPoint = "objc_autoreleasePoolPop")]
    private static partial void PopPool(nint pool);

    /// <summary>傳送訊息。參數與回傳值只能是指標或整數，沒有用到的參數會被忽略。</summary>
    public static nint Send(nint receiver, string selector, nint first = 0, nint second = 0, nint third = 0) =>
        SendCore(receiver, Selector(selector), first, second, third);

    public static nint Text(string value)
    {
        var bytes = Marshal.StringToCoTaskMemUTF8(value);
        try
        {
            return Send(Class("NSString"), "stringWithUTF8String:", bytes);
        }
        finally
        {
            Marshal.FreeCoTaskMem(bytes);
        }
    }

    /// <summary>執行期間產生的暫時物件在結束時一起釋放。</summary>
    public static void InPool(Action action)
    {
        var pool = PushPool();
        try
        {
            action();
        }
        finally
        {
            PopPool(pool);
        }
    }

    /// <summary>呼叫以完成區塊回報結果的方法。</summary>
    /// <param name="start">收到區塊的指標後開始呼叫。</param>
    /// <param name="read">在系統的執行緒上讀取區塊的參數；參數中的物件離開後就不能再使用。</param>
    public static Task<T> CompleteAsync<T>(Action<nint> start, Func<nint, nint, T> read)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Action<nint, nint> callback = (first, second) =>
        {
            try
            {
                completion.TrySetResult(read(first, second));
            }
            catch (Exception exception)
            {
                // 例外不可以離開系統的回呼，否則整個程式會結束
                completion.TrySetException(exception);
            }
        };

        // 不釋放：呼叫結束後系統仍可能讀取區塊的標頭。每次只有幾十個位元組，次數也很少
        var block = (Block*)NativeMemory.AllocZeroed((nuint)sizeof(Block));
        *block = new Block
        {
            Class = GlobalBlockClass, Flags = BlockIsGlobal, Invoke = (nint)(delegate* unmanaged<Block*, nint, nint, void>)&Invoke,
            Descriptor = Descriptor, Callback = GCHandle.ToIntPtr(GCHandle.Alloc(callback)),
        };
        InPool(() => start((nint)block));
        return completion.Task;
    }

    [UnmanagedCallersOnly]
    private static void Invoke(Block* block, nint first, nint second)
    {
        var handle = GCHandle.FromIntPtr(block->Callback);
        var callback = (Action<nint, nint>)handle.Target!;
        handle.Free();
        callback(first, second);
    }

    private static BlockDescriptor* CreateDescriptor()
    {
        var descriptor = (BlockDescriptor*)NativeMemory.AllocZeroed((nuint)sizeof(BlockDescriptor));
        descriptor->Size = (nuint)sizeof(Block);
        return descriptor;
    }

    /// <summary>區塊在記憶體中的格式，定義於 Clang 的 Block Implementation Specification。</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Block
    {
        public nint Class;
        public int Flags;
        public int Reserved;
        public nint Invoke;
        public BlockDescriptor* Descriptor;
        public nint Callback;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlockDescriptor
    {
        public nuint Reserved;
        public nuint Size;
    }
}
