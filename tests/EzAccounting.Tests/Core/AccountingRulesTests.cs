using EzAccounting.Core;
using EzAccounting.Tests.Data;

namespace EzAccounting.Tests.Core;

public sealed class AccountingRulesTests
{
    private static readonly Ulid First = Ulid.NewUlid();
    private static readonly Ulid Second = Ulid.NewUlid();

    [Theory]
    // 前四個取自財政部財政資訊中心的說明附件
    [InlineData("04595257", true)]
    [InlineData("04595252", true)]
    [InlineData("10458575", true)]
    [InlineData("10458574", true)]
    [InlineData("12345678", false)]
    [InlineData("04595258", false)]
    [InlineData("0459525", false)]
    [InlineData("045952577", false)]
    [InlineData("0459525A", false)]
    [InlineData("０４５９５２５７", false)]
    [InlineData("", false)]
    public void 統一編號檢查碼(string text, bool expected) => Assert.Equal(expected, BusinessTaxId.IsValid(text));

    [Theory]
    [InlineData("2026-12-31 23:59", "2026-12-31")]
    [InlineData("2027-01-01 00:00", "2027-01-01")]
    [InlineData("2027-01-01 07:59", "2027-01-01")]
    public void 今天以台灣日期為準(string taiwanTime, string expected) =>
        Assert.Equal(expected, TaiwanDate.Today(new TestClock(taiwanTime)).ToString("yyyy-MM-dd"));

    [Fact]
    public void 三種簡易輸入的借貸方向()
    {
        JournalLine[] expected = [JournalLine.DebitOf(First, 100), JournalLine.CreditOf(Second, 100)];

        Assert.Equal(expected, SimpleEntry.Income(100, receivedIn: First, revenue: Second));
        Assert.Equal(expected, SimpleEntry.Expense(100, paidFrom: Second, purpose: First));
        Assert.Equal(expected, SimpleEntry.Transfer(100, from: Second, to: First));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    [InlineData(1.005, 0)]
    [InlineData(10_000_000_000_000, 0)]
    public void 分錄金額不正確時拒絕(decimal debit, decimal credit)
    {
        var exception = Assert.Throws<AccountingException>(() =>
            JournalRules.EnsureLinesValid([JournalLine.DebitOf(First, 1), new JournalLine(Second, debit, credit)]));

        Assert.Equal((AccountingError.LineAmountInvalid, "2"), (exception.Error, exception.Detail));
    }

    [Fact]
    public void 不平衡時顯示差額()
    {
        var exception = Assert.Throws<AccountingException>(() =>
            JournalRules.EnsureCanPost([JournalLine.DebitOf(First, 5000.5m), JournalLine.CreditOf(Second, 1000)]));

        Assert.Equal((AccountingError.VoucherUnbalanced, "4,000.5"), (exception.Error, exception.Detail));
    }

    [Fact]
    public void 匯率往返不失真而且拒絕無法存放的值()
    {
        foreach (var rate in new[] { 31.23456789m, 0.00000001m, 1m, 92_233_720_368m })
        {
            Assert.Equal(rate, ExchangeRate.FromStored(ExchangeRate.ToStored(rate)));
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => ExchangeRate.ToStored(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ExchangeRate.ToStored(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ExchangeRate.ToStored(0.000000001m));
    }

    [Fact]
    public void 期間跨年與月底()
    {
        Assert.Equal(new AccountingMonth(2027, 1), new AccountingMonth(2026, 12).Next());
        Assert.Equal(new DateOnly(2028, 2, 29), new AccountingMonth(2028, 2).LastDay);
        Assert.Equal("2026-01", AccountingMonth.Parse("2026-01").ToString());
        Assert.True(new AccountingMonth(2025, 12) < new AccountingMonth(2026, 1));
    }
}
