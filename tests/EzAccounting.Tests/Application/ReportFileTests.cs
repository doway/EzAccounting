using System.Globalization;
using System.Text;
using EzAccounting.Application;

namespace EzAccounting.Tests.Application;

/// <summary>規格 FR-008：CSV 的內容與格式。</summary>
public sealed class ReportFileTests
{
    [Fact]
    public void CSV的格式()
    {
        var report = Sample(
            [new("=HYPERLINK(\"http://x\")"), new("1,234.5", 1234.5m)], [new("一般，全形逗號"), new("-1,000", -1000m)], [new("含,逗號\n換行"), new("")], [new("-折讓"), new("0", 0m)]);

        var content = ReportFile.Csv(report);

        Assert.Equal([0xEF, 0xBB, 0xBF], content[..3]);
        Assert.Equal(
            "測試有限公司\r\n日記帳\r\n2026-01-01 至 2026-01-31\r\n單位：新臺幣元\r\n\r\n摘要,金額\r\n"
            + "\"'=HYPERLINK(\"\"http://x\"\")\",1234.5\r\n一般，全形逗號,-1000\r\n\"含,逗號\n換行\",\r\n'-折讓,0\r\n\r\n說明一\r\n",
            Encoding.UTF8.GetString(content[3..]));
    }

    [Theory]
    [InlineData("zh-TW")]
    [InlineData("de-DE")]
    public void 金額不受電腦的語言設定影響(string culture)
    {
        var current = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo(culture);
        try
        {
            Assert.Contains("甲,1234567.89\r\n", Encoding.UTF8.GetString(ReportFile.Csv(Sample(new ReportCell[] { new("甲"), new("1,234,567.89", 1_234_567.89m) }))), StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = current;
        }
    }

    [Fact]
    public void 存檔失敗時說明原因且不影響原有的檔案()
    {
        using var directory = new TestDirectory();
        var path = Path.Combine(directory.Path, "報表.csv");
        ReportFile.Save(path, [1]);
        ReportFile.Save(path, [2, 3]);
        Assert.Equal([2, 3], File.ReadAllBytes(path));

        Assert.Contains("無法匯出報表", Assert.Throws<UserErrorException>(() => ReportFile.Save(Path.Combine(directory.Path, "沒有這個資料夾", "a.csv"), [1])).Message);

        // 目標是資料夾時無法取代，也不留下暫存檔
        var folder = Directory.CreateDirectory(Path.Combine(directory.Path, "b.csv")).FullName;
        Assert.Throws<UserErrorException>(() => ReportFile.Save(folder, [1]));
        Assert.Equal(["b.csv", "報表.csv"], Directory.GetFileSystemEntries(directory.Path).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    private static Report Sample(params ReportCell[][] rows) => new(
        new ReportRequest(ReportKind.Journal, "2026-01", "2026-01"), "日記帳_2026-01", "日記帳", "測試有限公司", "2026-01-01 至 2026-01-31",
        [new("摘要", ReportColumnKind.Text), new("金額", ReportColumnKind.Amount)], [.. rows.Select(cells => new ReportRow(ReportRowStyle.Normal, cells))], ["說明一"], null);
}
