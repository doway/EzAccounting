using EzAccounting.Core;
using EzAccounting.Tax;

namespace EzAccounting.Tests.Tax;

public class VatRulesTests
{
    private static readonly VatRules Rules = VatRules.For(new AccountingMonth(2026, 9));

    [Theory]
    [InlineData(100_000, 5_000)]
    [InlineData(10, 1)]      // 0.5 進位
    [InlineData(9, 0)]
    [InlineData(1_010, 51)]  // 50.5 進位，不是銀行家捨入的 50
    [InlineData(1_030, 52)]  // 51.5
    public void 稅額是銷售額的百分之五四捨五入(int net, int tax) => Assert.Equal(tax, Rules.TaxOn(net));

    [Theory]
    [InlineData(2_100, 2_000, 100)]
    [InlineData(100, 95, 5)]
    [InlineData(1, 1, 0)]
    public void 含稅總額拆成銷售額與稅額(int gross, int net, int tax) => Assert.Equal((net, tax), Rules.SplitInclusive(gross));

    [Theory]
    [InlineData("2026-09", "2026-10")]
    [InlineData("2026-10", "2026-10")]
    [InlineData("2026-11", "2026-12")]
    [InlineData("2027-01", "2027-02")]
    public void 每兩個月一期(string month, string period) =>
        Assert.Equal(AccountingMonth.Parse(period), FilingPeriods.Of(AccountingMonth.Parse(month)));

    [Theory]
    // 進項發票可以延後，不能提早
    [InlineData("25", "2026-09", "2026-10", true)]
    [InlineData("25", "2026-09", "2027-04", true)]
    [InlineData("25", "2026-09", "2036-10", true)]
    [InlineData("25", "2026-09", "2036-12", false)]
    [InlineData("25", "2026-09", "2026-08", false)]
    [InlineData("25", "2026-09", "2026-09", false)]
    // 進貨折讓只能在當期，銷貨折讓可以到下一期
    [InlineData("23", "2026-09", "2026-10", true)]
    [InlineData("23", "2026-09", "2026-12", false)]
    [InlineData("33", "2026-09", "2026-12", true)]
    [InlineData("33", "2026-09", "2027-02", false)]
    // 銷項與國外勞務只能在當期
    [InlineData("35", "2026-09", "2026-10", true)]
    [InlineData("35", "2026-09", "2026-12", false)]
    [InlineData("foreign_service", "2026-09", "2026-12", false)]
    public void 各種憑證可以申報的期別(string type, string month, string period, bool allowed) =>
        Assert.Equal(allowed, FilingPeriods.IsAllowed(
            DocumentType.FromCode(type), AccountingMonth.Parse(month), AccountingMonth.Parse(period)));

    [Fact]
    public void 可以選的期別由早到晚而且不超過指定的月份()
    {
        var month = new AccountingMonth(2026, 9);

        Assert.Equal(
            ["2026-10", "2026-12", "2027-02"],
            FilingPeriods.Choices(DocumentType.PurchaseElectronic, month, new AccountingMonth(2027, 3)).Select(period => period.ToString()));
        Assert.Equal(["2026-10"], FilingPeriods.Choices(DocumentType.SalesElectronic, month, new AccountingMonth(2027, 3)).Select(period => period.ToString()));
        Assert.Equal("2026 年 9–10 月", FilingPeriods.Name(new AccountingMonth(2026, 10)));
    }

    [Theory]
    [InlineData("11510", "2026-10")]
    [InlineData("09901", "2010-01")]
    [InlineData("11513", null)]
    [InlineData("11500", null)]
    [InlineData("1151", null)]
    [InlineData("115 1", null)]
    [InlineData("00001", null)]
    public void 民國年月(string text, string? expected)
    {
        var month = RocMonth.TryParse(text);

        Assert.Equal(expected, month?.ToString());
        if (month is { } value)
        {
            Assert.Equal(text, RocMonth.Format(value));
        }
    }
}
