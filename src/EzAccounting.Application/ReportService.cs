using System.Globalization;
using EzAccounting.Core;
using EzAccounting.Data;
using EzAccounting.Tax;

namespace EzAccounting.Application;

public enum ReportKind
{
    IncomeStatement,
    BalanceSheet,
    TrialBalance,
    GeneralLedger,
    Journal,
    ExchangeGainLoss,
}

public enum ReportComparison
{
    /// <summary>去年同期。</summary>
    LastYear,

    /// <summary>前一段相同長度的期間。</summary>
    PreviousPeriod,
}

/// <param name="From">開始的月份，例如 2026-01。</param>
/// <param name="To">結束的月份，必須和開始在同一年。</param>
/// <param name="AccountId">只用於總分類帳；null 代表全部科目。</param>
public sealed record ReportRequest(ReportKind Kind, string From, string To, ReportComparison Comparison = ReportComparison.LastYear, string? AccountId = null);

/// <summary>期間的快速選項。</summary>
public sealed record ReportPreset(string Name, string From, string To, ReportComparison Comparison);

public enum ReportColumnKind
{
    /// <summary>短而固定長度的文字，例如日期與號碼。</summary>
    Code,
    Text,
    Amount,
}

public sealed record ReportColumn(string Name, ReportColumnKind Kind);

public enum ReportRowStyle
{
    Heading,
    Normal,
    Subtotal,
    Total,
}

/// <param name="Amount">金額欄才有值。</param>
public sealed record ReportCell(string Text, decimal? Amount = null);

/// <summary>點選一列後要開啟的內容，兩者只會有一個。</summary>
public sealed record ReportLink(ReportRequest? Report, string? VoucherId);

public sealed record ReportRow(ReportRowStyle Style, IReadOnlyList<ReportCell> Cells, ReportLink? Link = null);

/// <summary>六種報表共用的表格。畫面、PDF 與 CSV 都由它產生，內容才會相同。</summary>
/// <param name="FileName">匯出時建議的檔名，不含副檔名。</param>
/// <param name="Imbalance">借貸不相等或不平衡的說明；正常時為 null。</param>
public sealed record Report(
    ReportRequest Request, string FileName, string Title, string CompanyName, string PeriodText, IReadOnlyList<ReportColumn> Columns, IReadOnlyList<ReportRow> Rows,
    IReadOnlyList<string> Notes, string? Imbalance)
{
    public const string UnitText = "單位：新臺幣元";

    /// <summary>列在標題下方的科目，要往右縮排。</summary>
    public bool IsIndented(ReportRow row) =>
        row.Style == ReportRowStyle.Normal && Request.Kind is ReportKind.IncomeStatement or ReportKind.BalanceSheet;

    public static string Format(decimal amount) => amount.ToString("#,0.##", CultureInfo.InvariantCulture);
}

/// <summary>目前這一期營業稅期間的概況。</summary>
/// <param name="VatName">應繳、可退或留抵。</param>
public sealed record BusinessSummary(
    string PeriodName, decimal Income, decimal Expense, string VatName, decimal Vat, decimal BankBalance, ReportRequest Profit, ReportRequest Bank, string VatPeriod);

/// <summary>由已過帳的傳票產生報表。只讀取資料。</summary>
public sealed class ReportService
{
    private static readonly ReportColumn[] StatementColumns = [new("項目", ReportColumnKind.Text)];

    private readonly Ledger _ledger;
    private readonly TimeProvider _timeProvider;
    private readonly VatReturnService _vatReturns;

    internal ReportService(Ledger ledger, TimeProvider timeProvider, VatReturnService vatReturns)
    {
        _ledger = ledger;
        _timeProvider = timeProvider;
        _vatReturns = vatReturns;
    }

    public static IReadOnlyDictionary<ReportKind, string> Titles { get; } = new Dictionary<ReportKind, string>
    {
        [ReportKind.IncomeStatement] = "損益表",
        [ReportKind.BalanceSheet] = "資產負債表",
        [ReportKind.TrialBalance] = "試算表",
        [ReportKind.GeneralLedger] = "總分類帳",
        [ReportKind.Journal] = "日記帳",
        [ReportKind.ExchangeGainLoss] = "兌換損益計算表",
    };

    private DateOnly Today => TaiwanDate.Today(_timeProvider);

    /// <summary>可以選擇的月份，從帳務開始到本月。</summary>
    public IReadOnlyList<string> Months() => UserErrorException.Translate(() =>
    {
        var months = new List<string>();
        for (var month = AccountingMonth.Of(Company().OpenedOn); month <= AccountingMonth.Of(Today); month = month.Next())
        {
            months.Add(month.ToString());
        }

        return months;
    });

    /// <summary>期間的快速選項，不包含帳務開始之前的期間。</summary>
    public IReadOnlyList<ReportPreset> Presets() => UserErrorException.Translate(() =>
    {
        var opened = AccountingMonth.Of(Company().OpenedOn);
        var month = AccountingMonth.Of(Today);
        var filing = FilingPeriods.Of(month).AddMonths(-1);
        (string Name, AccountingMonth From, AccountingMonth To, ReportComparison Comparison)[] presets =
        [
            ("今年", new(month.Year, 1), month, ReportComparison.LastYear),
            ("去年", new(month.Year - 1, 1), new(month.Year - 1, 12), ReportComparison.LastYear),
            ("本月", month, month, ReportComparison.PreviousPeriod),
            ("上月", month.AddMonths(-1), month.AddMonths(-1), ReportComparison.PreviousPeriod),
            ("這一期營業稅", filing, month, ReportComparison.PreviousPeriod),
        ];
        return presets.Where(preset => preset.To >= opened)
            .Select(preset => new ReportPreset(preset.Name, (preset.From < opened ? opened : preset.From).ToString(), preset.To.ToString(), preset.Comparison)).ToList();
    });

    public Report Create(ReportRequest request) => UserErrorException.Translate(() =>
    {
        ArgumentNullException.ThrowIfNull(request);
        var company = Company();
        var range = Range(request);
        var (columns, rows, imbalance) = request.Kind switch
        {
            ReportKind.IncomeStatement => IncomeStatement(request, range),
            ReportKind.BalanceSheet => BalanceSheet(request, range),
            ReportKind.TrialBalance => TrialBalance(request, range),
            ReportKind.GeneralLedger => GeneralLedger(request, range),
            ReportKind.Journal => Journal(range),
            ReportKind.ExchangeGainLoss => ExchangeGainLoss(range),
            _ => throw new ArgumentOutOfRangeException(nameof(request)),
        };
        return new Report(
            request, FileName(request), Titles[request.Kind], company.Name,
            request.Kind == ReportKind.BalanceSheet ? $"{range.To:yyyy-MM-dd}" : range.ToString(), columns, rows, Notes(request, range, company), imbalance);
    });

    /// <summary>待辦頁上方的概況。</summary>
    public BusinessSummary Summary() => UserErrorException.Translate(() =>
    {
        var month = AccountingMonth.Of(Today);
        var period = FilingPeriods.Of(month);
        var opened = AccountingMonth.Of(Company().OpenedOn);
        var first = period.AddMonths(-1) < opened ? opened : period.AddMonths(-1);
        var movements = _ledger.Reports.Movements(first.FirstDay, Today);
        var statement = FinancialStatements.IncomeStatement(movements);
        var vat = _vatReturns.Get(period.ToString());
        var bank = _ledger.Accounts.ByRole(AccountRole.Bank);
        var balance = movements.Single(item => item.Account.Id == bank.Id).Closing;
        return new BusinessSummary(
            FilingPeriods.Name(period),
            Sum(statement.Revenue) + Sum(statement.NonOperatingIncome),
            Sum(statement.Cost) + Sum(statement.Expense) + Sum(statement.NonOperatingExpense) + Sum(statement.IncomeTax),
            vat.Payable > 0 ? "預估應繳營業稅" : vat.Refund > 0 ? "預估可退營業稅" : vat.CarryForward > 0 ? "預估留抵稅額" : "預估應繳營業稅",
            vat.Payable > 0 ? vat.Payable : vat.Refund > 0 ? vat.Refund : vat.CarryForward, balance,
            new ReportRequest(ReportKind.IncomeStatement, first.ToString(), month.ToString(), ReportComparison.PreviousPeriod),
            new ReportRequest(ReportKind.GeneralLedger, first.ToString(), month.ToString(), AccountId: bank.Id.ToString()), period.ToString());

        static decimal Sum(IEnumerable<AccountAmount> items) => items.Sum(item => item.Amount);
    });

    private string FileName(ReportRequest request)
    {
        var account = request is { Kind: ReportKind.GeneralLedger, AccountId: { } id }
            ? "_" + _ledger.Accounts.List().Single(usage => usage.Account.Id == Ulid.Parse(id)).Account.Code : "";
        return Titles[request.Kind] + account + "_" + request.From + (request.From == request.To ? "" : "_" + request.To);
    }

    private sealed record DateRange(DateOnly From, DateOnly To)
    {
        public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{From:yyyy-MM-dd} 至 {To:yyyy-MM-dd}");
    }

    private CompanyProfile Company() => _ledger.Company.Find() ?? throw new UserErrorException("請先設定公司資料。");

    /// <summary>某一年可以選擇的第一個月份。</summary>
    private string StartOf(int year)
    {
        var (first, opened) = (new AccountingMonth(year, 1), AccountingMonth.Of(Company().OpenedOn));
        return (first < opened ? opened : first).ToString();
    }

    private DateRange Range(ReportRequest request)
    {
        var (from, to) = (AccountingMonth.Parse(request.From), AccountingMonth.Parse(request.To));
        return to < from ? throw new UserErrorException("結束月份不能早於開始月份。")
            : to.Year != from.Year ? throw new UserErrorException("請選擇同一年的月份。損益每年從 0 開始計算，不同年度請分開查詢。")
            : new DateRange(from.FirstDay, to.LastDay > Today ? Today : to.LastDay);
    }

    private static DateRange Comparison(ReportRequest request)
    {
        var (from, to) = (AccountingMonth.Parse(request.From), AccountingMonth.Parse(request.To));
        var months = request.Comparison == ReportComparison.LastYear ? 12 : to.Month - from.Month + 1;
        return new DateRange(from.AddMonths(-months).FirstDay, to.AddMonths(-months).LastDay);
    }

    private List<string> Notes(ReportRequest request, DateRange range, CompanyProfile company)
    {
        var notes = new List<string>();

        // 有期初或期末餘額的報表是累計的結果，之前任何一張草稿都會影響
        var isCumulative = request.Kind is ReportKind.BalanceSheet or ReportKind.TrialBalance or ReportKind.GeneralLedger;
        var drafts = _ledger.Reports.DraftCount(isCumulative ? company.OpenedOn : range.From, range.To);
        if (drafts > 0)
        {
            notes.Add($"還有 {drafts} 張草稿沒有計入，過帳後才會出現在報表。");
        }

        if (_ledger.Periods.List().Any(period => !period.IsClosed && period.Month.FirstDay <= range.To && period.Month.LastDay >= range.From))
        {
            notes.Add("這段期間還沒有全部關帳，數字可能改變。");
        }

        if (request.Kind is ReportKind.IncomeStatement or ReportKind.BalanceSheet && Comparison(request).From < AccountingMonth.Of(company.OpenedOn).FirstDay)
        {
            notes.Add($"比較的期間早於帳務開始日 {company.OpenedOn:yyyy-MM-dd}，沒有資料的部分是 0。");
        }

        if (isCumulative)
        {
            notes.Add("損益每年從 0 開始計算，以前年度的損益自動併入累積盈虧，不需要輸入年底結帳分錄。");
        }

        if (request.Kind == ReportKind.ExchangeGainLoss)
        {
            notes.Add("成本採移動平均。新臺幣餘額不含年底評價，因為評價在次年 1 月 1 日迴轉，不影響成本。");
            notes.Add("未實現兌換損益只來自年底評價。申報營利事業所得稅時，兌換損益以實際發生的為準（查核準則第 29、98 條）。");
        }

        return notes;
    }

    private (IReadOnlyList<ReportColumn> Columns, IReadOnlyList<ReportRow> Rows, string? Imbalance) IncomeStatement(ReportRequest request, DateRange range)
    {
        var compared = Comparison(request);
        var current = FinancialStatements.IncomeStatement(_ledger.Reports.Movements(range.From, range.To));
        var previous = FinancialStatements.IncomeStatement(_ledger.Reports.Movements(compared.From, compared.To));
        List<ReportRow> rows =
        [
            .. Section(request, "營業收入", "營業收入淨額", current.Revenue, previous.Revenue),
            .. Section(request, "營業成本", "營業成本合計", current.Cost, previous.Cost),
            Statement(ReportRowStyle.Subtotal, "營業毛利", current.GrossProfit, previous.GrossProfit),
            .. Section(request, "營業費用", "營業費用合計", current.Expense, previous.Expense),
            Statement(ReportRowStyle.Subtotal, "營業淨利（淨損）", current.OperatingProfit, previous.OperatingProfit),
            .. Section(request, "營業外收入", "營業外收入合計", current.NonOperatingIncome, previous.NonOperatingIncome),
            .. Section(request, "營業外支出", "營業外支出合計", current.NonOperatingExpense, previous.NonOperatingExpense),
            Statement(ReportRowStyle.Subtotal, "稅前淨利（淨損）", current.ProfitBeforeTax, previous.ProfitBeforeTax),
            .. Section(request, "所得稅費用", "所得稅費用合計", current.IncomeTax, previous.IncomeTax),
            Statement(ReportRowStyle.Total, "本期淨利（淨損）", current.NetProfit, previous.NetProfit),
        ];
        return (Compared(Months(range), Months(compared)), rows, null);

        static string Months(DateRange range) => range.From.Month == range.To.Month && range.From.Year == range.To.Year
            ? $"{range.To.Year} 年 {range.To.Month} 月" : $"{range.From:yyyy-MM} 至 {range.To:yyyy-MM}";
    }

    private (IReadOnlyList<ReportColumn> Columns, IReadOnlyList<ReportRow> Rows, string? Imbalance) BalanceSheet(ReportRequest request, DateRange range)
    {
        // 兩欄各自依報表日所屬的年度計算本期損益。比較的期間可能跨年，所以不能用它的起點
        var compared = Comparison(request);
        var current = At(range.To);
        var previous = At(compared.To);
        var yearToDate = new ReportRequest(ReportKind.IncomeStatement, StartOf(range.To.Year), request.To, ReportComparison.LastYear);
        List<ReportRow> rows =
        [
            .. Section(request, "流動資產", "流動資產合計", current.CurrentAssets, previous.CurrentAssets),
            .. Section(request, "非流動資產", "非流動資產合計", current.NonCurrentAssets, previous.NonCurrentAssets),
            Statement(ReportRowStyle.Total, "資產總額", current.TotalAssets, previous.TotalAssets),
            .. Section(request, "流動負債", "流動負債合計", current.CurrentLiabilities, previous.CurrentLiabilities),
            .. Section(request, "非流動負債", "非流動負債合計", current.NonCurrentLiabilities, previous.NonCurrentLiabilities),
            Statement(ReportRowStyle.Subtotal, "負債總額", current.TotalLiabilities, previous.TotalLiabilities),
            Heading("權益", 4),
            .. Accounts(request, current.Equity, previous.Equity),
            Statement(ReportRowStyle.Normal, "本期損益", current.YearProfit, previous.YearProfit) with { Link = new ReportLink(yearToDate, null) },
            Statement(ReportRowStyle.Subtotal, "權益總額", current.TotalEquity, previous.TotalEquity),
            Statement(
                ReportRowStyle.Total, "負債及權益總額", current.TotalLiabilities + current.TotalEquity, previous.TotalLiabilities + previous.TotalEquity),
        ];
        var difference = current.TotalAssets - current.TotalLiabilities - current.TotalEquity;
        return (Compared($"{range.To:yyyy-MM-dd}", $"{compared.To:yyyy-MM-dd}"), rows, Unequal("資產總額和負債及權益總額", difference));

        BalanceSheet At(DateOnly date) => FinancialStatements.BalanceSheet(_ledger.Reports.Movements(new DateOnly(date.Year, 1, 1), date));
    }

    private (IReadOnlyList<ReportColumn> Columns, IReadOnlyList<ReportRow> Rows, string? Imbalance) TrialBalance(ReportRequest request, DateRange range)
    {
        var movements = _ledger.Reports.Movements(range.From, range.To).Where(item => !item.IsEmpty).ToList();
        decimal[] totals =
        [
            movements.Sum(item => item.PeriodDebit), movements.Sum(item => item.PeriodCredit),
            movements.Sum(item => Math.Max(item.Closing, 0)), movements.Sum(item => Math.Max(-item.Closing, 0)),
        ];
        return (
            [new("科目", ReportColumnKind.Text), Amount("本期借方"), Amount("本期貸方"), Amount("期末借方餘額"), Amount("期末貸方餘額")],
            [
                .. movements.Select(item => new ReportRow(
                    ReportRowStyle.Normal,
                    [new(Display(item.Account)), OrBlank(item.PeriodDebit), OrBlank(item.PeriodCredit), OrBlank(Math.Max(item.Closing, 0)), OrBlank(Math.Max(-item.Closing, 0))],
                    LedgerOf(request, item.Account))),
                new ReportRow(ReportRowStyle.Total, [new("合計"), .. totals.Select(Money)]),
            ],
            Unequal("本期借方和貸方", totals[0] - totals[1]) ?? Unequal("期末借方和貸方餘額", totals[2] - totals[3]));
    }

    private (IReadOnlyList<ReportColumn> Columns, IReadOnlyList<ReportRow> Rows, string? Imbalance) GeneralLedger(ReportRequest request, DateRange range)
    {
        var accountId = request.AccountId is { } id ? Ulid.Parse(id) : (Ulid?)null;
        var entries = _ledger.Reports.Entries(range.From, range.To, accountId).ToLookup(entry => entry.Account.Id);
        var rows = new List<ReportRow>();
        foreach (var movement in _ledger.Reports.Movements(range.From, range.To).Where(item => accountId is { } only ? item.Account.Id == only : !item.IsEmpty))
        {
            var type = movement.Account.Type;
            rows.Add(new ReportRow(ReportRowStyle.Heading, [new(""), new(""), new(Display(movement.Account)), new(""), new(""), new("")]));
            var balance = FinancialStatements.Natural(type, movement.Opening);
            if (movement.EarlierProfit != 0)
            {
                // 累積盈虧：先列科目本身的餘額，再列自動併入的部分
                var year = range.From.Year - 1;
                rows.Add(Balance("期初餘額（不含以前年度損益）", balance - movement.EarlierProfit));
                rows.Add(Balance($"加：以前年度損益 {Report.Format(movement.EarlierProfit)}", balance) with
                {
                    Link = new ReportLink(new ReportRequest(ReportKind.IncomeStatement, StartOf(year), $"{year:0000}-12"), null),
                });
            }
            else
            {
                rows.Add(Balance("期初餘額", balance));
            }

            foreach (var entry in entries[movement.Account.Id])
            {
                balance += FinancialStatements.Natural(type, entry.Debit - entry.Credit);
                rows.Add(new ReportRow(
                    ReportRowStyle.Normal,
                    [new($"{entry.Date:yyyy-MM-dd}"), new(entry.Number.ToString()), new(Text(entry)), OrBlank(entry.Debit), OrBlank(entry.Credit), Money(balance)],
                    new ReportLink(null, entry.VoucherId.ToString())));
            }

            rows.Add(new ReportRow(
                ReportRowStyle.Subtotal, [new(""), new(""), new("本期合計與期末餘額"), Money(movement.PeriodDebit), Money(movement.PeriodCredit), Money(balance)]));
        }

        return ([Code("日期"), Code("傳票"), new("摘要", ReportColumnKind.Text), Amount("借方"), Amount("貸方"), Amount("餘額")], rows, null);

        static ReportRow Balance(string name, decimal balance) => new(ReportRowStyle.Normal, [new(""), new(""), new(name), new(""), new(""), Money(balance)]);
    }

    private (IReadOnlyList<ReportColumn> Columns, IReadOnlyList<ReportRow> Rows, string? Imbalance) Journal(DateRange range)
    {
        var entries = _ledger.Reports.Entries(range.From, range.To);
        var rows = new List<ReportRow>();
        foreach (var voucher in entries.GroupBy(entry => entry.VoucherId))
        {
            var first = voucher.First();
            var link = new ReportLink(null, voucher.Key.ToString());
            rows.Add(new ReportRow(
                ReportRowStyle.Heading, [new($"{first.Date:yyyy-MM-dd}"), new(first.Number.ToString()), new(first.Description), new(""), new("")], link));
            rows.AddRange(voucher.Select(entry => new ReportRow(
                ReportRowStyle.Normal,
                [new(""), new(""), new(entry.Memo.Length > 0 ? $"{Display(entry.Account)}（{entry.Memo}）" : Display(entry.Account)), OrBlank(entry.Debit), OrBlank(entry.Credit)],
                link)));
        }

        var (debit, credit) = (entries.Sum(entry => entry.Debit), entries.Sum(entry => entry.Credit));
        rows.Add(new ReportRow(ReportRowStyle.Total, [new(""), new(""), new("合計"), Money(debit), Money(credit)]));
        return ([Code("日期"), Code("傳票"), new("科目與摘要", ReportColumnKind.Text), Amount("借方"), Amount("貸方")], rows, Unequal("借方和貸方", debit - credit));
    }

    /// <summary>每個外幣科目一段，列出成本的計算過程；最後是沒有經過 PayPal 的兌換損益，以及未實現的部分。</summary>
    private (IReadOnlyList<ReportColumn> Columns, IReadOnlyList<ReportRow> Rows, string? Imbalance) ExchangeGainLoss(DateRange range)
    {
        var entries = _ledger.Reports.ExchangeEntries(range.To);
        var realized = Gains(AccountRole.ExchangeGain, AccountRole.ExchangeLoss);
        var unrealized = Gains(AccountRole.UnrealizedExchangeGain, AccountRole.UnrealizedExchangeLoss);
        var movements = entries.Where(entry => entry.Currency is not null).GroupBy(entry => (entry.VoucherId, entry.Account.Id))
            .Select(group => (First: group.First(), Foreign: group.Sum(entry => entry.Foreign), Amount: group.Sum(entry => entry.Amount))).ToList();

        // 兩種外幣互換時，損益屬於換出的那一種
        var owners = movements.GroupBy(item => item.First.VoucherId).ToDictionary(group => group.Key, group => group.MinBy(item => item.Foreign > 0).First.Account.Id);
        var rows = new List<ReportRow>();
        foreach (var account in movements.GroupBy(item => item.First.Account.Id).OrderBy(group => group.First().First.Account.Code, StringComparer.Ordinal))
        {
            var earlier = account.Where(item => item.First.Date < range.From).ToList();
            var (foreign, amount) = (earlier.Sum(item => item.Foreign), earlier.Sum(item => item.Amount));
            var current = account.Where(item => item.First.Date >= range.From).ToList();
            if (current.Count == 0 && foreign == 0)
            {
                continue;
            }

            rows.Add(Title(Display(account.First().First.Account)));
            rows.Add(new ReportRow(ReportRowStyle.Normal, [new(""), new(""), new("期初餘額"), new(""), new(""), Money(foreign), Money(amount), new("")]));
            foreach (var item in current)
            {
                (foreign, amount) = (foreign + item.Foreign, amount + item.Amount);
                var gain = owners[item.First.VoucherId] == item.First.Account.Id ? realized.GetValueOrDefault(item.First.VoucherId).Gain : 0;
                rows.Add(Entry(item.First, Money(item.Foreign), Money(item.Amount), Money(foreign), Money(amount), gain));
            }
        }

        var others = realized.Values.Where(item => !owners.ContainsKey(item.First.VoucherId)).ToList();
        if (others.Count > 0)
        {
            rows.Add(Title("沒有經過 PayPal 的兌換損益"));
            rows.AddRange(others.Select(item => Entry(item.First, new(""), new(""), new(""), new(""), item.Gain)));
        }

        rows.Add(Sum(ReportRowStyle.Total, "已實現兌換損益合計（利益減損失）", realized.Values.Sum(item => item.Gain)));
        if (unrealized.Count > 0)
        {
            rows.Add(Title("未實現兌換損益（年底評價與迴轉，不計入上面的合計）"));
            rows.AddRange(unrealized.Values.Select(item => Entry(item.First, new(""), new(""), new(""), new(""), item.Gain)));
            rows.Add(Sum(ReportRowStyle.Subtotal, "未實現兌換損益合計", unrealized.Values.Sum(item => item.Gain)));
        }

        return (
            [
                Code("日期"), Code("傳票"), new("摘要", ReportColumnKind.Text), Amount("原幣增減"), Amount("新臺幣增減"), Amount("原幣餘額"), Amount("新臺幣餘額"),
                Amount("兌換損益"),
            ],
            rows, null);

        // 期間內每張傳票的兌換損益，依傳票順序
        Dictionary<Ulid, (ExchangeEntry First, decimal Gain)> Gains(string gain, string loss) => entries
            .Where(entry => entry.Date >= range.From && (entry.Account.Role == gain || entry.Account.Role == loss)).GroupBy(entry => entry.VoucherId)
            .ToDictionary(group => group.Key, group => (group.First(), -group.Sum(entry => entry.Amount)));

        static ReportRow Title(string name) => new(ReportRowStyle.Heading, [new(""), new(""), new(name), .. Enumerable.Repeat(new ReportCell(""), 5)]);

        static ReportRow Sum(ReportRowStyle style, string name, decimal gain) =>
            new(style, [new(""), new(""), new(name), .. Enumerable.Repeat(new ReportCell(""), 4), Money(gain)]);

        static ReportRow Entry(ExchangeEntry entry, ReportCell foreign, ReportCell amount, ReportCell foreignBalance, ReportCell balance, decimal gain) => new(
            ReportRowStyle.Normal, [new($"{entry.Date:yyyy-MM-dd}"), new(entry.Number.ToString()), new(entry.Description), foreign, amount, foreignBalance, balance, OrBlank(gain)],
            new ReportLink(null, entry.VoucherId.ToString()));
    }

    private static List<ReportRow> Section(
        ReportRequest request, string name, string totalName, IReadOnlyList<AccountAmount> current, IReadOnlyList<AccountAmount> previous)
    {
        var accounts = Accounts(request, current, previous);
        var total = Statement(ReportRowStyle.Subtotal, totalName, current.Sum(item => item.Amount), previous.Sum(item => item.Amount));
        return accounts.Count > 0 ? [Heading(name, 4), .. accounts, total] : [total];
    }

    /// <summary>兩段期間都是 0 的科目不列出。</summary>
    private static List<ReportRow> Accounts(ReportRequest request, IReadOnlyList<AccountAmount> current, IReadOnlyList<AccountAmount> previous) =>
    [
        .. current.Zip(previous).Where(pair => (pair.First.Amount, pair.Second.Amount) != (0, 0)).Select(pair =>
            Statement(ReportRowStyle.Normal, Display(pair.First.Account), pair.First.Amount, pair.Second.Amount) with { Link = LedgerOf(request, pair.First.Account) }),
    ];

    private static ReportRow Statement(ReportRowStyle style, string name, decimal current, decimal previous) =>
        new(style, [new(name), Money(current), Money(previous), Money(current - previous)]);

    private static ReportRow Heading(string name, int columns) =>
        new(ReportRowStyle.Heading, [new(name), .. Enumerable.Repeat(new ReportCell(""), columns - 1)]);

    private static ReportLink LedgerOf(ReportRequest request, Account account) =>
        new(request with { Kind = ReportKind.GeneralLedger, AccountId = account.Id.ToString() }, null);

    private static ReportColumn[] Compared(string current, string previous) => [.. StatementColumns, Amount(current), Amount(previous), Amount("增減")];

    private static ReportColumn Amount(string name) => new(name, ReportColumnKind.Amount);

    private static ReportColumn Code(string name) => new(name, ReportColumnKind.Code);

    private static ReportCell Money(decimal amount) => new(Report.Format(amount), amount);

    /// <summary>借貸兩欄中，沒有金額的一邊留白。</summary>
    private static ReportCell OrBlank(decimal amount) => amount == 0 ? new("") : Money(amount);

    private static string Display(Account account) => $"{account.Code} {account.Name}";

    private static string Text(LedgerEntry entry) => entry.Memo.Length > 0 && entry.Memo != entry.Description ? $"{entry.Description}（{entry.Memo}）" : entry.Description;

    private static string? Unequal(string name, decimal difference) =>
        difference == 0 ? null : $"{name}不相等，相差 {Report.Format(Math.Abs(difference))} 元。資料可能損壞，請停止輸入並從備份還原。";
}
