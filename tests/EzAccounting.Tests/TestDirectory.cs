using EzAccounting.Core;

namespace EzAccounting.Tests;

/// <summary>每個測試各自的暫存資料夾，結束時刪除。路徑刻意包含中文與空白。</summary>
public sealed class TestDirectory : IDisposable
{
    public TestDirectory() => Directory.CreateDirectory(Path);

    public string Path { get; } =
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), "EzAccounting 測試", Ulid.NewUlid().ToString());

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose() => Delete(Path);

    /// <summary>Windows 不允許刪除唯讀的檔案（例如附件），也不允許刪除背景工作（例如自動備份）還在使用的檔案。</summary>
    public static void Delete(string directory)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                foreach (var file in Directory.GetFiles(directory, "*", SearchOption.AllDirectories))
                {
                    System.IO.File.SetAttributes(file, FileAttributes.Normal);
                }

                Directory.Delete(directory, recursive: true);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException && OperatingSystem.IsWindows() && attempt < 50)
            {
                Thread.Sleep(100);
            }
        }
    }
}
