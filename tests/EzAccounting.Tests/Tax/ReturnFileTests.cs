using System.Text;
using EzAccounting.Core;
using EzAccounting.Tax;

namespace EzAccounting.Tests.Tax;

/// <summary>規格 SC-001、SC-003：產生的檔案和已通過官方軟體審核的測試檔逐位元組相同。</summary>
public class ReturnFileTests
{
    internal static readonly ReturnFiler Filer = new(Documents.Company, "420127777", "H", "測試", "02", "12345678");

    private static readonly AccountingMonth Period = new(2026, 10);

    internal static byte[] Read(string name, string extension) =>
        File.ReadAllBytes(Path.ChangeExtension(MediaFileTests.CasePath(name), extension));

    [Theory]
    [MemberData(nameof(MediaFileTests.Cases), MemberType = typeof(MediaFileTests))]
    public void 進銷項檔解析後再寫出完全相同(string name)
    {
        var original = Read(name, ".TXT");

        var written = MediaFile.Write(MediaFile.Parse(original).Select(row => row.Document!), Documents.Company, "420127777");

        Assert.Equal(original, written);
    }

    [Theory]
    [InlineData("case1_ok", 0, 0)]
    [InlineData("case3_carry", 1_000, 0)]
    [InlineData("case4_zero", 0, 0)]
    [InlineData("case5_foreign", 0, 50_000)]
    [InlineData("case8_formats", 0, 0)]
    [InlineData("case9_refund", 0, 0)]
    [InlineData("case11_ranges", 0, 0)]
    [InlineData("case12_negative", 0, 0)]
    public void 由憑證計算的申報書檔完全相同(string name, int carried, int foreignService)
    {
        var result = VatReturn.Calculate(Period, DocumentsOf(name, foreignService), carried);

        Assert.Equal(Text(Read(name, ".TET_U")), Text(ReturnFile.Write(Filer, result)));
        Assert.Equal(Read(name, ".TET_U"), ReturnFile.Write(Filer, result));
    }

    [Theory]
    [MemberData(nameof(MediaFileTests.Cases), MemberType = typeof(MediaFileTests))]
    public void 申報書檔解讀後再寫出完全相同(string name)
    {
        var original = Read(name, ".TET_U");

        Assert.Equal(original, ReturnFile.Write(Filer, ReturnFile.Parse(original)));
    }

    /// <summary>每一欄填互不相同的值，官方軟體已確認顯示在正確的欄位。數字取自 gen.py。</summary>
    [Fact]
    public void 每一欄都解讀到正確的代號()
    {
        var result = ReturnFile.Parse(Read("case6_map", ".TET_U"));

        (int Box, decimal Value)[] expected =
        [
            (1, 110_000), (2, 5_500), (5, 120_000), (6, 6_000), (9, 130_000), (10, 6_500), (13, 140_000), (14, 7_000), (17, 15_000), (18, 750),
            (7, 21_000), (15, 22_000), (19, 1_300), (27, 9_000), (28, 31_000), (29, 1_550), (30, 32_000), (31, 1_600), (32, 33_000), (33, 1_650),
            (34, 34_000), (35, 1_700), (36, 35_000), (37, 1_750), (38, 36_000), (39, 1_800), (78, 37_000), (79, 1_850), (80, 38_000), (81, 1_900),
            (40, 4_100), (41, 205), (42, 4_200), (43, 210), (73, 7_300), (74, 7_400), (82, 8_200), (108, 108),
        ];
        Assert.All(expected, item => Assert.Equal((item.Box, item.Value), (item.Box, result[item.Box])));
        Assert.Equal(new AccountingMonth(2026, 10), result.Period);
        Assert.Equal(ReturnFile.Boxes.Count, ReturnFile.Boxes.Distinct().Count());
    }

    [Fact]
    public void 負數以最後一碼表示()
    {
        var result = VatReturn.Calculate(Period, [Documents.Of(DocumentType.SalesAllowance, 1_234)], 0);

        var fields = Text(ReturnFile.Write(Filer, result)).Split('|');

        // 附件六：負數的最後一碼 0～9 寫成 } J K L M N O P Q R
        Assert.Equal(("00000000123D", "00000000123M"), (fields[12], fields[13]));
        Assert.Equal(-1_234, ReturnFile.Parse(ReturnFile.Write(Filer, result))[21]);
        Assert.Empty(ReturnCheck.Compare(
            MediaFile.Write([Documents.Of(DocumentType.SalesAllowance, 1_234)], Documents.Company, "420127777"), ReturnFile.Write(Filer, result), []));
    }

    [Fact]
    public void 申報人資料含有分隔符號時拒絕()
    {
        var result = VatReturn.Calculate(Period, [], 0);

        Assert.Throws<ArgumentException>(() => ReturnFile.Write(Filer with { Name = "測|試" }, result));
        Assert.Throws<ArgumentException>(() => ReturnFile.Write(Filer with { Name = "測試\n" }, result));
    }

    [Theory]
    [InlineData("")]
    [InlineData("1|2|3")]
    public void 不是申報書檔(string content) => Assert.Throws<FormatException>(() => ReturnFile.Parse(Encoding.UTF8.GetBytes(content)));

    // 兩個檔案互相核對

    [Theory]
    [InlineData("case1_ok", 0)]
    [InlineData("case3_carry", 0)]
    [InlineData("case4_zero", 0)]
    [InlineData("case5_foreign", 50_000)]
    [InlineData("case8_formats", 0)]
    [InlineData("case9_refund", 0)]
    [InlineData("case11_ranges", 0)]
    [InlineData("case12_negative", 0)]
    public void 相符的檔案沒有差異(string name, int foreignService) =>
        Assert.Empty(ReturnCheck.Compare(Read(name, ".TXT"), Read(name, ".TET_U"), DocumentsOf(name, foreignService)));

    [Fact]
    public void 申報書漏報一筆銷售會被發現()
    {
        var problems = ReturnCheck.Compare(Read("case7_mismatch", ".TXT"), Read("case7_mismatch", ".TET_U"), []);

        Assert.Contains("發票份數：進銷項檔 3，申報書 2", problems);
        Assert.Contains("第 21 欄：進銷項檔 342,000，申報書 242,000", problems);
    }

    [Theory]
    [InlineData("case2_bad")]
    [InlineData("case5_foreign")]
    [InlineData("case6_map")]
    public void 其他不一致的檔案會被發現(string name) =>
        Assert.NotEmpty(ReturnCheck.Compare(Read(name, ".TXT"), Read(name, ".TET_U"), []));

    // 缺號

    [Fact]
    public void 找出同一字軌的缺號()
    {
        TaxDocument[] documents =
        [
            Invoice("AB00000010"), Invoice("AB00000001"), Invoice("AB00000003") with { NumberEnd = "00000005" }, Invoice("AB00000006") with { Treatment = TaxTreatment.Void },
            Invoice("CD00000099"), Documents.Of(DocumentType.SalesAllowance, number: "AB00000100"), Documents.Of(DocumentType.PurchaseElectronic, number: "AB00000200"),
        ];

        Assert.Equal(["AB00000002", "AB00000007～00000009"], ReturnCheck.FindGaps(documents).Select(gap => gap.ToString()));
        Assert.Empty(ReturnCheck.FindGaps([]));
    }

    private static TaxDocument Invoice(string number) => Documents.Of(DocumentType.SalesElectronic, number: number);

    private static List<TaxDocument> DocumentsOf(string name, decimal foreignService) =>
    [
        .. MediaFile.Parse(Read(name, ".TXT")).Select(row => row.Document!),
        .. foreignService == 0 ? Array.Empty<TaxDocument>() : [Documents.Of(DocumentType.ForeignService, foreignService)],
    ];

    private static string Text(byte[] content) => Encoding.UTF8.GetString(content);
}
