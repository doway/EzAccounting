using System.Globalization;
using EzAccounting.Core;
using EzAccounting.Data;

namespace EzAccounting.Application;

/// <summary>年底要評價的一筆外幣：PayPal 餘額或一張還沒收款的憑證。</summary>
/// <param name="DocumentId">可以排除的憑證；PayPal 餘額是空字串，一定要評價。</param>
/// <param name="Book">評價前的新臺幣帳面。</param>
public sealed record RevaluationItem(string DocumentId, string Name, string Currency, decimal Amount, decimal Book)
{
    public string AmountText => ExchangePosting.Text(Amount, Core.Currency.FromCode(Currency));
}

/// <param name="Currencies">要填年底匯率的幣別。</param>
/// <param name="Problem">還不能評價的原因；可以時為 null。</param>
/// <param name="IsRepeated">這一年已經評價過，再做一次只記差額。</param>
public sealed record RevaluationDetail(int Year, IReadOnlyList<RevaluationItem> Items, IReadOnlyList<string> Currencies, string? Problem, bool IsRepeated);

/// <param name="Rate">12 月 31 日，1 單位原幣等於多少新臺幣。</param>
public sealed record RevaluationRate(string Currency, decimal Rate, string Source);

/// <param name="ExcludedIds">已經用其他方式收款的憑證。</param>
public sealed record RevaluationInput(int Year, IReadOnlyList<RevaluationRate> Rates, IReadOnlyList<string> ExcludedIds);

/// <param name="Result">未實現兌換損益的說明。</param>
public sealed record RevaluationPreview(IReadOnlyList<VoucherLineView> Lines, string Result);

/// <summary>
/// 外幣的年底評價：依 12 月 31 日的匯率調整新臺幣帳面，次年 1 月 1 日迴轉，因此不影響平均成本。
/// 差額是未實現兌換損益，和實際收付的兌換損益分開。
/// </summary>
public sealed class RevaluationService
{
    private const int MaxSourceLength = 100;

    private readonly Ledger _ledger;
    private readonly TimeProvider _timeProvider;

    internal RevaluationService(Ledger ledger, TimeProvider timeProvider)
    {
        _ledger = ledger;
        _timeProvider = timeProvider;
    }

    /// <summary>已經結束而且年底有外幣的年度，由新到舊。</summary>
    public IReadOnlyList<int> Years() => UserErrorException.Translate(() =>
    {
        var last = TaiwanDate.Today(_timeProvider).Year - 1;
        var first = _ledger.Company.Find()?.OpenedOn.Year ?? last + 1;
        return Enumerable.Range(first, Math.Max(last - first + 1, 0)).Where(year => Groups(_ledger.PayPal.RevaluationSources(YearEnd(year)), []).Count > 0).Reverse().ToList();
    });

    public RevaluationDetail Get(int year) => UserErrorException.Translate(() =>
    {
        var sources = _ledger.PayPal.RevaluationSources(YearEnd(year));
        return new RevaluationDetail(
            year,
            [
                .. sources.Balances.Where(IsHeld).Select(balance => new RevaluationItem("", balance.Account.Name, balance.Currency.Code, balance.Position.Amount, balance.Position.Book)),
                .. sources.Receivables.Select(item => new RevaluationItem(
                    item.DocumentId.ToString(), string.Create(CultureInfo.InvariantCulture, $"應收帳款 {item.Date:yyyy-MM-dd} {item.Number} {item.CounterpartName}").TrimEnd(),
                    item.Currency.Code, item.Position.Amount, item.Position.Book)),
            ],
            [.. Groups(sources, []).Select(group => group.Currency.Code).Distinct()], Problem(year), sources.IsRevalued);
    });

    /// <summary>計算會產生的評價傳票，不寫入任何資料。沒有差額時分錄是空的。</summary>
    public RevaluationPreview Preview(RevaluationInput input) => UserErrorException.Translate(() =>
    {
        EnsureReady(input.Year);
        var (voucher, accounts) = _ledger.PayPal.PreviewRevaluation(YearEnd(input.Year), Prepare(input));
        if (voucher is null)
        {
            return new RevaluationPreview([], "沒有差額，不需要評價。");
        }

        var result = voucher.Lines.Where(line => accounts[line.AccountId].Role is AccountRole.UnrealizedExchangeGain or AccountRole.UnrealizedExchangeLoss)
            .Sum(line => line.Credit - line.Debit);
        return new RevaluationPreview(
            [.. voucher.Lines.Select(line => new VoucherLineView(line.AccountId.ToString(), $"{accounts[line.AccountId].Code} {accounts[line.AccountId].Name}", line.Debit, line.Credit, line.Memo))],
            result == 0 ? "未實現兌換利益和損失相等。" : $"{(result > 0 ? "未實現兌換利益" : "未實現兌換損失")} {Report.Format(Math.Abs(result))} 元");
    });

    /// <returns>評價傳票的號碼；沒有差額時為 null。</returns>
    public string? Post(RevaluationInput input) => UserErrorException.Translate(() =>
    {
        EnsureReady(input.Year);
        return _ledger.PayPal.Revalue(YearEnd(input.Year), $"迴轉 {input.Year} 年底外幣評價", Prepare(input))?.ToString();
    });

    private static DateOnly YearEnd(int year) => new(year, 12, 31);

    /// <summary>評價後補登交易，帳面可能是 0 但仍有評價差額，也要計入才能調整回來。</summary>
    private static bool IsHeld(ExchangeBalance balance) => balance.Currency != Currency.Twd && balance.Position != default;

    /// <summary>每個科目與幣別一組。應收帳款逐張憑證加總，並加上這一年已經記錄的評價差額。</summary>
    private static List<(string Role, Currency Currency, ExchangePosition Position)> Groups(RevaluationSources sources, IReadOnlyCollection<string> excluded)
    {
        var receivables = sources.Receivables.ToLookup(item => item.Currency, item => excluded.Contains(item.DocumentId.ToString()) ? default : item.Position);
        return
        [
            .. sources.Balances.Where(IsHeld).Select(balance => (balance.Account.Role!, balance.Currency, balance.Position)),
            .. Currency.All.Where(currency => receivables.Contains(currency) || sources.Adjusted.ContainsKey(currency)).Select(currency => (
                AccountRole.AccountsReceivable, currency,
                new ExchangePosition(receivables[currency].Sum(item => item.Amount), receivables[currency].Sum(item => item.Book) + sources.Adjusted.GetValueOrDefault(currency)))),
        ];
    }

    private static Func<RevaluationSources, Func<string, Account>, VoucherContent?> Prepare(RevaluationInput input) => (sources, accountOf) =>
    {
        var lines = ExchangePosting.Revaluation(
            Groups(sources, [.. input.ExcludedIds]).Select(group => (accountOf(group.Role).Id, group.Currency, group.Position, RateOf(input, group.Currency))),
            role => accountOf(role).Id);
        return lines.Count == 0 ? null : new VoucherContent(VoucherKind.ExchangeRevaluation, YearEnd(input.Year), $"{input.Year} 年底外幣評價", lines);
    };

    private static RateInput RateOf(RevaluationInput input, Currency currency)
    {
        var rate = input.Rates.FirstOrDefault(rate => rate.Currency == currency.Code);
        return rate is null || !ExchangeRate.IsValid(rate.Rate) ? throw new UserErrorException($"請填寫 {input.Year} 年 12 月 31 日的匯率：1 {currency.Code} 等於多少新臺幣，最多 8 位小數。")
            : rate.Source.Trim() is not { Length: > 0 and <= MaxSourceLength } source ? throw new UserErrorException($"請填寫 {currency.Code} 的匯率來源，最多 {MaxSourceLength} 個字。")
            : new RateInput(rate.Rate, source);
    }

    private void EnsureReady(int year)
    {
        if (Problem(year) is { } problem)
        {
            throw new UserErrorException(problem);
        }
    }

    private string? Problem(int year)
    {
        if (TaiwanDate.Today(_timeProvider) <= YearEnd(year))
        {
            return $"{year} 年還沒結束，次年 1 月 1 日之後才能評價。";
        }

        if (_ledger.PayPal.List().Count(item => item.IsPending && item.Transaction.OccurredOn <= YearEnd(year)) is > 0 and var pending)
        {
            return $"{year} 年底以前還有 {pending} 筆 PayPal 交易沒有處理，請先處理完再評價。";
        }

        AccountingMonth[] months = [new(year, 12), new(year + 1, 1)];
        var closed = _ledger.Periods.List().Where(period => period.IsClosed && months.Contains(period.Month)).Select(period => period.Month.ToString()).ToList();
        return closed.Count > 0 ? $"{string.Join('、', closed)} 已經關帳，不能再評價。" : null;
    }
}
