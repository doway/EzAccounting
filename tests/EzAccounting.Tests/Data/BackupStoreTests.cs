using System.IO.Compression;
using System.Text;
using EzAccounting.Core;
using EzAccounting.Data;
using EzAccounting.Tests.Rules;
using Microsoft.Data.Sqlite;

namespace EzAccounting.Tests.Data;

/// <summary>「這台」是有帳務與附件的電腦，「另一台」是全新的電腦。</summary>
public sealed class BackupStoreTests : IDisposable
{
    private readonly TestLedger _book = new(capital: 100_000);
    private readonly TestDirectory _output = new();
    private readonly BackupStore _store;

    public BackupStoreTests()
    {
        _store = Store(_book);
        Attach(_book, "發票.pdf", "發票的內容");
        Attach(_book, "收據.jpg", "收據的內容");
        _book.Post("2026-02-10", 1_000);
    }

    public void Dispose()
    {
        _book.Dispose();
        _output.Dispose();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("備份密碼 12345678")]
    public void 在另一台還原後資料與附件完全相同(string? password)
    {
        var path = BackUp(password: password);
        using var other = new TestLedger(setUp: false);

        var result = Restore(other, path, password);

        Assert.Equal(new RestoreResult(null, null), result);
        Assert.Equal(_book.Dump(), other.Dump());
        Assert.Equal(Attachments(_book), Attachments(other));
        Assert.Equal(2, Attachments(other).Count);
        Assert.All(new DirectoryInfo(AttachmentFolder(other)).GetFiles(), file => Assert.True(file.IsReadOnly));
        Assert.Empty(Leftovers(other));

        // 還原後可以繼續記帳，不可竄改的規則仍然有效
        other.Post("2026-03-01", 500);
        Assert.Throws<AccountingException>(() => other.Ledger.Vouchers.DeleteDraft(other.Ledger.Vouchers.List()[0].Id));
    }

    /// <summary>保存 10 年後本程式可能已經不存在，仍要能取出資料。</summary>
    [Fact]
    public void 沒有加密的備份是標準的壓縮檔()
    {
        using var archive = ZipFile.OpenRead(BackUp());

        Assert.Equal(
            ["Attachments/", "ezaccounting.db", "manifest.json"],
            archive.Entries.Select(entry => entry.FullName.StartsWith("Attachments/", StringComparison.Ordinal) ? "Attachments/" : entry.FullName).Distinct().Order());
        using var reader = new StreamReader(archive.GetEntry("manifest.json")!.Open());
        var manifest = reader.ReadToEnd();
        Assert.Contains("測試有限公司", manifest);
        Assert.Contains("發票.pdf", manifest);
    }

    [Fact]
    public void 加密後看不到任何內容()
    {
        var text = Encoding.UTF8.GetString(File.ReadAllBytes(BackUp(password: "備份密碼 12345678")));

        Assert.StartsWith("EZBACKUP", text);
        Assert.All(new[] { "測試有限公司", "發票", "manifest", "SQLite", "PK\u0003\u0004" }, secret => Assert.DoesNotContain(secret, text, StringComparison.Ordinal));
    }

    [Fact]
    public void 密碼錯誤時可以再試()
    {
        var path = BackUp(password: "正確的密碼 1234");

        Assert.Equal(StorageError.BackupPasswordWrong, Error(path, "錯誤的密碼 1234"));
        Assert.Equal(StorageError.BackupPasswordWrong, Error(path, null));
        using var staged = _store.Stage(path, "正確的密碼 1234");
        Assert.Equal("測試有限公司", staged.Summary.CompanyName);
    }

    /// <summary>沒有加密時，改變的地方可能不影響內容（例如檔案時間），但內容不對時一定要拒絕。</summary>
    [Fact]
    public void 沒有加密的備份內容改變時會被拒絕()
    {
        var file = File.ReadAllBytes(BackUp());
        var expected = _book.Dump();
        var attachments = Attachments(_book);
        using var other = new TestLedger(setUp: false);
        var rejected = 0;
        const int Samples = 250;
        for (var i = 0; i < Samples; i++)
        {
            var changed = (byte[])file.Clone();
            changed[i * (long)file.Length / Samples] ^= 0x10;
            var path = _output.File("changed.ezbackup");
            File.WriteAllBytes(path, changed);
            try
            {
                Restore(other, path);
            }
            catch (StorageException)
            {
                rejected++;
                continue;
            }

            Assert.Equal(expected, other.Dump());
            Assert.Equal(attachments, Attachments(other));
        }

        Assert.True(rejected > Samples / 2, $"{Samples} 次只拒絕 {rejected} 次");
    }

    [Fact]
    public void 不能還原的檔案都說明原因而且不改變現有資料()
    {
        var good = File.ReadAllBytes(BackUp());
        var (before, attachments) = (_book.Dump(), Attachments(_book));
        var empty = new TestLedger(setUp: false);
        var noCompany = _output.File("沒有公司.db");
        File.Copy(empty.DatabasePath, noCompany);
        empty.Dispose();

        Assert.Equal(StorageError.BackupInvalid, Error(Write("空的.ezbackup", [])));
        Assert.Equal(StorageError.BackupInvalid, Error(Write("文字.ezbackup", "這不是備份"u8.ToArray())));
        Assert.Equal(StorageError.BackupInvalid, Error(Rewrite("沒有說明", archive => archive.GetEntry("manifest.json")!.Delete())));
        Assert.Equal(StorageError.BackupDamaged, Error(Write("截斷.ezbackup", good[..(good.Length / 2)])));
        Assert.Equal(StorageError.BackupDamaged, Error(Rewrite("沒有資料庫", archive => archive.GetEntry("ezaccounting.db")!.Delete())));
        Assert.Equal(StorageError.BackupDamaged, Error(Rewrite("少一個附件", archive =>
            archive.Entries.First(entry => entry.FullName.StartsWith("Attachments/", StringComparison.Ordinal)).Delete()), other: true));
        Assert.Equal(StorageError.BackupDamaged, Error(Rewrite("說明不完整", archive => Replace(archive, "manifest.json", "{\"Format\":1}"))));
        Assert.Equal(StorageError.BackupDamaged, Error(Rewrite("說明不是 JSON", archive => Replace(archive, "manifest.json", "{"))));
        Assert.Equal(StorageError.BackupNewer, Error(Rewrite("較新的格式", archive => ChangeManifest(archive, "\"Format\": 1", "\"Format\": 2"))));
        Assert.Equal(StorageError.BackupEmpty, Error(noCompany));
        Assert.Equal(StorageError.BackupUnreadable, Error(_output.File("不存在.ezbackup")));

        Assert.Equal(before, _book.Dump());
        Assert.Equal(attachments, Attachments(_book));
        Assert.Empty(Leftovers(_book));
    }

    /// <summary>空白的檔案會被 DatabaseInitializer 當成全新的資料庫，不可因此還原成空白的帳務。</summary>
    [Fact]
    public void 其他程式的資料庫與空白的資料庫會被拒絕()
    {
        var foreign = _output.File("別的.db");
        using (var connection = new SqliteConnection($"Data Source={foreign};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE note (text TEXT)";
            command.ExecuteNonQuery();
        }

        var blank = Rewrite("空白", archive =>
        {
            Replace(archive, "ezaccounting.db", "");
            ChangeManifest(archive, null, null);
        });

        Assert.Equal(StorageError.BackupInvalid, Error(foreign));
        Assert.Equal(StorageError.BackupInvalid, Error(blank));
    }

    [Fact]
    public void 較新版本的資料庫會說明要更新()
    {
        var path = _output.File("新版.db");
        File.Copy(_book.DatabasePath, path);
        using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO schema_migration (id, version, name, checksum, applied_at_utc) VALUES (zeroblob(16), 999, 'x', printf('%064d', 0), '2030-01-01T00:00:00.000Z')";
            command.ExecuteNonQuery();
        }

        Assert.Equal(StorageError.BackupNewer, Error(path));
    }

    /// <summary>0.6.0 以前只有這種備份。</summary>
    [Theory]
    [InlineData("0.2.0")]
    [InlineData("0.3.0")]
    [InlineData("0.4.0")]
    [InlineData("0.7.0")]
    public void 舊版自動產生的資料庫備份可以還原(string version)
    {
        var source = Path.Combine(RepositoryFiles.Root, "tests/EzAccounting.Tests/Data", $"ezaccounting-{version}.db");
        var original = File.ReadAllBytes(source);
        using var other = new TestLedger(setUp: false);

        Restore(other, source);

        Assert.NotNull(other.Ledger.Company.Find());
        Assert.NotEmpty(other.Ledger.Vouchers.List());
        Assert.NotEmpty(other.Ledger.Periods.List());
        Assert.Equal(original, File.ReadAllBytes(source));
    }

    [Fact]
    public void 還原後可以復原也可以再還原一次()
    {
        var path = BackUp();
        var atBackup = _book.Dump();
        Attach(_book, "後來的.png", "備份之後才附上");
        _book.Post("2026-03-01", 700);
        var later = _book.Dump();

        var result = Restore(_book, path);
        Assert.Equal(atBackup, _book.Dump());

        var undo = Restore(_book, result.PreviousPath!);
        Assert.Equal(later, _book.Dump());
        var attachment = _book.Ledger.Attachments.ListForFiling(new AccountingMonth(2026, 2)).Single(file => file.FileName == "後來的.png");
        Assert.Equal("備份之後才附上", File.ReadAllText(_book.Ledger.Attachments.GetVerifiedPath(attachment.Id)));

        Restore(_book, undo.PreviousPath!);
        Assert.Equal(atBackup, _book.Dump());
    }

    /// <summary>舊的日誌留著時，SQLite 會把它回寫到新的資料庫。</summary>
    [Fact]
    public void 資料庫損毀又有殘留的日誌時仍能還原()
    {
        var path = BackUp();
        var expected = _book.Dump();
        var journal = _book.DatabasePath + "-journal";
        MakeHotJournal(journal);
        var staleJournal = File.ReadAllBytes(journal);
        var damaged = File.ReadAllBytes(_book.DatabasePath);
        Array.Fill(damaged, (byte)0x5A, 0, 8192);
        File.WriteAllBytes(_book.DatabasePath, damaged);

        Assert.Null(_store.Current());
        File.WriteAllBytes(_book.DatabasePath, damaged);
        File.WriteAllBytes(journal, staleJournal);
        var result = Restore(_book, path);

        Assert.False(File.Exists(journal));
        Assert.Equal(expected, _book.Dump());
        Assert.Null(result.PreviousPath);
        Assert.True(File.Exists(result.DamagedPath));
        Assert.Equal(MigrationScript.LoadEmbedded().Count, new DatabaseInitializer(Path.GetDirectoryName(_book.DatabasePath)!).Initialize().Version);
    }

    [Fact]
    public void 附件不見或被改過時備份其他資料並列出()
    {
        var folder = AttachmentFolder(_book);
        var invoice = Directory.GetFiles(folder, "*.pdf").Single();
        var receipt = Directory.GetFiles(folder, "*.jpg").Single();
        File.SetAttributes(receipt, FileAttributes.Normal);
        File.WriteAllText(receipt, "被改過");
        File.SetAttributes(invoice, FileAttributes.Normal);
        File.Delete(invoice);
        var path = _output.File("不完整.ezbackup");
        using (var snapshot = _store.TakeSnapshot())
        {
            Assert.Equal(["收據.jpg", "發票.pdf"], _store.Write(snapshot, path, key: null, "0.0.0.0").Order(StringComparer.Ordinal));
        }

        using var other = new TestLedger(setUp: false);
        using var staged = Store(other).Stage(path, null);
        Assert.Equal(["收據.jpg", "發票.pdf"], staged.MissingAttachments.Order(StringComparer.Ordinal));
        Store(other).Restore(staged);
        Assert.Equal(_book.Dump(), other.Dump());
        Assert.Empty(Attachments(other));
    }

    /// <summary>備份中的附件會修好這台電腦上被改壞的檔案。</summary>
    [Fact]
    public void 還原時換回被改壞的附件()
    {
        var path = BackUp();
        var expected = Attachments(_book);
        var receipt = Directory.GetFiles(AttachmentFolder(_book), "*.jpg").Single();
        File.SetAttributes(receipt, FileAttributes.Normal);
        File.WriteAllText(receipt, "被改過");

        Restore(_book, path);

        Assert.Equal(expected, Attachments(_book));
    }

    [Fact]
    public async Task 使用中的備份是某個時間點的完整內容()
    {
        using var stop = new CancellationTokenSource();
        var posting = Task.Run(
            () =>
            {
                for (var i = 0; !stop.IsCancellationRequested; i++)
                {
                    Attach(_book, $"{i}.pdf", $"內容 {i}");
                    _book.Post("2026-03-01", 100 + i);
                }
            },
            TestContext.Current.CancellationToken);

        for (var i = 0; i < 8; i++)
        {
            var path = BackUp($"使用中-{i}");
            using var other = new TestLedger(setUp: false);
            Restore(other, path);
            using var connection = other.OpenRaw();
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT (SELECT count(*) FROM pragma_foreign_key_check),
                       (SELECT count(*) FROM voucher WHERE status = 'posted' AND (SELECT coalesce(sum(debit) - sum(credit), 1) FROM voucher_line WHERE voucher_id = voucher.id) <> 0),
                       (SELECT count(*) FROM attachment)
                """;
            using var reader = command.ExecuteReader();
            reader.Read();
            Assert.Equal((0, 0), (reader.GetInt32(0), reader.GetInt32(1)));
            Assert.Equal(reader.GetInt32(2), Attachments(other).Count);
        }

        await stop.CancelAsync();
        await posting;
    }

    [Fact]
    public async Task 正在寫入時備份與還原都會等待()
    {
        var path = BackUp();
        _book.Post("2026-03-01", 100);
        foreach (var action in new Action[] { () => BackUp("等待"), () => Restore(_book, path) })
        {
            using var connection = _book.OpenRaw();
            using var transaction = connection.BeginTransaction(deferred: false);
            var task = Task.Run(action, TestContext.Current.CancellationToken);
            await Task.Delay(500, TestContext.Current.CancellationToken);
            Assert.False(task.IsCompleted, "沒有等待");
            await transaction.RollbackAsync(TestContext.Current.CancellationToken);
            await task;
        }
    }

    [Fact]
    public void 沒有異動時副本的指紋相同()
    {
        using var first = _store.TakeSnapshot();
        using var second = _store.TakeSnapshot();
        Assert.Equal(first.Sha256, second.Sha256);

        _book.Post("2026-03-01", 100);
        using var third = _store.TakeSnapshot();
        Assert.NotEqual(first.Sha256, third.Sha256);
    }

    private static BackupStore Store(TestLedger book) => new(Path.GetDirectoryName(book.DatabasePath)!, book.Clock);

    private static string AttachmentFolder(TestLedger book) => Path.Combine(Path.GetDirectoryName(book.DatabasePath)!, AttachmentStore.DirectoryName);

    private static Dictionary<string, string> Attachments(TestLedger book) => Directory.Exists(AttachmentFolder(book))
        ? Directory.GetFiles(AttachmentFolder(book)).ToDictionary(path => Path.GetFileName(path), File.ReadAllText)
        : [];

    private static IEnumerable<string> Leftovers(TestLedger book) =>
        Directory.GetFileSystemEntries(Path.GetDirectoryName(book.DatabasePath)!).Where(path => Path.GetFileName(path).StartsWith('.') || path.EndsWith(".partial", StringComparison.Ordinal));

    private static RestoreResult Restore(TestLedger book, string path, string? password = null)
    {
        var store = Store(book);
        using var staged = store.Stage(path, password);
        return store.Restore(staged);
    }

    private void Attach(TestLedger book, string name, string content)
    {
        var source = _output.File(name);
        File.WriteAllText(source, content);
        book.Ledger.Attachments.AddToFiling(new AccountingMonth(2026, 2), source);
    }

    private string BackUp(string name = "備份", string? password = null)
    {
        var path = _output.File($"{name}.ezbackup");
        using var snapshot = _store.TakeSnapshot();
        Assert.Empty(_store.Write(snapshot, path, password is null ? null : BackupKey.Create(password), "0.0.0.0"));
        return path;
    }

    private string Write(string name, byte[] content)
    {
        File.WriteAllBytes(_output.File(name), content);
        return _output.File(name);
    }

    /// <summary>複製正常的備份再改變其中的檔案。</summary>
    private string Rewrite(string name, Action<ZipArchive> change)
    {
        var path = _output.File($"{name}.ezbackup");
        File.Copy(_output.File("備份.ezbackup") is var good && File.Exists(good) ? good : BackUp(), path);
        using var archive = ZipFile.Open(path, ZipArchiveMode.Update);
        change(archive);
        return path;
    }

    private static void Replace(ZipArchive archive, string name, string content)
    {
        archive.GetEntry(name)!.Delete();
        using var writer = new StreamWriter(archive.CreateEntry(name).Open());
        writer.Write(content);
    }

    /// <param name="old">null 時把資料庫的指紋改成空白檔案的指紋。</param>
    private static void ChangeManifest(ZipArchive archive, string? old, string? replacement)
    {
        string text;
        using (var reader = new StreamReader(archive.GetEntry("manifest.json")!.Open()))
        {
            text = reader.ReadToEnd();
        }

        var changed = old is null
            ? System.Text.RegularExpressions.Regex.Replace(
                text, "(\"Database\": \\{[^}]*\"Sha256\": \")[0-9a-f]{64}(\",\\s*\"Size\": )\\d+",
                "${1}e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855${2}0")
            : text.Replace(old, replacement, StringComparison.Ordinal);
        Assert.NotEqual(text, changed);
        Replace(archive, "manifest.json", changed);
    }

    /// <param name="other">在另一台還原；這台有附件可以補，不會發現缺少。</param>
    private StorageError Error(string path, string? password = null, bool other = false)
    {
        using var book = other ? new TestLedger(setUp: false) : null;
        var store = book is null ? _store : Store(book);
        return Assert.Throws<StorageException>(() => store.Stage(path, password).Dispose()).Error;
    }

    /// <summary>模擬寫入到一半當機：複製交易進行中的日誌。</summary>
    private void MakeHotJournal(string journal)
    {
        using var connection = _book.OpenRaw();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "PRAGMA cache_size = 1; BEGIN IMMEDIATE; UPDATE company SET address = hex(zeroblob(20000)); CREATE TABLE filler AS SELECT hex(zeroblob(200000)) AS x;";
            command.ExecuteNonQuery();
        }

        // SQLite 還開著日誌，Windows 要允許共用才能讀取
        using var copy = new MemoryStream();
        using (var file = new FileStream(journal, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            file.CopyTo(copy);
        }

        var content = copy.ToArray();
        Assert.NotEmpty(content);
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "ROLLBACK";
            command.ExecuteNonQuery();
        }

        File.WriteAllBytes(journal, content);
    }
}
