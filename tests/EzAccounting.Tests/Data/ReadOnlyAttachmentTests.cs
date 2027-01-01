using EzAccounting.Data;

namespace EzAccounting.Tests.Data;

/// <summary>Windows 不能覆蓋或刪除唯讀的檔案，也不能取代使用中的檔案。</summary>
public sealed class ReadOnlyAttachmentTests : IDisposable
{
    private readonly TestLedger _book = new();
    private readonly TestDirectory _files = new();

    public void Dispose()
    {
        _book.Dispose();
        _files.Dispose();
    }

    [Fact]
    public void 同一個唯讀的檔案可以附上兩次()
    {
        var source = Source();
        File.SetAttributes(source, FileAttributes.ReadOnly);

        _book.Ledger.Attachments.AddToFiling(new(2026, 2), source);
        _book.Ledger.Attachments.AddToFiling(new(2026, 2), source);

        Assert.Single(Directory.GetFiles(Folder));
    }

    [Fact]
    public void 唯讀的附件損毀後重新附上會換回正確的內容()
    {
        var source = Source();
        _book.Ledger.Attachments.AddToFiling(new(2026, 2), source);
        var stored = Directory.GetFiles(Folder).Single();
        File.SetAttributes(stored, FileAttributes.Normal);
        File.WriteAllText(stored, "損毀");
        File.SetAttributes(stored, FileAttributes.ReadOnly);

        _book.Ledger.Attachments.AddToFiling(new(2026, 2), source);

        Assert.Equal("收據", File.ReadAllText(stored));
    }

    [Fact]
    public void 損毀的附件被其他程式占用時說明原因而且不留下暫存檔()
    {
        var source = Source();
        _book.Ledger.Attachments.AddToFiling(new(2026, 2), source);
        var stored = Directory.GetFiles(Folder).Single();
        File.SetAttributes(stored, FileAttributes.Normal);
        using (File.Open(stored, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            var exception = Assert.Throws<StorageException>(() => _book.Ledger.Attachments.AddToFiling(new(2026, 2), source));
            Assert.Equal(StorageError.AttachmentFailed, exception.Error);
        }

        Assert.Equal([stored], Directory.GetFiles(Folder));
    }

    private string Folder => Path.Combine(Path.GetDirectoryName(_book.DatabasePath)!, "Attachments");

    private string Source()
    {
        var source = _files.File("收據.png");
        File.WriteAllText(source, "收據");
        return source;
    }
}
