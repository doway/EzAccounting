namespace EzAccounting.Core;

/// <summary>科目在一段期間的變動。餘額一律以借方為正。</summary>
/// <param name="Opening">期初餘額。損益科目每年從 0 開始。</param>
/// <param name="EarlierProfit">已併入累積盈虧期初的以前年度損益，淨利為正；其他科目為 0。</param>
public sealed record AccountMovement(Account Account, decimal Opening, decimal PeriodDebit, decimal PeriodCredit, decimal EarlierProfit = 0)
{
    public decimal Closing => Opening + PeriodDebit - PeriodCredit;

    public bool IsEmpty => (Opening, PeriodDebit, PeriodCredit) == (0, 0, 0);
}

/// <param name="EarlierYears">報表日所屬年度以前的餘額，借方為正。</param>
/// <param name="EarlierThisYear">該年度 1 月 1 日到期間開始前的餘額，借方為正。</param>
public sealed record RawMovement(Account Account, decimal EarlierYears, decimal EarlierThisYear, decimal PeriodDebit, decimal PeriodCredit);

/// <summary>金額以科目所屬類別的正常方向為正：資產與費用是借方，其餘是貸方。</summary>
public sealed record AccountAmount(Account Account, decimal Amount);

public sealed record IncomeStatement(
    IReadOnlyList<AccountAmount> Revenue, IReadOnlyList<AccountAmount> Cost, IReadOnlyList<AccountAmount> Expense,
    IReadOnlyList<AccountAmount> NonOperatingIncome, IReadOnlyList<AccountAmount> NonOperatingExpense, IReadOnlyList<AccountAmount> IncomeTax)
{
    public decimal GrossProfit => Revenue.Sum(item => item.Amount) - Cost.Sum(item => item.Amount);

    public decimal OperatingProfit => GrossProfit - Expense.Sum(item => item.Amount);

    public decimal ProfitBeforeTax => OperatingProfit + NonOperatingIncome.Sum(item => item.Amount) - NonOperatingExpense.Sum(item => item.Amount);

    public decimal NetProfit => ProfitBeforeTax - IncomeTax.Sum(item => item.Amount);
}

/// <param name="Equity">累積盈虧已包含以前年度的損益。</param>
/// <param name="YearProfit">報表日所屬年度 1 月 1 日到報表日的損益。</param>
public sealed record BalanceSheet(
    IReadOnlyList<AccountAmount> CurrentAssets, IReadOnlyList<AccountAmount> NonCurrentAssets,
    IReadOnlyList<AccountAmount> CurrentLiabilities, IReadOnlyList<AccountAmount> NonCurrentLiabilities,
    IReadOnlyList<AccountAmount> Equity, decimal YearProfit)
{
    public decimal TotalAssets => CurrentAssets.Concat(NonCurrentAssets).Sum(item => item.Amount);

    public decimal TotalLiabilities => CurrentLiabilities.Concat(NonCurrentLiabilities).Sum(item => item.Amount);

    public decimal TotalEquity => Equity.Sum(item => item.Amount) + YearProfit;
}

/// <summary>由科目的變動組成財務報表。規則與出處見 specs/006-financial-reports/research.md。</summary>
public static class FinancialStatements
{
    /// <summary>列在損益表，每年從 0 開始。</summary>
    public static bool IsProfitOrLoss(AccountType type) => type is not (AccountType.Asset or AccountType.Liability or AccountType.Equity);

    /// <summary>正常餘額在借方。</summary>
    public static bool IsDebit(AccountType type) =>
        type is AccountType.Asset or AccountType.Cost or AccountType.Expense or AccountType.NonOperatingExpense or AccountType.IncomeTax;

    /// <summary>把借方為正的餘額，換成以科目的正常方向為正。</summary>
    public static decimal Natural(AccountType type, decimal balance) => IsDebit(type) ? balance : -balance;

    /// <summary>
    /// 把以前年度的損益併入累積盈虧，效果和年底結帳相同，但不需要結帳分錄。
    /// 每張傳票都借貸平衡，所以調整後仍然平衡。
    /// </summary>
    public static IReadOnlyList<AccountMovement> CloseEarlierYears(IReadOnlyList<RawMovement> movements)
    {
        ArgumentNullException.ThrowIfNull(movements);
        var earlier = movements.Where(item => IsProfitOrLoss(item.Account.Type)).Sum(item => item.EarlierYears);
        return
        [
            .. movements.Select(item => IsProfitOrLoss(item.Account.Type)
                ? new AccountMovement(item.Account, item.EarlierThisYear, item.PeriodDebit, item.PeriodCredit)
                : item.Account.Role == AccountRole.RetainedEarnings
                ? new AccountMovement(item.Account, item.EarlierYears + item.EarlierThisYear + earlier, item.PeriodDebit, item.PeriodCredit, -earlier)
                : new AccountMovement(item.Account, item.EarlierYears + item.EarlierThisYear, item.PeriodDebit, item.PeriodCredit)),
        ];
    }

    /// <summary>期間內的損益，不含期初。</summary>
    public static IncomeStatement IncomeStatement(IReadOnlyList<AccountMovement> movements)
    {
        return new IncomeStatement(
            Of(AccountType.Revenue), Of(AccountType.Cost), Of(AccountType.Expense),
            Of(AccountType.NonOperatingIncome), Of(AccountType.NonOperatingExpense), Of(AccountType.IncomeTax));

        List<AccountAmount> Of(AccountType type) => Amounts(movements, item => item.Account.Type == type, item => item.PeriodDebit - item.PeriodCredit);
    }

    /// <summary>期末的財務狀況。期間的起點不影響結果。</summary>
    public static BalanceSheet BalanceSheet(IReadOnlyList<AccountMovement> movements)
    {
        return new BalanceSheet(
            Of(AccountType.Asset, isCurrent: true), Of(AccountType.Asset, isCurrent: false),
            Of(AccountType.Liability, isCurrent: true), Of(AccountType.Liability, isCurrent: false),
            Amounts(movements, item => item.Account.Type == AccountType.Equity, item => item.Closing),
            -movements.Where(item => IsProfitOrLoss(item.Account.Type)).Sum(item => item.Closing));

        List<AccountAmount> Of(AccountType type, bool isCurrent) =>
            Amounts(movements, item => item.Account.Type == type && IsCurrent(item.Account) == isCurrent, item => item.Closing);
    }

    /// <summary>經濟部商業會計項目表的編號：11、12 是流動資產，21、22 是流動負債。</summary>
    private static bool IsCurrent(Account account)
    {
        string[] prefixes = account.Type == AccountType.Asset ? ["11", "12"] : ["21", "22"];
        return prefixes.Any(prefix => account.Code.StartsWith(prefix, StringComparison.Ordinal));
    }

    private static List<AccountAmount> Amounts(
        IReadOnlyList<AccountMovement> movements, Func<AccountMovement, bool> filter, Func<AccountMovement, decimal> balance) =>
        [.. movements.Where(filter).Select(item => new AccountAmount(item.Account, Natural(item.Account.Type, balance(item))))];
}
