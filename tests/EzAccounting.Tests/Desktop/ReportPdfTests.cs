using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using EzAccounting.Application;
using EzAccounting.Desktop;

namespace EzAccounting.Tests.Desktop;

/// <summary>規格 FR-008：PDF 的頁面。中文與版面以圖片人工檢查，見 quickstart.md。</summary>
public sealed partial class ReportPdfTests
{
    [Fact]
    public void 每一頁都是A4直式()
    {
        var pdf = Write("多頁", Sample(Enumerable.Range(1, 200).Select(i => Row($"第 {i} 筆", i * 1000))));

        Assert.StartsWith("%PDF-", pdf);
        var boxes = MediaBox().Matches(pdf);
        Assert.InRange(boxes.Count, 4, 6);
        Assert.All(boxes, box => Assert.Equal(("595", "842"), (Number(box, 1), Number(box, 2))));

        static string Number(Match match, int group) => ((int)decimal.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>只嵌入用到的字。黑體等字型會嵌入整套，檔案達數十 MB。</summary>
    [Fact]
    public void 檔案不會太大而且可以處理特殊的字()
    {
        var pdf = Write("特殊字", Sample(
        [
            Row("한국 客戶　ภาษาไทย　😀　𠮷野家　é", 1_234_567_890.12m),
            Row("很長的說明" + string.Concat(Enumerable.Repeat("這是一段會換行的文字，", 12)) + " and some English words that should not be broken in the middle", -5),
            Row("換行\n與\t定位", 0),
        ]));

        Assert.InRange(pdf.Length, 1_000, 3_000_000);
    }

    /// <summary>TrueType 字型整套有數十 MB。Windows 沒有這兩種字型，會改用同樣是 TrueType 的微軟正黑體。</summary>
    [Theory]
    [InlineData("Heiti TC")]
    [InlineData("Arial Unicode MS")]
    public void TrueType字型也只嵌入用到的字(string family)
    {
        var pdf = Encoding.Latin1.GetString(ReportPdf.Write(Sample([Row("科目　한국　😀　é", 1_234_567_890.12m)]), family));

        Save($"字型 {family}", Encoding.Latin1.GetBytes(pdf));
        Assert.InRange(pdf.Length, 1_000, 3_000_000);

        // 搜尋與複製用的對照表要是「目」U+76EE，不可以是外觀相同的部首符號 U+2F6C
        var maps = string.Concat(Stream().Matches(pdf).Select(match => Inflate(Encoding.Latin1.GetBytes(match.Groups[1].Value)))
            .Where(text => text.Contains("beginbfchar", StringComparison.Ordinal) || text.Contains("beginbfrange", StringComparison.Ordinal)));
        Assert.Contains("76EE", maps, StringComparison.Ordinal);
        Assert.DoesNotContain("2F6C", maps, StringComparison.Ordinal);

        static string Inflate(byte[] content)
        {
            try
            {
                using var stream = new ZLibStream(new MemoryStream(content), CompressionMode.Decompress);
                using var reader = new StreamReader(stream, Encoding.Latin1);
                return reader.ReadToEnd();
            }
            catch (Exception exception) when (exception is InvalidDataException or IOException)
            {
                return "";
            }
        }
    }

    [Fact]
    public void 沒有任何資料時仍有一頁() => Assert.Single(MediaBox().Matches(Write("空白", Sample([]))));

    /// <summary>金額位數最多時，每種報表都不會失敗。</summary>
    [Fact]
    public void 金額很大時縮小字型()
    {
        const decimal Max = 92_233_720_368_547_758.07m;
        var columns = new ReportColumn[] { new("科目", ReportColumnKind.Text), Amount("本期借方"), Amount("本期貸方"), Amount("期末借方餘額"), Amount("期末貸方餘額") };
        var report = Sample([]) with
        {
            Columns = columns,
            Rows = [new(ReportRowStyle.Total, [new("合計"), .. Enumerable.Repeat(new ReportCell(Report.Format(Max), Max), 4)])],
        };

        Assert.Single(MediaBox().Matches(Write("大金額", report)));

        static ReportColumn Amount(string name) => new(name, ReportColumnKind.Amount);
    }

    /// <summary>金額欄很多時依內容決定寬度；資料再多，標題也不可以比欄位寬。</summary>
    [Fact]
    public void 欄位很多時標題不會重疊()
    {
        string[] names = ["原幣增減", "新臺幣增減", "原幣餘額", "新臺幣餘額", "兌換損益"];
        var report = Sample([]) with
        {
            Columns = [new("日期", ReportColumnKind.Code), new("摘要", ReportColumnKind.Text), .. names.Select(name => new ReportColumn(name, ReportColumnKind.Amount))],
            Rows = [.. Enumerable.Range(0, 60).Select(index => new ReportRow(ReportRowStyle.Normal,
                [new("2026-01-01"), new("換匯"), .. names.Select((_, column) => new ReportCell(Report.Format(100_000 + (index * 7) + column), 1))]))],
        };

        using var fonts = new ReportPdf.FontSet();
        var (size, widths) = ReportPdf.Columns(report, fonts);

        Assert.True(size >= 8, $"字型只有 {size}");
        Assert.All(report.Columns.Index(), item => Assert.True(fonts.Measure(item.Item.Name, size, true) < widths[item.Index], $"{item.Item.Name} 比欄位寬"));
        Write("欄位很多", report);
    }

    private static string Write(string name, Report report)
    {
        var content = ReportPdf.Write(report);
        Save(name, content);
        return Encoding.Latin1.GetString(content);
    }

    private static void Save(string name, byte[] content)
    {
        if (Environment.GetEnvironmentVariable("EZACCOUNTING_SNAPSHOT_DIR") is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(Path.Combine(directory, $"PDF-{name}.pdf"), content);
        }
    }

    private static ReportRow Row(string text, decimal amount) => new(ReportRowStyle.Normal, [new(text), new(Report.Format(amount), amount)]);

    private static Report Sample(IEnumerable<ReportRow> rows) => new(
        new ReportRequest(ReportKind.Journal, "2026-01", "2026-01"), "日記帳_2026-01", "日記帳", "測試有限公司", "2026-01-01 至 2026-01-31",
        [new("摘要", ReportColumnKind.Text), new("金額", ReportColumnKind.Amount)], [.. rows], ["還有 1 張草稿沒有計入，過帳後才會出現在報表。"], null);

    [GeneratedRegex(@"stream\r?\n(.*?)\r?\nendstream", RegexOptions.Singleline)]
    private static partial Regex Stream();

    [GeneratedRegex(@"/MediaBox \[0 0 ([\d.]+) ([\d.]+)\]")]
    private static partial Regex MediaBox();
}
