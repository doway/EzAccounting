using System.Globalization;

namespace EzAccounting.Core;

/// <summary>某個科目與幣別的餘額。</summary>
/// <param name="Amount">原幣餘額。</param>
/// <param name="Book">新臺幣帳面。</param>
public readonly record struct ExchangePosition(decimal Amount, decimal Book)
{
    /// <summary>移動平均成本。全部支出時直接用帳面金額，兩種餘額才會同時歸零。</summary>
    /// <exception cref="AccountingException">原幣不足。</exception>
    public decimal CostOf(decimal amount) =>
        amount > Amount ? throw new AccountingException(AccountingError.ExchangeInsufficient, ExchangePosting.Text(Amount))
        : amount == Amount ? Book
        : ExchangePosting.Round(Book * amount / Amount);
}

/// <param name="PayPal">這筆交易幣別的 PayPal 科目。</param>
public sealed record ExchangeAccounts(Ulid PayPal, Ulid Fee, Ulid Gain, Ulid Loss);

/// <param name="Rate">1 單位原幣等於多少新臺幣；交易本身是新臺幣時為 1。</param>
/// <param name="Source">匯率來源。</param>
public sealed record RateInput(decimal Rate, string Source);

/// <summary>
/// PayPal 交易的分錄。所有捨入都在這裡處理：先算出每一筆的新臺幣金額，差額再由減法求得，因此一定平衡。
/// 差額是已實現的兌換損益。
/// </summary>
public static class ExchangePosting
{
    /// <summary>匯率最多 8 位小數，見 <see cref="ExchangeRate"/>。</summary>
    private const int RateDecimals = 8;

    /// <summary>換算成新臺幣，四捨五入到分。</summary>
    public static decimal ToTwd(decimal amount, decimal rate) => Round(amount * rate);

    internal static decimal Round(decimal amount) => decimal.Round(amount, Currency.Twd.DecimalPlaces, MidpointRounding.AwayFromZero);

    /// <summary>換算成新臺幣整數元，用於憑證。</summary>
    public static decimal ToWholeTwd(decimal amount, decimal rate) => decimal.Round(amount * rate, 0, MidpointRounding.AwayFromZero);

    /// <summary>由新臺幣金額反推匯率，只供參考與計算手續費。</summary>
    public static decimal RateOf(decimal twd, decimal amount) => decimal.Round(twd / Math.Abs(amount), RateDecimals, MidpointRounding.AwayFromZero);

    /// <summary>收款沖銷應收帳款。收入在登錄憑證時已經入帳，和憑證匯率的差額是兌換損益。</summary>
    /// <param name="receivable">憑證的新臺幣總額。</param>
    /// <param name="invoiced">憑證的原幣金額；新臺幣憑證為 null。</param>
    public static IReadOnlyList<JournalLine> Receipt(
        PayPalTransaction transaction, Ulid receivableId, decimal receivable, ForeignAmount? invoiced, RateInput rate, ExchangeAccounts accounts)
    {
        // 憑證金額是整數元；換算後四捨五入相同時，差額只是捨入造成的，不是匯率變動
        var value = ToWholeTwd(transaction.Gross, rate.Rate) == receivable ? receivable : Round(transaction.Gross * rate.Rate);
        return Balance(
            [
                .. Received(transaction, value, rate, accounts),
                JournalLine.CreditOf(receivableId, receivable, invoiced is null ? "" : Memo(invoiced, "")) with { Foreign = invoiced },
            ],
            accounts);
    }

    /// <summary>其他收入，或其他支出。支出以移動平均成本減少 PayPal 餘額。</summary>
    /// <param name="value">總額的新臺幣金額。</param>
    public static IReadOnlyList<JournalLine> Other(
        PayPalTransaction transaction, Ulid counterId, decimal value, RateInput rate, ExchangePosition position, ExchangeAccounts accounts) =>
        transaction.IsInflow
            ? Balance([.. Received(transaction, value, rate, accounts), JournalLine.CreditOf(counterId, value)], accounts)
            : Balance(
                [
                    JournalLine.DebitOf(counterId, value, Memo(new ForeignAmount(transaction.Currency, -transaction.Gross, rate.Rate), rate.Source)),
                    .. Paid(transaction, rate, position, accounts),
                ],
                accounts);

    /// <summary>提領到新臺幣的銀行帳戶。</summary>
    /// <param name="received">銀行實際入帳的新臺幣。</param>
    public static IReadOnlyList<JournalLine> Withdrawal(
        PayPalTransaction transaction, Ulid bankId, decimal received, ExchangePosition position, ExchangeAccounts accounts)
    {
        // PayPal 裡已經是新臺幣時沒有匯率，少收到的是手續費
        var isTwd = transaction.Currency == Currency.Twd;
        return Balance(
            [
                JournalLine.DebitOf(bankId, received, isTwd ? "" : Memo(new ForeignAmount(transaction.Currency, -transaction.Gross, RateOf(received, transaction.Gross)), "實際入帳")),
                .. Paid(transaction, new RateInput(isTwd ? 1 : RateOf(received, transaction.Gross), ""), position, accounts),
            ],
            isTwd ? accounts with { Loss = accounts.Fee } : accounts);
    }

    /// <summary>換匯：減少來源幣別，增加目的幣別。</summary>
    /// <param name="rate">目的幣別的匯率。任何一邊是新臺幣時不使用，直接以新臺幣金額計算。</param>
    public static IReadOnlyList<JournalLine> Conversion(
        PayPalTransaction from, PayPalTransaction to, RateInput rate, ExchangePosition position, ExchangeAccounts fromAccounts, Ulid toId)
    {
        var (paid, received) = (-from.Net, to.Net);
        var value = to.Currency == Currency.Twd ? received : from.Currency == Currency.Twd ? paid : Round(received * rate.Rate);
        return Balance(
            [
                Line(toId, value, to.Currency, received, to.Currency == Currency.Twd ? 1 : RateOf(value, received), from.Currency == Currency.Twd ? "" : rate.Source),
                Cost(paid, from.Currency, position, fromAccounts),
            ],
            fromAccounts);
    }

    /// <summary>年底評價。只調整新臺幣帳面，原幣是 0；沒有差額的部位不產生分錄。</summary>
    /// <param name="accountOf">依角色取得未實現兌換損益科目，需要時才呼叫。</param>
    public static IReadOnlyList<JournalLine> Revaluation(
        IEnumerable<(Ulid AccountId, Currency Currency, ExchangePosition Position, RateInput Rate)> positions, Func<string, Ulid> accountOf) =>
    [
        .. positions.SelectMany(item =>
        {
            var difference = Round(item.Position.Amount * item.Rate.Rate) - item.Position.Book;
            var line = Signed(item.AccountId, difference, Memo(new ForeignAmount(item.Currency, item.Position.Amount, item.Rate.Rate), item.Rate.Source)) with
            {
                Foreign = new ForeignAmount(item.Currency, 0, item.Rate.Rate),
            };
            return difference == 0 ? Array.Empty<JournalLine>() : [line, Signed(accountOf(difference > 0 ? AccountRole.UnrealizedExchangeGain : AccountRole.UnrealizedExchangeLoss), -difference, "")];
        }),
    ];

    /// <summary>例如「USD 1,000.00 × 31.5（玉山銀行 2026-03-05 即期買入）」。</summary>
    public static string Memo(ForeignAmount foreign, string source) =>
        Text(foreign.Amount, foreign.Currency) + string.Create(CultureInfo.InvariantCulture, $" × {foreign.Rate:0.########}") + (source.Length > 0 ? $"（{source}）" : "");

    public static string Text(decimal amount, Currency currency) => $"{currency.Code} {Number(amount, currency)}";

    /// <summary>依幣別的小數位數顯示，不含幣別。</summary>
    public static string Number(decimal amount, Currency currency) => amount.ToString($"N{currency.DecimalPlaces}", CultureInfo.InvariantCulture);

    internal static string Text(decimal amount) => amount.ToString("#,0.##", CultureInfo.InvariantCulture);

    /// <summary>PayPal 增加的淨額與手續費，合計等於 <paramref name="value"/>。</summary>
    private static IEnumerable<JournalLine> Received(PayPalTransaction transaction, decimal value, RateInput rate, ExchangeAccounts accounts)
    {
        var fee = Round(transaction.Fee * rate.Rate);
        yield return Line(accounts.PayPal, value + fee, transaction.Currency, transaction.Net, rate.Rate, rate.Source);
        foreach (var line in FeeLines(transaction, rate, accounts))
        {
            yield return line;
        }
    }

    /// <summary>手續費，以及 PayPal 以平均成本減少的淨額。</summary>
    private static IEnumerable<JournalLine> Paid(PayPalTransaction transaction, RateInput rate, ExchangePosition position, ExchangeAccounts accounts) =>
        [.. FeeLines(transaction, rate, accounts), Cost(-transaction.Net, transaction.Currency, position, accounts)];

    /// <summary>退款時 PayPal 會退回手續費，這時是正數。</summary>
    private static IEnumerable<JournalLine> FeeLines(PayPalTransaction transaction, RateInput rate, ExchangeAccounts accounts) =>
        Round(transaction.Fee * rate.Rate) is var fee && fee == 0
            ? []
            : [Signed(accounts.Fee, -fee, transaction.Currency == Currency.Twd ? "" : Memo(new ForeignAmount(transaction.Currency, Math.Abs(transaction.Fee), rate.Rate), ""))];

    private static JournalLine Cost(decimal amount, Currency currency, ExchangePosition position, ExchangeAccounts accounts)
    {
        var cost = position.CostOf(amount);
        return Line(accounts.PayPal, -cost, currency, amount, currency == Currency.Twd ? 1 : RateOf(cost, amount), currency == Currency.Twd ? "" : "平均成本");
    }

    private static JournalLine Line(Ulid accountId, decimal twd, Currency currency, decimal amount, decimal rate, string source)
    {
        if (currency == Currency.Twd)
        {
            return Signed(accountId, twd, "");
        }

        var foreign = new ForeignAmount(currency, amount, rate);
        return Signed(accountId, twd, Memo(foreign, source)) with { Foreign = foreign };
    }

    /// <summary>正數是借方，負數是貸方。</summary>
    private static JournalLine Signed(Ulid accountId, decimal amount, string memo) =>
        amount >= 0 ? JournalLine.DebitOf(accountId, amount, memo) : JournalLine.CreditOf(accountId, -amount, memo);

    private static IReadOnlyList<JournalLine> Balance(IReadOnlyList<JournalLine> lines, ExchangeAccounts accounts)
    {
        var difference = lines.Sum(line => line.Debit - line.Credit);
        return difference == 0 ? lines : [.. lines, Signed(difference > 0 ? accounts.Gain : accounts.Loss, -difference, "")];
    }
}
