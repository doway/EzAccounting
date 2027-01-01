using EzAccounting.Application;
using EzAccounting.Desktop;
using EzAccounting.Tests.Application;
using SkiaSharp;
using static EzAccounting.Tests.Application.PayPalSample;

namespace EzAccounting.Tests.Desktop;

/// <summary>匯出的 PDF 可以搜尋與複製（#50）。</summary>
public sealed class ReportPdfTextTests : PayPalTestBase
{
    /// <summary>「.PingFang TC」是介面用的蘋方。沒有安裝完整蘋方的 Mac（例如 GitHub 的 macOS 26 主機）會用到，格式不同，不能更換字碼對照表。</summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public void 每種報表都能搜尋到畫面上的字(ReportKind kind, string family)
    {
        SkipWithout(family);
        Fund(1_000, 30);
        Import(Row("FEE", "09/28/2026", "-10.00", ("Type", "General Payment")));
        Post("FEE", Rate(31) with { AccountId = AccountId("6135") });
        foreach (var (account, amount, description) in new[] { ("6113", 1_234.5m, "一月份文具用品與水電瓦斯"), ("6135", 800m, "自行支付的戶外活動費用，子公司行銷") })
        {
            Workspace.Vouchers.Post(Workspace.Vouchers.SaveDraft(null, new VoucherInput(
                EntryMode.General, new DateOnly(2026, 10, 5), description, [new(AccountId(account), amount, 0), new(AccountId("1113"), 0, amount)])));
        }

        var report = Workspace.Reports.Create(new ReportRequest(kind, "2026-09", "2026-11", AccountId: kind == ReportKind.GeneralLedger ? AccountId("1113") : null));
        var pdf = family.Length == 0 ? ReportPdf.Write(report) : ReportPdf.Write(report, family);
        if (Environment.GetEnvironmentVariable("EZACCOUNTING_SNAPSHOT_DIR") is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(Path.Combine(directory, $"PDF-報表-{kind}{family}.pdf"), pdf);
        }

        string[] texts = [report.CompanyName, report.Title, report.PeriodText, Report.UnitText, "第 1 頁，共 1 頁",
            .. report.Columns.Select(column => column.Name), .. report.Rows.SelectMany(row => row.Cells).Select(cell => cell.Text), .. report.Notes];
        AssertSearchable(pdf, string.Concat(texts));
        // 介面用的蘋方約 340 KB，完整的蘋方約 200 KB；嵌入整套字型會超過 10 MB
        Assert.InRange(pdf.Length, 1_000, 600_000);
    }

    [Theory]
    [InlineData("PingFang TC")]
    [InlineData(".PingFang TC")]
    [InlineData("Heiti TC")]
    [InlineData("Microsoft JhengHei")]
    public void 各種字型都能搜尋(string family)
    {
        SkipWithout(family);
        const string Text = "會計科目一月二日水電瓦斯文具用品子公司行銷戶支毛方生至自金頁";
        var report = Workspace.Reports.Create(new ReportRequest(ReportKind.Journal, "2026-09", "2026-09")) with { Notes = [Text] };

        AssertSearchable(ReportPdf.Write(report, family), Text + report.Title);
    }

    /// <summary>空字串是程式自己選擇的字型。</summary>
    public static TheoryData<ReportKind, string> Kinds => new(Enum.GetValues<ReportKind>().SelectMany(kind => new[] { (kind, ""), (kind, ".PingFang TC") }));

    private static void SkipWithout(string family)
    {
        using var typeface = SKFontManager.Default.MatchFamily(family);
        Assert.SkipWhen(family.Length > 0 && typeface is null, $"沒有「{family}」");
    }

    private static void AssertSearchable(byte[] pdf, string expected)
    {
        var text = PdfText.Read(pdf);
        var missing = expected.EnumerateRunes().Where(rune => !System.Text.Rune.IsWhiteSpace(rune) && !text.Mapped.Contains(rune.Value) && !text.Marked.Contains(rune.Value)).Distinct();
        Assert.Equal("", string.Concat(missing));

        // 有原文標記時，閱讀器使用標記的文字，不使用對照表
        Assert.True(text.Marked.Count > 0 || !text.Mapped.Any(PdfText.IsRadical), "文字對照表有部首符號");
        Assert.DoesNotContain(text.Marked, PdfText.IsRadical);
    }
}
