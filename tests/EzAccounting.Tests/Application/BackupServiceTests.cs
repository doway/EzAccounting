using System.Diagnostics;
using System.Text;
using EzAccounting.Application;
using EzAccounting.Data;
using EzAccounting.Tests.Data;
using EzAccounting.Tests.Tax;

namespace EzAccounting.Tests.Application;

/// <summary>今天是 2026-03-10，備份位置在資料資料夾以外。</summary>
public sealed class BackupServiceTests : IDisposable
{
    private readonly TestLedger _book = new(capital: 100_000);
    private readonly TestDirectory _directory = new();
    private readonly string _folder;
    private readonly BackupService _service;

    public BackupServiceTests()
    {
        _folder = _directory.File("外接硬碟");
        Directory.CreateDirectory(_folder);
        _service = Service(_book);
    }

    public void Dispose()
    {
        _book.Dispose();
        _directory.Dispose();
    }

    // 還原到另一台電腦

    /// <summary>驗收標準：所有報表數字與附件都相同。</summary>
    [Fact]
    public void 另一台還原後五種報表與附件都相同()
    {
        var workspace = new Workspace(_book.DatabasePath, _book.Clock);
        var accounts = workspace.Accounts.List().ToDictionary(account => account.Code, account => account.Id);
        var (id, _) = workspace.Documents.Save(null, new DocumentInput
        {
            Type = "21", Number = "AB12345678", IssuedOn = new DateOnly(2026, 2, 3), CounterpartTaxId = Documents.Other, Amount = 12_345, Tax = 617,
            AccountId = accounts["6113"], SettlementAccountId = accounts["1113"],
        });
        var source = _directory.File("發票.pdf");
        File.WriteAllText(source, "發票影像");
        workspace.Documents.AddAttachment(id, source);
        workspace.Documents.PostDrafts([id]);
        _book.Post("2026-02-10", 50_000);
        workspace.Periods.Close("2026-01");
        var expected = Reports(workspace);
        _service.ChooseFolder(_folder);
        _service.BackUp();

        using var other = new TestLedger(setUp: false);
        var service = Service(other);
        var preview = service.Check(Files().Single(), null);
        Assert.False(preview.HasCurrent);
        Assert.Empty(preview.Warnings);
        Assert.Equal("已還原。", service.Restore(preview));

        var restored = new Workspace(other.DatabasePath, other.Clock);
        Assert.Equal(expected, Reports(restored));
        Assert.Contains("12345", expected);
        Assert.Equal("發票影像", File.ReadAllText(restored.Documents.GetAttachmentPath(Assert.Single(restored.Documents.Get(id).Attachments).Id)));
        Assert.Null(service.Status().RestoredAt);

        // 這台電腦的備份設定不會跟著過去
        Assert.Null(service.Status().Folder);
        Assert.Contains("還沒有選擇備份位置", service.Warning());
    }

    [Fact]
    public void 還原前比較差異並可以復原()
    {
        _service.ChooseFolder(_folder);
        _service.BackUp();
        _book.Clock.Now = _book.Clock.Now.AddDays(3);
        _book.Post("2026-03-12", 800);
        var later = _book.Dump();

        var preview = _service.Check(Files().Single(), null);

        Assert.True(preview.HasCurrent);
        Assert.Equal(new ComparisonRow("傳票", "1 張", "2 張"), preview.Rows.Single(row => row.Name == "傳票"));
        Assert.Equal("2026-03-13 09:00", preview.Rows.Single(row => row.Name == "最後輸入").Current);
        Assert.StartsWith("目前的資料比較新。", Assert.Single(preview.Warnings));
        Assert.Equal(later, _book.Dump());

        Assert.Contains("復原", _service.Restore(preview));
        Assert.Single(_book.Ledger.Vouchers.List());
        Assert.Equal("2026-03-13 09:00", _service.Status().RestoredAt);

        _service.Restore(_service.CheckUndo());
        Assert.Equal(later, _book.Dump());
    }

    [Fact]
    public void 公司不同或缺少附件時警告()
    {
        var source = _directory.File("收據.png");
        File.WriteAllText(source, "收據");
        _book.Ledger.Attachments.AddToFiling(new(2026, 2), source);
        TestDirectory.Delete(Path.Combine(DataFolder(_book), "Attachments"));
        _service.ChooseFolder(_folder);
        Assert.Contains("1 個附件（收據.png）沒有備份到", _service.BackUp());

        using var other = new TestLedger(setUp: false);
        other.Ledger.Company.SetUp(new CompanyProfile("別的公司", new DateOnly(2026, 1, 1)), 0);
        var before = other.Dump();
        using (var preview = Service(other).Check(Files().Single(), null))
        {
            Assert.Collection(
                preview.Warnings,
                text => Assert.Contains("「測試有限公司」，和目前的「別的公司」不同", text),
                text => Assert.Contains("收據.png", text));
        }

        Assert.Equal(before, other.Dump());
        Assert.Empty(Directory.GetFileSystemEntries(DataFolder(other), ".*"));
    }

    // 自動備份

    [Fact]
    public void 每天一次而且沒有異動時不重複產生()
    {
        _service.BackUpIfNeeded(isClosing: false);
        Assert.Empty(Files());

        _service.ChooseFolder(_folder);
        _service.BackUpIfNeeded(isClosing: false);
        Assert.Single(Files());
        Assert.Null(_service.Warning());

        // 同一天開啟多次只備份一次；關閉時有異動才再備份
        _service.BackUpIfNeeded(isClosing: true);
        Assert.Single(Files());
        _book.Post("2026-03-01", 100);
        _service.BackUpIfNeeded(isClosing: false);
        Assert.Single(Files());
        _book.Clock.Now = _book.Clock.Now.AddMinutes(5);
        _service.BackUpIfNeeded(isClosing: true);
        Assert.Contains("090500", Path.GetFileName(Assert.Single(Files())));

        // 隔很久才開啟：沒有異動就不產生，也不提醒
        _book.Clock.Now = _book.Clock.Now.AddDays(30);
        Assert.Equal("已經 30 天沒有備份。", _service.Warning());
        _service.BackUpIfNeeded(isClosing: false);
        Assert.Single(Files());
        Assert.Null(_service.Warning());
    }

    [Fact]
    public void 備份位置不見時不建立資料夾並在接上後恢復()
    {
        _service.ChooseFolder(_folder);
        _service.BackUp();
        Directory.Move(_folder, _folder + "-拔掉");
        _book.Post("2026-03-01", 100);

        _service.BackUpIfNeeded(isClosing: true);

        Assert.False(Directory.Exists(_folder));
        Assert.Contains("自動備份失敗：找不到備份位置", _service.Warning());
        Assert.Contains("找不到備份位置", Assert.Throws<UserErrorException>(_service.BackUp).Message);

        // 失敗後同一天也要再試
        Directory.Move(_folder + "-拔掉", _folder);
        _service.BackUpIfNeeded(isClosing: false);
        Assert.Null(_service.Warning());
        Assert.Equal(2, Files().Count);
    }

    [Fact]
    public void 無法寫入時不留下檔案也不影響資料()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("以資料夾權限模擬");
            return;
        }

        _service.ChooseFolder(_folder);
        var before = _book.Dump();
        var mode = File.GetUnixFileMode(_folder);
        File.SetUnixFileMode(_folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            _service.BackUpIfNeeded(isClosing: false);
        }
        finally
        {
            File.SetUnixFileMode(_folder, mode);
        }

        Assert.Contains("無法寫入備份位置", _service.Warning());
        Assert.Empty(Directory.GetFileSystemEntries(_folder));
        Assert.Empty(Directory.GetFileSystemEntries(DataFolder(_book), ".*"));
        Assert.Equal(before, _book.Dump());
    }

    [Fact]
    public void 自動備份缺少附件時提醒直到檔案放回來()
    {
        var source = _directory.File("收據.png");
        File.WriteAllText(source, "收據");
        _book.Ledger.Attachments.AddToFiling(new(2026, 2), source);
        var stored = Directory.GetFiles(Path.Combine(DataFolder(_book), "Attachments")).Single();
        File.Move(stored, _directory.File("移走"));
        _service.ChooseFolder(_folder);

        _service.BackUpIfNeeded(isClosing: false);
        Assert.StartsWith("1 個附件（收據.png）不見或已被改變，沒有備份到。", _service.Warning());
        Assert.Equal(_service.Warning(), _service.Status().Warning);

        // 資料庫沒有異動，仍要補上放回來的檔案
        File.Move(_directory.File("移走"), stored);
        _book.Clock.Now = _book.Clock.Now.AddMinutes(1);
        _service.BackUpIfNeeded(isClosing: true);
        Assert.Null(_service.Warning());
        using var other = new TestLedger(setUp: false);
        using var preview = Service(other).Check(Files()[^1], null);
        Assert.Empty(preview.Warnings);
    }

    /// <summary>設定存不了時不可拋出錯誤，否則無法關閉程式。</summary>
    [Fact]
    public void 自動備份的任何錯誤都不會拋出()
    {
        _service.ChooseFolder(_folder);
        Directory.CreateDirectory(Path.Combine(DataFolder(_book), "backup.json.tmp"));
        _service.BackUpIfNeeded(isClosing: true);
        Directory.Delete(Path.Combine(DataFolder(_book), "backup.json.tmp"));

        File.WriteAllBytes(_book.DatabasePath, new byte[5000]);
        _service.BackUpIfNeeded(isClosing: true);
        Assert.StartsWith("自動備份失敗：", _service.Warning());
    }

    [Fact]
    public void 備份被刪除後即使沒有異動也重新產生()
    {
        _service.ChooseFolder(_folder);
        _service.BackUpIfNeeded(isClosing: false);
        File.Delete(Files().Single());
        _book.Clock.Now = _book.Clock.Now.AddDays(1);

        _service.BackUpIfNeeded(isClosing: false);

        Assert.Single(Files());
    }

    // 清理

    [Fact]
    public void 只清理這台電腦自己的自動備份()
    {
        _service.ChooseFolder(_folder);
        _service.BackUpIfNeeded(isClosing: false);
        var id = Path.GetFileName(Files().Single()).Split('-')[2];
        string[] others =
        [
            "EzAccounting-20200101-090000.ezbackup", "EzAccounting-自動-ABCDEFGHJK-20200101-090000.ezbackup", $"EzAccounting-自動-{id}-20200101-090000 拷貝.ezbackup",
            $"EzAccounting-自動-{id}-20200101-090000.ezbackup.txt", "家人的照片.jpg",
        ];
        var old = $"EzAccounting-自動-{id}-20200101-090000.ezbackup";
        var recent = Enumerable.Range(1, 6).Select(day => $"EzAccounting-自動-{id}-2026030{day}-090000.ezbackup").ToList();
        Assert.All([.. others, .. recent, old, $".EzAccounting-{id}-X.partial"], name => File.WriteAllText(Path.Combine(_folder, name), "x"));
        _book.Post("2026-03-01", 100);
        _book.Clock.Now = _book.Clock.Now.AddDays(1);

        _service.BackUpIfNeeded(isClosing: false);

        var names = Directory.GetFiles(_folder).Select(path => Path.GetFileName(path).Normalize()).ToList();
        Assert.All(others, name => Assert.Contains(name, names));
        Assert.DoesNotContain(old, names);

        // 7 個備份日：3/11、3/10 與 3/6 到 3/2；3/1 被清理
        Assert.DoesNotContain(recent[0], names);
        Assert.Equal(others.Length + 7, names.Count);
    }

    [Fact]
    public void 保留最近七個備份日與十二個月()
    {
        var now = new DateTime(2026, 12, 25, 18, 0, 0);

        // 兩年來每天早晚各一份
        var all = Enumerable.Range(0, 730).SelectMany(day => new[] { Name(now.Date.AddDays(-day).AddHours(9)), Name(now.Date.AddDays(-day).AddHours(18)) }).ToList();

        var keep = BackupService.Keep(all, now, restoredAt: null);

        var expected = Enumerable.Range(0, 7).Select(day => now.Date.AddDays(-day))
            .Concat(Enumerable.Range(1, 11).Select(month => new DateTime(2026, 12, 1).AddMonths(1 - month).AddDays(-1)))
            .Select(date => Name(date.AddHours(18))).ToHashSet();
        Assert.Equal(expected.Order(), keep.Order());
        Assert.Equal(keep.Order(), BackupService.Keep(keep, now, null).Order());

        // 還原前的最後一份：當天之後的備份不可把它取代掉
        var restored = now.Date.AddHours(12);
        Assert.Contains(Name(now.Date.AddHours(9)), BackupService.Keep(all, now, restored));

        // 很久才用一次時，仍保留 7 個有備份的日子
        var rare = Enumerable.Range(0, 10).Select(i => Name(now.AddMonths(-2 * i))).ToList();
        Assert.Equal(7, BackupService.Keep(rare, now, null).Count);

        static string Name(DateTime time) => $"EzAccounting-自動-ABCDEFGHJK-{time:yyyyMMdd-HHmmss}.ezbackup";
    }

    // 設定

    [Fact]
    public void 備份位置不能在資料資料夾內()
    {
        var inside = Path.Combine(DataFolder(_book), "Backups");
        Directory.CreateDirectory(inside);

        Assert.All(new[] { inside, DataFolder(_book), DataFolder(_book) + "/", DataFolder(_book).ToUpperInvariant() + "/BACKUPS" }, folder =>
            Assert.Throws<UserErrorException>(() => _service.ChooseFolder(folder)));
        _service.ChooseFolder(Path.GetDirectoryName(DataFolder(_book))!);
        Assert.Contains("找不到", Assert.Throws<UserErrorException>(() => _service.ChooseFolder(_directory.File("沒有"))).Message);
    }

    [Fact]
    public void 設定密碼後自動備份也會加密而且不保存密碼()
    {
        const string Password = "一人公司的密碼";
        Assert.Contains("至少", Assert.Throws<UserErrorException>(() => _service.SetPassword("1234567", "1234567")).Message);
        Assert.Contains("不同", Assert.Throws<UserErrorException>(() => _service.SetPassword(Password + "1", Password + "2")).Message);

        _service.ChooseFolder(_folder);
        _service.SetPassword(Password + "0", Password + "0");
        _service.BackUpIfNeeded(isClosing: false);

        var path = Files().Single();
        Assert.True(BackupService.IsEncrypted(path));
        Assert.All(Directory.GetFiles(DataFolder(_book)), file => Assert.DoesNotContain(Password, Encoding.UTF8.GetString(File.ReadAllBytes(file)), StringComparison.Ordinal));
        using (var service = Service(_book).Check(path, Password + "0"))
        {
            Assert.Equal("測試有限公司", service.Rows[0].Backup);
        }

        Assert.Contains("密碼錯誤", Assert.Throws<UserErrorException>(() => _service.Check(path, Password + "9")).Message);

        _service.RemovePassword();
        _book.Clock.Now = _book.Clock.Now.AddDays(1);
        _service.BackUpIfNeeded(isClosing: false);
        Assert.False(BackupService.IsEncrypted(Files().Single(file => file != path)));
    }

    [Fact]
    public void 設定檔損毀時提醒重新選擇()
    {
        _service.ChooseFolder(_folder);
        foreach (var content in new[] { "", "{", "null", "{\"Id\":\"../../x\",\"Folder\":\"/\"}" })
        {
            File.WriteAllText(Path.Combine(DataFolder(_book), "backup.json"), content);
            Assert.Contains("還沒有選擇備份位置", Service(_book).Warning());
        }
    }

    [Fact]
    public void 還沒備份過也會提醒()
    {
        _service.ChooseFolder(_folder);
        Assert.Equal("還沒有備份過。", _service.Warning());
    }

    /// <summary>每一種錯誤都要有中文說明，不可在還原途中才發現。</summary>
    [Fact]
    public void 每一種存取錯誤都有說明() =>
        Assert.All(Enum.GetValues<StorageError>(), error => Assert.NotEmpty(UserErrorException.Describe(error)));

    /// <summary>規格 SC-005：200 MB 的附件在 30 秒內完成。需要時手動執行。</summary>
    [Fact(Explicit = true)]
    public void 大量附件的時間()
    {
        for (var i = 0; i < 4; i++)
        {
            var content = new byte[50 * 1024 * 1024];
            new Random(i).NextBytes(content);
            var source = _directory.File($"{i}.pdf");
            File.WriteAllBytes(source, content);
            _book.Ledger.Attachments.AddToFiling(new(2026, 2), source);
        }

        _service.ChooseFolder(_folder);
        var plain = Stopwatch.StartNew();
        _service.BackUp();
        plain.Stop();
        _service.SetPassword("測試用的密碼 1", "測試用的密碼 1");
        var encrypted = Stopwatch.StartNew();
        _service.BackUp();
        encrypted.Stop();
        using var other = new TestLedger(setUp: false);
        var restore = Stopwatch.StartNew();
        var service = Service(other);
        service.Restore(service.Check(Files().Single(BackupService.IsEncrypted), "測試用的密碼 1"));
        restore.Stop();

        TestContext.Current.TestOutputHelper!.WriteLine($"備份 {plain.Elapsed}，加密 {encrypted.Elapsed}，還原 {restore.Elapsed}");
        Assert.True(plain.Elapsed < TimeSpan.FromSeconds(30) && encrypted.Elapsed < TimeSpan.FromSeconds(30));
    }

    [Theory]
    [InlineData(HostSystem.Mac, "iCloud Drive")]
    [InlineData(HostSystem.Windows, "OneDrive")]
    public void 建議的備份位置符合使用中的系統(HostSystem host, string cloudDrive)
    {
        var service = new BackupService(new DataLocation(DataFolder(_book), IsCustom: true), _book.Clock, host);

        Assert.Contains($"外接硬碟或 {cloudDrive}", service.FolderHint);
        Assert.Contains($"外接硬碟或 {cloudDrive}", Assert.Throws<UserErrorException>(() => service.ChooseFolder(DataFolder(_book))).Message);
    }

    private static BackupService Service(TestLedger book) => new(new DataLocation(DataFolder(book), IsCustom: true), book.Clock);

    private static string DataFolder(TestLedger book) => Path.GetDirectoryName(book.DatabasePath)!;

    private List<string> Files() => [.. Directory.GetFiles(_folder, "*.ezbackup").Order(StringComparer.Ordinal)];

    /// <summary>五種報表的每一個數字。</summary>
    private static string Reports(Workspace workspace)
    {
        var bank = workspace.Accounts.List().Single(account => account.Code == "1113").Id;
        return string.Join('\n', Enum.GetValues<ReportKind>().Select(kind => Encoding.UTF8.GetString(
            ReportFile.Csv(workspace.Reports.Create(new ReportRequest(kind, "2026-01", "2026-03", AccountId: kind == ReportKind.GeneralLedger ? bank : null))))));
    }
}
