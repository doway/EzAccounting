using EzAccounting.Core;

namespace EzAccounting.Tests;

/// <summary>每個測試各自的暫存資料夾，結束時刪除。路徑刻意包含中文與空白。</summary>
public sealed class TestDirectory : IDisposable
{
    public TestDirectory() => Directory.CreateDirectory(Path);

    public string Path { get; } =
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), "EzAccounting 測試", Ulid.NewUlid().ToString());

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose() => Directory.Delete(Path, recursive: true);
}
