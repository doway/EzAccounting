using System.Globalization;
using EzAccounting.Core;
using EzAccounting.Data;

namespace EzAccounting.Application;

public enum EntryMode
{
    Income,
    Expense,
    Transfer,
    General,
    Opening,
}

/// <summary>一筆分錄。借方與貸方只填一邊，另一邊為 0。</summary>
public sealed record LineInput(string AccountId, decimal Debit, decimal Credit, string Memo = "");

public sealed record VoucherInput(EntryMode Mode, DateOnly Date, string Description, IReadOnlyList<LineInput> Lines);

/// <param name="Number">草稿為空字串。</param>
/// <param name="Amount">借方總額。</param>
public sealed record VoucherListItem(
    string Id, DateOnly Date, string Number, string KindName, string Description, bool IsPosted, bool IsReversed, decimal Amount)
{
    public string StatusName => !IsPosted ? "草稿" : IsReversed ? "已沖銷" : "已過帳";
}

public sealed record VoucherLineView(string AccountId, string AccountName, decimal Debit, decimal Credit, string Memo);

/// <param name="Mode">沖銷等由系統產生的傳票為 null，不能在畫面上編輯。</param>
/// <param name="ReversesNumber">這張是沖銷傳票時，原傳票的號碼。</param>
/// <param name="ReversedByNumber">這張已被沖銷時，沖銷傳票的號碼。</param>
/// <param name="DocumentId">由憑證產生的傳票（含它的沖銷傳票）才有值。</param>
/// <param name="IsFromPayPal">由 PayPal 頁入帳的傳票，也要在那裡取消。</param>
public sealed record VoucherDetail(
    string Id, EntryMode? Mode, string KindName, DateOnly Date, string Description, string Number,
    string? ReversesNumber, string? ReversedByNumber, IReadOnlyList<VoucherLineView> Lines, string? DocumentId, bool IsFromPayPal)
{
    public bool IsPosted => Number.Length > 0;

    public bool CanReverse => IsPosted && ReversesNumber is null && ReversedByNumber is null && !IsFromPayPal;
}

/// <summary>簡易輸入可以選的科目。</summary>
/// <param name="From">錢的來源（貸方）。</param>
/// <param name="To">錢的去處（借方）。</param>
public sealed record EntryChoices(IReadOnlyList<AccountItem> From, IReadOnlyList<AccountItem> To);

public sealed class VoucherService
{
    private static readonly IReadOnlyDictionary<EntryMode, string> Kinds = new Dictionary<EntryMode, string>
    {
        [EntryMode.Income] = VoucherKind.Income,
        [EntryMode.Expense] = VoucherKind.Expense,
        [EntryMode.Transfer] = VoucherKind.Transfer,
        [EntryMode.General] = VoucherKind.General,
        [EntryMode.Opening] = VoucherKind.Opening,
    };

    private static readonly IReadOnlyDictionary<string, string> KindNames = new Dictionary<string, string>
    {
        [VoucherKind.Income] = "收入",
        [VoucherKind.Expense] = "支出",
        [VoucherKind.Transfer] = "轉帳",
        [VoucherKind.General] = "一般分錄",
        [VoucherKind.Opening] = "開帳",
        [VoucherKind.Reversal] = "沖銷",
        [VoucherKind.Document] = "憑證",
        [VoucherKind.VatSettlement] = "營業稅結轉",
        [VoucherKind.PayPal] = "PayPal",
        [VoucherKind.ExchangeRevaluation] = "外幣評價",
    };

    // 收付款時最常用的科目排在最前面
    private static readonly string[] MoneyRoles =
        [AccountRole.Bank, AccountRole.Cash, AccountRole.OwnerAccount, AccountRole.AccountsReceivable, AccountRole.AccountsPayable];

    private readonly Ledger _ledger;
    private readonly TimeProvider _timeProvider;

    internal VoucherService(Ledger ledger, TimeProvider timeProvider)
    {
        _ledger = ledger;
        _timeProvider = timeProvider;
    }

    /// <summary>台灣的今天，不受電腦時區影響。</summary>
    public DateOnly Today => TaiwanDate.Today(_timeProvider);

    /// <param name="month">例如 2026-01；null 代表全部。</param>
    public IReadOnlyList<VoucherListItem> List(string? month = null) => UserErrorException.Translate(() =>
        _ledger.Vouchers.List(month is null ? null : AccountingMonth.Parse(month)).Select(summary => new VoucherListItem(
            summary.Id.ToString(), summary.Date, summary.Number?.ToString() ?? "", KindName(summary.Kind), summary.Description,
            summary.Number is not null, summary.IsReversed, summary.Amount)).ToList());

    public VoucherDetail Get(string id) => UserErrorException.Translate(() =>
    {
        var voucher = _ledger.Vouchers.Get(Ulid.Parse(id));
        var names = _ledger.Accounts.List().ToDictionary(usage => usage.Account.Id, usage => $"{usage.Account.Code} {usage.Account.Name}");
        return new VoucherDetail(
            id,
            Kinds.Where(pair => pair.Value == voucher.Content.Kind).Select(pair => (EntryMode?)pair.Key).FirstOrDefault(),
            KindName(voucher.Content.Kind), voucher.Content.Date, voucher.Content.Description, voucher.Number?.ToString() ?? "",
            NumberOf(voucher.ReversesId), NumberOf(voucher.ReversedById),
            [.. voucher.Content.Lines.Select(line => new VoucherLineView(
                line.AccountId.ToString(), names[line.AccountId], line.Debit, line.Credit, line.Memo))],
            _ledger.Documents.FindByVoucher(voucher.Id)?.ToString(), voucher.Content.Kind == VoucherKind.PayPal);
    });

    /// <summary>啟用中的科目，常用的收付方式排在前面。</summary>
    public EntryChoices Choices(EntryMode mode) => UserErrorException.Translate(() =>
    {
        // PayPal 科目有原幣餘額，只能由「PayPal」頁入帳
        var active = _ledger.Accounts.List().Where(usage => usage.Account.IsActive && !AccountRole.IsPayPal(usage.Account.Role)).ToList();
        var balance = Items(usage => usage.Account.Type is AccountType.Asset or AccountType.Liability or AccountType.Equity);
        return mode switch
        {
            EntryMode.Income => new EntryChoices(
                From: Items(usage => usage.Account.Type is AccountType.Revenue or AccountType.NonOperatingIncome), To: balance),
            EntryMode.Expense => new EntryChoices(
                From: balance,
                To: [
                    .. Items(usage => usage.Account.Type is AccountType.Expense or AccountType.Cost or AccountType.NonOperatingExpense or AccountType.IncomeTax),
                    .. Items(usage => usage.Account.Type is AccountType.Asset && !MoneyRoles.Contains(usage.Account.Role)),
                ]),
            EntryMode.Transfer => new EntryChoices(balance, balance),
            _ => new EntryChoices([.. active.Select(AccountService.ToItem)], [.. active.Select(AccountService.ToItem)]),
        };

        List<AccountItem> Items(Func<AccountUsage, bool> filter) =>
        [
            .. active.Where(filter)
                .OrderBy(usage => Array.IndexOf(MoneyRoles, usage.Account.Role) is >= 0 and var index ? index : int.MaxValue)
                .ThenBy(usage => usage.Account.Code, StringComparer.Ordinal)
                .Select(AccountService.ToItem),
        ];
    });

    /// <summary>由簡易輸入產生分錄，供儲存前預覽。</summary>
    public static IReadOnlyList<LineInput> BuildSimple(EntryMode mode, decimal amount, string fromId, string toId)
    {
        var (from, to) = (Ulid.Parse(fromId), Ulid.Parse(toId));
        var lines = mode switch
        {
            EntryMode.Income => SimpleEntry.Income(amount, receivedIn: to, revenue: from),
            EntryMode.Expense => SimpleEntry.Expense(amount, paidFrom: from, purpose: to),
            EntryMode.Transfer => SimpleEntry.Transfer(amount, from, to),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "這種輸入方式要自行填寫分錄。"),
        };
        return [.. lines.Select(line => new LineInput(line.AccountId.ToString(), line.Debit, line.Credit))];
    }

    /// <param name="id">要取代的草稿；null 代表新增。</param>
    /// <returns>草稿的識別碼。</returns>
    public string SaveDraft(string? id, VoucherInput input) => UserErrorException.Translate(() =>
    {
        var paypal = _ledger.Accounts.List().Where(usage => AccountRole.IsPayPal(usage.Account.Role)).Select(usage => usage.Account.Id.ToString()).ToHashSet();
        if (input.Lines.Any(line => paypal.Contains(line.AccountId)))
        {
            throw new AccountingException(AccountingError.PayPalAccountLocked);
        }

        var content = new VoucherContent(
            Kinds[input.Mode], input.Date, input.Description.Trim(),
            [.. input.Lines.Select(line => new JournalLine(Ulid.Parse(line.AccountId), line.Debit, line.Credit, line.Memo.Trim()))]);
        if (id is null)
        {
            return _ledger.Vouchers.CreateDraft(content).ToString();
        }

        _ledger.Vouchers.UpdateDraft(Ulid.Parse(id), content);
        return id;
    });

    public void DeleteDraft(string id) => UserErrorException.Translate(() => _ledger.Vouchers.DeleteDraft(Ulid.Parse(id)));

    /// <returns>傳票號碼。</returns>
    public string Post(string id) => UserErrorException.Translate(() => _ledger.Vouchers.Post(Ulid.Parse(id)).ToString());

    /// <returns>沖銷傳票的識別碼。</returns>
    public string Reverse(string id, DateOnly date) => UserErrorException.Translate(() =>
    {
        var original = _ledger.Vouchers.Get(Ulid.Parse(id));
        return _ledger.Vouchers.Reverse(
            original.Id, date, string.Create(CultureInfo.InvariantCulture, $"沖銷 {original.Number}：{original.Content.Description}")).ToString();
    });

    private static string KindName(string kind) => KindNames.GetValueOrDefault(kind, kind);

    private string? NumberOf(Ulid? id) => id is { } value ? _ledger.Vouchers.Get(value).Number?.ToString() : null;
}
