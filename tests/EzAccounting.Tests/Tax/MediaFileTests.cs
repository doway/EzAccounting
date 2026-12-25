using System.Globalization;
using System.Text;
using EzAccounting.Core;
using EzAccounting.Tax;
using EzAccounting.Tests.Rules;

namespace EzAccounting.Tests.Tax;

public class MediaFileTests
{
    internal const string Sale = "354201277770000001115091000000412345675EJ1000000100000010000010000005000         ";
    private const string Purchase = "254201277770000006115091234567510000200EK20000001000000020000100000010001        ";

    public static TheoryData<string> Cases =>
        [.. Directory.GetDirectories(Path.Combine(RepositoryFiles.Root, "docs/vat-filing/testdata")).Select(path => Path.GetFileName(path)!).Order()];

    internal static string CasePath(string name) => Path.Combine(RepositoryFiles.Root, "docs/vat-filing/testdata", name, "12345675.TXT");

    /// <summary>規格 SC-001：用另一種方式從原始檔加總，和解析結果比對。</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void 官方測試檔的張數與金額相符(string name)
    {
        var lines = File.ReadAllLines(CasePath(name)).Where(line => line.Length > 0).ToList();

        var rows = MediaFile.Parse(File.ReadAllBytes(CasePath(name)));

        Assert.All(rows, row => Assert.Null(row.Problem));
        Assert.Equal(lines.Count, rows.Count);
        foreach (var isPurchase in new[] { true, false })
        {
            var expected = lines.Where(line => line[0] == '2' == isPurchase).ToList();
            var actual = rows.Select(row => row.Document!).Where(document => document.Type.IsPurchase == isPurchase).ToList();
            Assert.Equal(expected.Count, actual.Count);
            Assert.Equal(expected.Sum(line => decimal.Parse(line.AsSpan(49, 12), CultureInfo.InvariantCulture)), actual.Sum(document => document.Amount));
            Assert.Equal(expected.Sum(line => decimal.Parse(line.AsSpan(62, 10), CultureInfo.InvariantCulture)), actual.Sum(document => document.Tax));
        }

        Assert.All(rows, row => Assert.DoesNotContain(
            DocumentRules.Check(row.Document!, Documents.Company, new DateOnly(2026, 11, 1)), problem => problem.IsBlocking));
    }

    [Fact]
    public void 銷項與進項的欄位()
    {
        var rows = Parse(Sale + "\r\n" + Purchase + "\r\n");

        Assert.Equal(
            new MediaRow(1, new TaxDocument
            {
                Type = DocumentType.SalesElectronic, Number = "EJ10000001", Month = new AccountingMonth(2026, 9), FilingPeriod = new AccountingMonth(2026, 10),
                CounterpartTaxId = "10000004", Amount = 100_000, Tax = 5_000,
            }, "12345675", "420127777", null), rows[0]);
        Assert.Equal(
            new MediaRow(2, new TaxDocument
            {
                Type = DocumentType.PurchaseElectronic, Number = "EK20000001", Month = new AccountingMonth(2026, 9), FilingPeriod = new AccountingMonth(2026, 10),
                CounterpartTaxId = "10000200", Amount = 20_000, Tax = 1_000,
            }, "12345675", "420127777", null), rows[1]);
    }

    [Theory]
    [InlineData('1', false, null)]
    [InlineData('2', true, null)]
    [InlineData('3', false, NonDeductibleReason.Unspecified)]
    [InlineData('4', true, NonDeductibleReason.Unspecified)]
    public void 扣抵代號(char code, bool isAsset, NonDeductibleReason? reason)
    {
        var document = Assert.Single(Parse(With(Purchase, 73, code.ToString()))).Document!;

        Assert.Equal((isAsset, reason), (document.IsFixedAsset, document.NonDeductible));
    }

    [Fact]
    public void 免稅進項的原因是沒有稅額()
    {
        var row = Assert.Single(Parse(With(With(With(Purchase, 62, "3"), 63, "0000000000"), 73, "3")));

        Assert.Equal(NonDeductibleReason.NoInputTax, row.Document!.NonDeductible);
    }

    [Fact]
    public void 連續發票的訖號()
    {
        var row = Assert.Single(Parse(With(With(With(With(Sale, 24, "10000050"), 50, "000000000000"), 62, "D0000000000"), 80, "A")));

        Assert.Equal((TaxTreatment.Unused, "10000050", null, 50),
            (row.Document!.Treatment, row.Document.NumberEnd, row.Document.CounterpartTaxId, row.Document.Count));
        Assert.Equal("12345675", row.CompanyTaxId);
    }

    [Theory]
    [InlineData(1, "28", "格式代號 28")]
    [InlineData(1, "37", "格式代號 37")]
    [InlineData(1, "XX", "格式代號 XX")]
    [InlineData(19, "11513", "年月")]
    [InlineData(50, "00000001000A", "不是數字")]
    [InlineData(50, "        1000", "不是數字")]
    [InlineData(62, "9", "課稅別")]
    [InlineData(73, "1", "扣抵代號")]
    [InlineData(79, "1", "特種稅額")]
    [InlineData(80, "B", "分攤")]
    public void 有問題的資料列列出原因(int position, string text, string problem)
    {
        var rows = Parse(With(Sale, position, text) + "\n" + Purchase);

        Assert.Null(rows[0].Document);
        Assert.Contains(problem, rows[0].Problem);
        Assert.NotNull(rows[1].Document);
    }

    [Fact]
    public void 進項彙加與缺少扣抵代號都會列出()
    {
        Assert.Contains("彙加", Assert.Single(Parse(With(Purchase, 80, "A"))).Problem);
        Assert.Contains("扣抵代號", Assert.Single(Parse(With(Purchase, 73, " "))).Problem);
    }

    [Fact]
    public void 長度不對時保留行號()
    {
        var rows = Parse($"{Sale}\n\n{Sale[..^1]}\n{Sale} \n");

        Assert.Equal([1, 3, 4], rows.Select(row => row.LineNumber));
        Assert.Contains("實際是 80", rows[1].Problem);
        Assert.Contains("實際是 82", rows[2].Problem);
    }

    [Fact]
    public void 任意內容都不會中斷()
    {
        Assert.Empty(MediaFile.Parse([]));
        Assert.Empty(Parse("\r\n\u001a"));
        Assert.All(MediaFile.Parse(Encoding.UTF8.GetBytes("這不是申報檔\n%PDF-1.7\n")), row => Assert.NotNull(row.Problem));
        Assert.All(MediaFile.Parse([0, 255, 10, 128]), row => Assert.NotNull(row.Problem));
    }

    /// <param name="position">從 1 開始，和官方文件相同。</param>
    internal static string With(string row, int position, string text) => row[..(position - 1)] + text + row[(position - 1 + text.Length)..];

    private static IReadOnlyList<MediaRow> Parse(string text) => MediaFile.Parse(Encoding.ASCII.GetBytes(text));
}
