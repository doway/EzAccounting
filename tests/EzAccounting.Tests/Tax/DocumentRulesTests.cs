using EzAccounting.Core;
using EzAccounting.Tax;

namespace EzAccounting.Tests.Tax;

public class DocumentRulesTests
{
    private static readonly DateOnly Today = new(2026, 11, 5);

    public static TheoryData<string> AllTypes => [.. DocumentType.All.Select(type => type.Code)];

    [Theory]
    [MemberData(nameof(AllTypes))]
    public void 每種正常的憑證都沒有問題(string type) => Assert.Empty(Check(Documents.Of(DocumentType.FromCode(type))));

    [Theory]
    [InlineData("25", "ab12345678")]
    [InlineData("25", "AB1234567")]
    [InlineData("25", "")]
    [InlineData("33", "A123")]
    [InlineData("22", "")]
    [InlineData("22", "12345678901")]
    [InlineData("22", "收據1")]
    [InlineData("36", "A1")]
    public void 號碼格式不對時不能儲存(string type, string number) => AssertError("號碼", Documents.Of(DocumentType.FromCode(type), number: number));

    /// <summary>官方軟體把前 2 碼都是英文的號碼當成發票字軌；憑證本身可能就是如此，所以不禁止儲存。</summary>
    [Theory]
    [InlineData("22", "TRAIN001", true)]
    [InlineData("22", "AB", true)]
    [InlineData("24", "ABC0000168", true)]
    [InlineData("22", "A123", false)]
    [InlineData("22", "12AB", false)]
    [InlineData("22", "W0012345", false)]
    [InlineData("22", "A", false)]
    [InlineData("24", "2400000001", false)]
    [InlineData("24", "AB12345678", false)]
    [InlineData("34", "TRAIN001", false)]
    public void 官方軟體會標示的憑證號碼只提醒(string type, string number, bool expected)
    {
        var document = Documents.Of(DocumentType.FromCode(type), number: number);

        Assert.Equal(expected, DocumentRules.IsNumberMistakenForInvoice(document));
        if (expected)
        {
            AssertWarning("前 2 碼都是英文", document);
        }
        else
        {
            Assert.Empty(Check(document));
        }
    }

    [Fact]
    public void 統一編號必須正確而且不能是自己()
    {
        AssertError("不正確", Purchase with { CounterpartTaxId = "12345678" });
        AssertError("自己公司", Purchase with { CounterpartTaxId = Documents.Company });
        AssertError("必須填賣方", Purchase with { CounterpartTaxId = null });
        AssertError("不能填買方", Documents.Of(DocumentType.SalesDuplicate) with { CounterpartTaxId = Documents.Other });

        // 非發票的其他憑證可以沒有賣方統一編號，例如車票
        Assert.Empty(Check(Documents.Of(DocumentType.PurchaseOther, counterpart: null)));
        AssertError("必須填賣方", Documents.Of(DocumentType.PurchaseOther, counterpart: null, number: "AB12345678"));
    }

    [Fact]
    public void 金額必須是大於零的整數元()
    {
        AssertError("整數", Purchase with { Amount = 1_000.5m });
        AssertError("大於 0", Purchase with { Amount = 0, Tax = 0 });
        AssertError("超出範圍", Purchase with { Amount = -100, Tax = -5 });
        AssertError("超出範圍", Purchase with { Amount = 1_000_000_000_000m });
    }

    [Fact]
    public void 開給個人的發票要填含稅總額而且稅額為零()
    {
        foreach (var type in new[] { DocumentType.SalesElectronic, DocumentType.SalesTriplicate, DocumentType.SalesDuplicate, DocumentType.SalesWithoutInvoice })
        {
            var document = Documents.Of(type, amount: 2_100, counterpart: null);
            Assert.Equal(0, document.Tax);
            Assert.Empty(Check(document));
            AssertError("含稅總額", document with { Amount = 2_000, Tax = 100 });
        }

        // 二聯式收銀機發票的進項也是含稅
        AssertError("含稅總額", Documents.Of(DocumentType.PurchaseOther, number: "AB12345678") with { Tax = 50 });
    }

    [Fact]
    public void 沒有營業稅的憑證不能填稅額()
    {
        AssertError("沒有營業稅", Documents.Of(DocumentType.ForeignService) with { Tax = 50 });
        AssertError("沒有營業稅", Documents.Of(DocumentType.Receipt) with { Tax = 50 });
        AssertError("沒有營業稅", Purchase with { Treatment = TaxTreatment.Exempt, NonDeductible = NonDeductibleReason.NoInputTax });
    }

    [Fact]
    public void 稅額和百分之五不同時只提醒()
    {
        AssertWarning("5%", Purchase with { Tax = 40 });
        AssertWarning("5%", Purchase with { Tax = 0 });

        // 其他載有稅額的憑證可以只填含稅總額
        Assert.Empty(Check(Documents.Of(DocumentType.PurchaseOther) with { Tax = 0 }));
    }

    [Fact]
    public void 作廢與空白發票沒有金額也沒有買方()
    {
        var unused = Documents.Of(DocumentType.SalesElectronic, amount: 0, counterpart: null) with { Treatment = TaxTreatment.Unused, NumberEnd = "12345700" };
        Assert.Empty(Check(unused));
        Assert.Equal(23, unused.Count);
        Assert.False(unused.NeedsVoucher);

        AssertError("必須是 0", unused with { Amount = 100 });
        AssertError("必須是 0", unused with { NumberEnd = null, CounterpartTaxId = Documents.Other });
        AssertError("只有銷項發票", Purchase with { Treatment = TaxTreatment.Void, Amount = 0, Tax = 0, NonDeductible = NonDeductibleReason.NoInputTax });
    }

    [Theory]
    [InlineData("12345678")]
    [InlineData("12345000")]
    [InlineData("1234")]
    public void 發票訖號必須大於起號(string end) =>
        AssertError("訖號", Documents.Of(DocumentType.SalesElectronic, counterpart: null) with { NumberEnd = end });

    [Fact]
    public void 進項與開給公司的發票不能填起訖號碼()
    {
        AssertError("起訖號碼", Purchase with { NumberEnd = "12345679" });
        AssertError("起訖號碼", Documents.Of(DocumentType.SalesElectronic) with { NumberEnd = "12345679" });
    }

    [Fact]
    public void 日期與期別()
    {
        AssertError("晚於今天", Purchase with { Month = new AccountingMonth(2026, 12), IssuedOn = null, FilingPeriod = new AccountingMonth(2026, 12) });
        AssertError("月份不同", Purchase with { IssuedOn = new DateOnly(2026, 8, 31) });
        AssertError("或之後的期別", Purchase with { FilingPeriod = new AccountingMonth(2026, 8) });
        AssertError("2026 年 9–10 月。", Documents.Of(DocumentType.SalesElectronic) with { FilingPeriod = new AccountingMonth(2026, 12) });

        Assert.Empty(Check(Purchase with { FilingPeriod = new AccountingMonth(2026, 12) }));
        AssertWarning("敘明理由", Purchase with { FilingPeriod = new AccountingMonth(2027, 2) });
    }

    [Fact]
    public void 可否扣抵()
    {
        Assert.Empty(Check(Purchase with { NonDeductible = NonDeductibleReason.Entertainment }));
        AssertWarning("原因", Purchase with { NonDeductible = NonDeductibleReason.Unspecified });
        AssertError("不可扣抵", Purchase with { Treatment = TaxTreatment.Exempt, Tax = 0 });
        AssertError("沒有可否扣抵", Documents.Of(DocumentType.SalesElectronic) with { NonDeductible = NonDeductibleReason.Other });
        AssertError("沒有可否扣抵", Documents.Of(DocumentType.SalesElectronic) with { IsFixedAsset = true });
    }

    [Fact]
    public void 零稅率銷售必須有通關方式()
    {
        var sale = Documents.Of(DocumentType.SalesElectronic) with { Treatment = TaxTreatment.ZeroRated, Tax = 0 };
        AssertError("必須選擇通關方式", sale);
        AssertWarning("還不能產生", sale with { Customs = "1" });
        AssertError("只有零稅率銷售", Purchase with { Customs = "1" });
    }

    [Fact]
    public void 外幣金額必須等於新臺幣總額而且要有來源()
    {
        // USD 1,000 × 31.5 = 31,500 = 30,000 + 1,500
        var sale = Documents.Of(DocumentType.SalesElectronic, amount: 30_000) with { Foreign = new ForeignAmount(Currency.Usd, 1_000, 31.5m), RateSource = "某銀行" };
        Assert.Empty(Check(sale));

        AssertError("31,532 元", sale with { Foreign = new ForeignAmount(Currency.Usd, 1_000, 31.532m) });
        AssertError("匯率來源", sale with { RateSource = "" });
        AssertError("匯率來源", sale with { RateSource = new string('字', 101) });
        AssertError("2 位小數", sale with { Foreign = new ForeignAmount(Currency.Usd, 1_000.001m, 31.5m) });
        AssertError("必須大於 0", sale with { Foreign = new ForeignAmount(Currency.Usd, 0, 31.5m) });
        AssertError("匯率必須", sale with { Foreign = new ForeignAmount(Currency.Usd, 1_000, 31.123456789m) });
        AssertError("匯率必須", sale with { Foreign = new ForeignAmount(Currency.Usd, 1_000, 1_000_001) });
        AssertError("單張的銷項", sale with { Foreign = new ForeignAmount(Currency.Twd, 31_500, 1) });
        foreach (var type in new[] { DocumentType.PurchaseElectronic, DocumentType.SalesAllowance })
        {
            AssertError("單張的銷項", Documents.Of(type, amount: 30_000) with { Foreign = sale.Foreign, RateSource = "某銀行" });
        }
    }

    private static TaxDocument Purchase => Documents.Of(DocumentType.PurchaseElectronic);

    private static IReadOnlyList<DocumentProblem> Check(TaxDocument document) => DocumentRules.Check(document, Documents.Company, Today);

    private static void AssertError(string text, TaxDocument document) =>
        Assert.Contains(Check(document), problem => problem.IsBlocking && problem.Message.Contains(text, StringComparison.Ordinal));

    private static void AssertWarning(string text, TaxDocument document)
    {
        var problem = Assert.Single(Check(document));
        Assert.False(problem.IsBlocking);
        Assert.Contains(text, problem.Message);
    }
}
