using System.Text;
using EzAccounting.Application;
using EzAccounting.Tests.Data;
using EzAccounting.Tests.Rules;
using EzAccounting.Tests.Tax;

namespace EzAccounting.Tests.Application;

/// <summary>憲章：兩種系統可以互相還原備份。Data/backup-*.ezbackup 是同一份假資料在兩種系統各自產生的備份。</summary>
public sealed class CrossSystemBackupTests : IDisposable
{
    private const string Password = "換電腦 2026";

    private readonly TestLedger _expected = new(capital: 100_000);
    private readonly TestDirectory _directory = new();

    public CrossSystemBackupTests() => Fill(new Workspace(_expected.DatabasePath, _expected.Clock));

    public void Dispose()
    {
        _expected.Dispose();
        _directory.Dispose();
    }

    [Theory]
    [InlineData("backup-macos.ezbackup", null)]
    [InlineData("backup-macos-encrypted.ezbackup", Password)]
    [InlineData("backup-windows.ezbackup", null)]
    [InlineData("backup-windows-encrypted.ezbackup", Password)]
    public void 還原後帳務與附件都相同(string file, string? password)
    {
        using var restored = new TestLedger(setUp: false);
        var service = new BackupService(Location(restored), restored.Clock);

        var preview = service.Check(Path.Combine(RepositoryFiles.Root, "tests/EzAccounting.Tests/Data", file), password);
        Assert.Empty(preview.Warnings);
        service.Restore(preview);

        Assert.Equal(Content(_expected), Content(restored));
        Assert.Contains("發票（二月）.pdf：發票影像", Content(restored));
    }

    /// <summary>更換固定檔時在兩種系統各執行一次，寫到 EZACCOUNTING_FIXTURE_DIR。</summary>
    [Fact(Explicit = true)]
    public void 產生備份()
    {
        var target = Environment.GetEnvironmentVariable("EZACCOUNTING_FIXTURE_DIR")!;
        var system = OperatingSystem.IsWindows() ? "windows" : "macos";
        var service = new BackupService(Location(_expected), _expected.Clock);
        service.ChooseFolder(_directory.Path);
        Save($"backup-{system}.ezbackup");
        service.SetPassword(Password, Password);
        Save($"backup-{system}-encrypted.ezbackup");

        void Save(string name)
        {
            service.BackUp();
            File.Move(Directory.GetFiles(_directory.Path, "*.ezbackup").Single(), Path.Combine(target, name), overwrite: true);
        }
    }

    private void Fill(Workspace workspace)
    {
        var accounts = workspace.Accounts.List().ToDictionary(account => account.Code, account => account.Id);
        var (id, _) = workspace.Documents.Save(null, new DocumentInput
        {
            Type = "21", Number = "AB12345678", IssuedOn = new DateOnly(2026, 2, 3), CounterpartTaxId = Documents.Other, CounterpartName = "測試辦公室出租",
            Description = "二月辦公室租金", Amount = 12_345, Tax = 617, AccountId = accounts["6113"], SettlementAccountId = accounts["1113"],
        });
        var source = _directory.File("發票（二月）.pdf");
        File.WriteAllText(source, "發票影像");
        workspace.Documents.AddAttachment(id, source);
        File.Delete(source);
        workspace.Documents.PostDrafts([id]);
        _expected.Post("2026-02-10", 50_000);
        workspace.Periods.Close("2026-01");
    }

    /// <summary>使用者看得到的全部內容。識別碼每次都不同，所以不比較資料庫。</summary>
    private static string Content(TestLedger book)
    {
        var workspace = new Workspace(book.DatabasePath, book.Clock);
        var bank = workspace.Accounts.List().Single(account => account.Code == "1113").Id;
        var reports = Enum.GetValues<ReportKind>().Select(kind => Encoding.UTF8.GetString(
            ReportFile.Csv(workspace.Reports.Create(new ReportRequest(kind, "2026-01", "2026-03", AccountId: kind == ReportKind.GeneralLedger ? bank : null)))));
        var documents = workspace.Documents.List().Select(item => workspace.Documents.Get(item.Id)).SelectMany(document =>
            document.Fields.Select(field => $"{field.Name}：{field.Value}")
                .Concat(document.Attachments.Select(file => $"{file.FileName}：{File.ReadAllText(workspace.Documents.GetAttachmentPath(file.Id))}")));
        return string.Join('\n', [workspace.Company.Find()!.Name, .. reports, .. documents]);
    }

    private static DataLocation Location(TestLedger book) => new(Path.GetDirectoryName(book.DatabasePath)!, IsCustom: true);
}
