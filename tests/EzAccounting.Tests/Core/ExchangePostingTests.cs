using EzAccounting.Core;

namespace EzAccounting.Tests.Core;

public sealed class ExchangePostingTests
{
    private static readonly Ulid PayPal = Ulid.NewUlid();
    private static readonly Ulid Fee = Ulid.NewUlid();
    private static readonly Ulid Gain = Ulid.NewUlid();
    private static readonly Ulid Loss = Ulid.NewUlid();
    private static readonly Ulid Counter = Ulid.NewUlid();
    private static readonly Ulid Other = Ulid.NewUlid();
    private static readonly ExchangeAccounts Accounts = new(PayPal, Fee, Gain, Loss);

    [Fact]
    public void 收款以客戶支付的總額沖銷應收帳款而手續費與匯差分開()
    {
        // 憑證 USD 1,000 × 31.5 = 31,500；收款匯率 32，手續費 44.30
        var lines = ExchangePosting.Receipt(
            Usd(1000, -44.30m), Counter, 31500, new ForeignAmount(Currency.Usd, 1000, 31.5m), new RateInput(32, "某銀行"), Accounts);

        Assert.Equal([(PayPal, 30582.40m), (Fee, 1417.60m), (Counter, -31500m), (Gain, -500m)], Net(lines));
        Assert.Equal(new ForeignAmount(Currency.Usd, 955.70m, 32), lines[0].Foreign);
        Assert.Equal("USD 955.70 × 32（某銀行）", lines[0].Memo);
        Assert.Equal(new ForeignAmount(Currency.Usd, 1000, 31.5m), lines[2].Foreign);
        AssertBalanced(lines);
    }

    [Fact]
    public void 匯率下跌時是兌換損失()
    {
        var lines = ExchangePosting.Receipt(Usd(1000, 0), Counter, 31500, new ForeignAmount(Currency.Usd, 1000, 31.5m), new RateInput(31, "x"), Accounts);

        Assert.Equal([(PayPal, 31000m), (Counter, -31500m), (Loss, 500m)], Net(lines));
    }

    [Fact]
    public void 憑證四捨五入到元的差額不是兌換損益()
    {
        // 123.45 × 31.555 = 3,895.46475，憑證是 3,895 元
        var lines = ExchangePosting.Receipt(
            Usd(123.45m, -5.55m), Counter, 3895, new ForeignAmount(Currency.Usd, 123.45m, 31.555m), new RateInput(31.555m, "x"), Accounts);

        Assert.Equal([(PayPal, 3719.87m), (Fee, 175.13m), (Counter, -3895m)], Net(lines));
    }

    [Fact]
    public void 支出以移動平均成本減少餘額()
    {
        // 平均成本 31.6；付款當天匯率 32
        var lines = ExchangePosting.Other(Usd(-100, 0), Counter, 3200, new RateInput(32, "x"), new ExchangePosition(500, 15800), Accounts);

        Assert.Equal([(Counter, 3200m), (PayPal, -3160m), (Gain, -40m)], Net(lines));
        Assert.Equal(new ForeignAmount(Currency.Usd, 100, 31.6m), lines[1].Foreign);
    }

    [Fact]
    public void 退款時退回的手續費減少費用()
    {
        var lines = ExchangePosting.Other(Usd(-100, 3), Counter, 3200, new RateInput(32, "x"), new ExchangePosition(100, 3200), Accounts);

        Assert.Equal([(Counter, 3200m), (Fee, -96m), (PayPal, -3104m)], Net(lines));
    }

    [Fact]
    public void 提領以銀行實際入帳計算損益()
    {
        var lines = ExchangePosting.Withdrawal(Usd(-500, -5), Counter, 16000, new ExchangePosition(505, 15655), Accounts);

        // 每 1 美元實際換得 32 元，手續費 5 美元是 160 元
        Assert.Equal([(Counter, 16000m), (Fee, 160m), (PayPal, -15655m), (Gain, -505m)], Net(lines));
    }

    [Fact]
    public void 新臺幣餘額提領時少收到的是手續費()
    {
        var transaction = Usd(-1000, 0) with { Currency = Currency.Twd };

        var lines = ExchangePosting.Withdrawal(transaction, Counter, 970, new ExchangePosition(5000, 5000), Accounts);

        Assert.Equal([(Counter, 970m), (PayPal, -1000m), (Fee, 30m)], Net(lines));
        Assert.All(lines, line => Assert.Null(line.Foreign));
    }

    [Theory]
    [InlineData("USD", "TWD", 3150, 3150, -10)] // 目的是新臺幣：直接用收到的金額
    [InlineData("USD", "EUR", 90, 3150, -10)] // 90 歐元 × 35
    public void 換匯以收到的價值計算損益(string from, string to, decimal received, decimal value, decimal gain)
    {
        var lines = ExchangePosting.Conversion(
            Usd(-100, 0) with { Currency = Currency.FromCode(from) }, Usd(received, 0) with { Currency = Currency.FromCode(to) },
            new RateInput(35, "x"), new ExchangePosition(200, 6280), Accounts, Other);

        Assert.Equal([(Other, value), (PayPal, -3140m), (Gain, gain)], Net(lines));
    }

    [Fact]
    public void 由新臺幣換匯沒有損益()
    {
        var lines = ExchangePosting.Conversion(
            Usd(-3200, 0) with { Currency = Currency.Twd }, Usd(100, 0), new RateInput(1, ""), new ExchangePosition(5000, 5000), Accounts, Other);

        Assert.Equal([(Other, 3200m), (PayPal, -3200m)], Net(lines));
        Assert.Equal(new ForeignAmount(Currency.Usd, 100, 32), lines[0].Foreign);
    }

    [Fact]
    public void 全部支出時帳面同時歸零()
    {
        var position = new ExchangePosition(3, 100);

        Assert.Equal(33.33m, position.CostOf(1));
        Assert.Equal(66.67m, new ExchangePosition(2, 100 - 33.33m).CostOf(2));
        var error = Assert.Throws<AccountingException>(() => position.CostOf(3.01m));
        Assert.Equal((AccountingError.ExchangeInsufficient, "3"), (error.Error, error.Detail));
    }

    [Fact]
    public void 年底評價只調整新臺幣()
    {
        var rate = new RateInput(32, "年底匯率");
        var lines = ExchangePosting.Revaluation(
            [(PayPal, Currency.Usd, new ExchangePosition(100, 3150), rate), (Counter, Currency.Usd, new ExchangePosition(10, 330), rate), (Other, Currency.Usd, new ExchangePosition(1, 32), rate)],
            role => role == AccountRole.UnrealizedExchangeGain ? Gain : Loss);

        Assert.Equal([(PayPal, 50m), (Gain, -50m), (Counter, -10m), (Loss, 10m)], Net(lines));
        Assert.Equal(new ForeignAmount(Currency.Usd, 0, 32), lines[0].Foreign);
        AssertBalanced(lines);
    }

    private static PayPalTransaction Usd(decimal gross, decimal fee) => new()
    {
        Code = "T", Currency = Currency.Usd, Gross = gross, Fee = fee, OccurredAt = DateTimeOffset.UnixEpoch,
    };

    private static List<(Ulid, decimal)> Net(IEnumerable<JournalLine> lines) => [.. lines.Select(line => (line.AccountId, line.Debit - line.Credit))];

    private static void AssertBalanced(IReadOnlyList<JournalLine> lines) => JournalRules.EnsureCanPost(lines);
}
