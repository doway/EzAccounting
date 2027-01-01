using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace EzAccounting.Desktop;

/// <summary>
/// 在 Windows，同一份資料只開啟一個程式，再次開啟時切換到原本的視窗；macOS 由系統處理。
/// 用具名事件而不用檔案，程式不正常結束時系統會自動清除。
/// </summary>
internal sealed partial class SingleInstance : IDisposable
{
    private const uint AnyProcess = 0xFFFFFFFF;

    private readonly EventWaitHandle? _opened;
    private RegisteredWaitHandle? _registration;

    private SingleInstance(EventWaitHandle? opened) => _opened = opened;

    /// <param name="dataDirectory">使用不同的資料位置時可以同時開啟。</param>
    /// <returns>已經開啟時為 null，並且已經通知原本的程式。</returns>
    public static SingleInstance? Start(string dataDirectory)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new SingleInstance(null);
        }

        EventWaitHandle opened;
        bool isFirst;
        try
        {
            opened = new EventWaitHandle(false, EventResetMode.AutoReset, Name(dataDirectory), out isFirst);
        }
        catch (UnauthorizedAccessException)
        {
            // 原本的程式以系統管理員身分執行，無法通知它。沒有反應會讓人以為壞了，所以照常開啟；資料庫本身可以同時使用
            return new SingleInstance(null);
        }

        if (isFirst)
        {
            return new SingleInstance(opened);
        }

        // 只有使用者剛操作的程式可以切換到最前面，要先把這個權利讓給原本的程式
        AllowSetForegroundWindow(AnyProcess);
        opened.Set();
        opened.Dispose();
        return null;
    }

    /// <param name="action">再次開啟時執行，不在介面的執行緒。視窗準備好之前的通知會保留到這時候。</param>
    public void OnOpenedAgain(Action action) =>
        _registration = _opened is null ? null : ThreadPool.RegisterWaitForSingleObject(_opened, (_, _) => action(), null, Timeout.Infinite, executeOnlyOnce: false);

    public void Dispose()
    {
        _registration?.Unregister(null);
        _opened?.Dispose();
    }

    /// <summary>檔案路徑不分大小寫，也可能太長，所以用雜湊。Local 是目前登入的使用者。</summary>
    private static string Name(string dataDirectory)
    {
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataDirectory)).ToUpperInvariant();
        return @"Local\EzAccounting-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)));
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(uint processId);
}
