using System.Globalization;
using EzAccounting.Core;
using EzAccounting.Data;

namespace EzAccounting.Application;

public enum PayPalImportStatus
{
    New,
    Existing,

    /// <summary>還沒完成、沒有成立或不影響餘額，不需要匯入。</summary>
    Skipped,
    Problem,
}

/// <param name="Amounts">總額與手續費；沒有解析時為空字串。</param>
/// <param name="Message">原因或提醒；沒有時為空字串。</param>
public sealed record PayPalImportRow(
    int LineNumber, PayPalImportStatus Status, string TimeText, string TypeName, string Counterpart, string Amounts, string KindName, string Message)
{
    public string StatusName => Status switch
    {
        PayPalImportStatus.New => "新增",
        PayPalImportStatus.Existing => "已存在",
        PayPalImportStatus.Skipped => "不匯入",
        _ => "有問題",
    };
}

/// <summary>匯入前的預覽，尚未寫入任何資料。</summary>
/// <param name="NeedsDateOrder">要請使用者選擇日期順序後再預覽一次。</param>
/// <param name="UnknownTimeZones">不認得的時區，要請使用者選擇後再預覽一次。</param>
/// <param name="Notes">不影響匯入的提醒。</param>
public sealed record PayPalImportPreview(
    string FileName, IReadOnlyList<PayPalImportRow> Rows, bool NeedsDateOrder, IReadOnlyList<string> UnknownTimeZones, IReadOnlyList<string> Notes)
{
    internal IReadOnlyList<PayPalTransaction> Transactions { get; init; } = [];

    public int NewCount => Transactions.Count;

    public bool NeedsChoice => NeedsDateOrder || UnknownTimeZones.Count > 0;

    public int CountOf(PayPalImportStatus status) => Rows.Count(row => row.Status == status);
}

/// <summary>一個幣別的核對。帳上、待處理與保留中相加，應該等於 PayPal 的餘額。</summary>
/// <param name="BookTwd">帳上的新臺幣帳面。</param>
/// <param name="PayPal">明細最後一筆的餘額；檔案沒有或無法判斷哪一筆最後時為 null。</param>
public sealed record PayPalBalance(string Currency, decimal Book, decimal BookTwd, decimal Pending, decimal Held, decimal? PayPal)
{
    public decimal? Difference => PayPal - (Book + Pending + Held);

    /// <summary>依幣別的小數位數顯示。</summary>
    public string Text(decimal amount) => ExchangePosting.Number(amount, Core.Currency.FromCode(Currency));
}

/// <param name="Kind">分類的代碼，見 <see cref="PayPalDetail.Kinds"/>。</param>
/// <param name="VoucherNumber">還沒入帳時為空字串。</param>
public sealed record PayPalItem(
    string Id, DateOnly Date, string Kind, string KindName, string TypeName, string Counterpart, string Currency, decimal Gross, decimal Fee, decimal Net,
    string StatusName, bool IsPosted, bool IsPending, string VoucherNumber)
{
    public string AmountText => ExchangePosting.Text(Gross, Core.Currency.FromCode(Currency));
}

/// <summary>可以對應的銷項憑證，或換匯的另一列。</summary>
public sealed record PayPalMatch(string Id, string Name, string Currency);

/// <param name="Kinds">可以改成的分類；不能改時為空。</param>
/// <param name="Documents">幣別與金額相同、已過帳而且還沒收款的銷項憑證。</param>
/// <param name="Accounts">對方科目；不需要選擇時為空。</param>
/// <param name="NeedsRate">要輸入匯率。其他收支也可以改填新臺幣金額。</param>
/// <param name="Notes">處理前要知道的事。</param>
/// <param name="VoucherId">已入帳的傳票；沒有時為 null。</param>
/// <param name="CanRemoveImport">這次匯入的交易都沒有入帳過，可以整次復原。</param>
public sealed record PayPalDetail(
    PayPalItem Item, IReadOnlyList<DetailField> Fields, IReadOnlyList<Choice> Kinds, IReadOnlyList<PayPalMatch> Documents, IReadOnlyList<PayPalMatch> Pairs,
    IReadOnlyList<AccountItem> Accounts, bool NeedsRate, IReadOnlyList<string> Notes, string? VoucherId, bool CanRemoveImport, PayPalEntry Suggestion);

/// <summary>入帳時的輸入內容，依分類只使用其中幾項。</summary>
public sealed record PayPalEntry
{
    /// <summary>客戶付款對應的銷項憑證。</summary>
    public string DocumentId { get; init; } = "";

    /// <summary>換匯的另一列。</summary>
    public string PairId { get; init; } = "";

    public string AccountId { get; init; } = "";

    /// <summary>1 單位原幣等於多少新臺幣。換匯時是目的幣別的匯率。</summary>
    public decimal Rate { get; init; }

    public string RateSource { get; init; } = "";

    /// <summary>提領時是銀行實際入帳的新臺幣；其他收支可以用新臺幣金額代替匯率。</summary>
    public decimal TwdAmount { get; init; }
}

/// <param name="Result">兌換損益的說明；沒有損益時為空字串。</param>
public sealed record PayPalPostingPreview(DateOnly Date, string Description, IReadOnlyList<VoucherLineView> Lines, string Result);

/// <summary>PayPal 明細的匯入、入帳與核對。只讀取使用者選擇的檔案，不連線 PayPal。</summary>
public sealed class PayPalService
{
    private const int MaxSourceLength = 100;

    private static readonly IReadOnlyDictionary<PayPalKind, string> KindNames = new Dictionary<PayPalKind, string>
    {
        [PayPalKind.Receipt] = "客戶付款",
        [PayPalKind.Conversion] = "換匯",
        [PayPalKind.Withdrawal] = "提領到銀行",
        [PayPalKind.Other] = "其他收支",
        [PayPalKind.Hold] = "保留款（不入帳）",
        [PayPalKind.Unknown] = "待分類",
    };

    private readonly Ledger _ledger;
    private readonly TimeProvider _timeProvider;

    internal PayPalService(Ledger ledger, TimeProvider timeProvider)
    {
        _ledger = ledger;
        _timeProvider = timeProvider;
    }

    public static IReadOnlyList<Choice> DateOrders { get; } =
        [new(nameof(PayPalDateOrder.MonthFirst), "月/日/年（美國）"), new(nameof(PayPalDateOrder.DayFirst), "日/月/年")];

    public static IReadOnlyList<Choice> TimeZones { get; } =
    [
        new("Asia/Taipei", "台灣"), new("America/Los_Angeles", "美國太平洋"), new("America/Denver", "美國山區"), new("America/Chicago", "美國中部"),
        new("America/New_York", "美國東部"), new("Europe/London", "英國"), new("Europe/Paris", "歐洲中部"), new("Asia/Tokyo", "日本"),
        new("Asia/Singapore", "新加坡"), new("Australia/Sydney", "澳洲東部"),
    ];

    /// <summary>讀取明細並比對已匯入的交易，不寫入任何資料。</summary>
    /// <param name="dateOrder">來自 <see cref="DateOrders"/>；檔案可以判斷時不使用。</param>
    /// <param name="timeZone">來自 <see cref="TimeZones"/>；只用於不認得的時區。</param>
    public PayPalImportPreview PreviewImport(string path, string dateOrder = "", string timeZone = "") => UserErrorException.Translate(() =>
    {
        var file = PayPalFile.Parse(
            InputFile.Read(path, "PayPal 的交易明細"),
            new PayPalFileOptions(dateOrder.Length > 0 ? Enum.Parse<PayPalDateOrder>(dateOrder) : null, timeZone.Length > 0 ? timeZone : null), _timeProvider.GetUtcNow());
        var existing = _ledger.PayPal.List().Select(item => item.Transaction).ToDictionary(KeyOf);
        var transactions = new List<PayPalTransaction>();
        var rows = file.Rows.Select(row =>
        {
            var status = row.Status switch
            {
                PayPalRowStatus.Problem => PayPalImportStatus.Problem,
                PayPalRowStatus.Skipped => PayPalImportStatus.Skipped,
                _ => PayPalImportStatus.New,
            };
            var message = row.Message;
            if (row.Transaction is { } item)
            {
                if (!existing.TryGetValue(KeyOf(item), out var known))
                {
                    transactions.Add(item);
                }
                else if ((known.Gross, known.Fee) == (item.Gross, item.Fee))
                {
                    status = PayPalImportStatus.Existing;
                }
                else
                {
                    (status, message) = (PayPalImportStatus.Problem, "和已經匯入的同一筆交易金額不同，請到 PayPal 確認。");
                }
            }

            return new PayPalImportRow(
                row.LineNumber, status, row.Transaction is { } parsed ? Taiwan(parsed.OccurredAt) : row.TimeText, row.TypeName, row.Name,
                row.Transaction is { } amounts ? AmountText(amounts) : row.CurrencyCode, row.Transaction is { } kind ? KindNames[kind.Kind] : "", message);
        }).OrderByDescending(row => row.Status == PayPalImportStatus.Problem).ToList();
        if (file is { Rows.Count: 0, NeedsDateOrder: false, UnknownTimeZones.Count: 0 })
        {
            throw new UserErrorException("檔案裡沒有任何交易。");
        }

        string[] notes = file.HasEventCodes ? [] : ["檔案沒有 Transaction Event Code，分類依類型的文字判斷。下載時勾選這個欄位會更準確。"];
        return new PayPalImportPreview(Path.GetFileName(path), rows, file.NeedsDateOrder, file.UnknownTimeZones, notes) { Transactions = transactions };

        static (string, Currency, bool) KeyOf(PayPalTransaction item) => (item.Code, item.Currency, item.IsInflow);
    });

    /// <summary>寫入預覽中標示為新增的交易，全部成功或全部不生效。</summary>
    public void Import(PayPalImportPreview preview) => UserErrorException.Translate(() => _ledger.PayPal.Import(preview.Transactions));

    /// <summary>復原包含這筆交易的整次匯入。任何一筆入帳過就不能復原。</summary>
    public void RemoveImport(string id) => UserErrorException.Translate(() => _ledger.PayPal.RemoveImport(Ulid.Parse(id)));

    /// <summary>有交易的每個幣別。</summary>
    public IReadOnlyList<PayPalBalance> Balances() => UserErrorException.Translate(() =>
    {
        var positions = _ledger.PayPal.Balances().Where(balance => AccountRole.IsPayPal(balance.Account.Role)).ToDictionary(balance => balance.Currency, balance => balance.Position);
        return _ledger.PayPal.List().GroupBy(item => item.Transaction.Currency).OrderBy(group => IndexOf(group.Key)).Select(group =>
        {
            var position = positions.GetValueOrDefault(group.Key);
            return new PayPalBalance(
                group.Key.Code, position.Amount, position.Book, group.Where(item => item.IsPending).Sum(item => item.Transaction.Net),
                group.Where(item => !item.IsPosted && !item.IsPending).Sum(item => item.Transaction.Net), LastBalance([.. group.Select(item => item.Transaction)]));
        }).ToList();

        static int IndexOf(Currency currency) => Currency.All.TakeWhile(item => item != currency).Count();
    });

    /// <summary>由新到舊。</summary>
    public IReadOnlyList<PayPalItem> List(bool pendingOnly = false) => UserErrorException.Translate(() =>
        _ledger.PayPal.List().Where(item => !pendingOnly || item.IsPending).Reverse().Select(ToItem).ToList());

    public PayPalDetail Get(string id) => UserErrorException.Translate(() =>
    {
        var all = _ledger.PayPal.List();
        var stored = Find(all, id);
        var item = stored.Transaction;
        var isEditable = stored is { IsPosted: false };
        var documents = isEditable && item.Kind == PayPalKind.Receipt ? Documents(item) : [];
        var pairs = isEditable && item.Kind == PayPalKind.Conversion ? Pairs(all, stored) : [];
        var accounts = isEditable ? Accounts(item) : [];
        var suggested = item.Kind == PayPalKind.Withdrawal ? AccountRole.Bank : PayPalTypes.SuggestRole(item);
        var suggestedId = suggested is null ? "" : _ledger.Accounts.ByRole(suggested).Id.ToString();
        var pair = BestPair(pairs, stored);
        return new PayPalDetail(
            ToItem(stored), Fields(stored), isEditable ? Kinds(item) : [], [.. documents.Select(document => new PayPalMatch(document.Id.ToString(), NameOf(document.Document), item.Currency.Code))],
            [.. pairs.Select(other => new PayPalMatch(other.Id.ToString(), $"{Taiwan(other.Transaction.OccurredAt)} {AmountText(other.Transaction)}", other.Transaction.Currency.Code))],
            accounts, isEditable && item.Kind switch
            {
                PayPalKind.Receipt or PayPalKind.Other => item.Currency != Currency.Twd,
                PayPalKind.Conversion => item.Currency != Currency.Twd && pairs.Any(other => other.Transaction.Currency != Currency.Twd),
                _ => false,
            },
            isEditable ? Notes(all, stored, documents.Count, pairs.Count) : [], stored.VoucherId?.ToString(),
            !all.Any(other => other.ImportedAt == stored.ImportedAt && other.HasHistory),
            new PayPalEntry
            {
                DocumentId = documents.Count == 1 ? documents[0].Id.ToString() : "",
                PairId = pair?.Id.ToString() ?? "",
                AccountId = accounts.Any(account => account.Id == suggestedId) ? suggestedId : "",
            });
    });

    public void SetKind(string id, string kind) => UserErrorException.Translate(() =>
    {
        var stored = Find(_ledger.PayPal.List(), id);
        if (!Kinds(stored.Transaction).Any(choice => choice.Code == kind))
        {
            throw new UserErrorException("這筆交易不能改成這個分類。");
        }

        _ledger.PayPal.SetKind(stored.Id, Enum.Parse<PayPalKind>(kind));
    });

    /// <summary>用這筆收款的日期、對象與金額，準備一張新的銷項憑證。號碼與課稅別由使用者確認。</summary>
    public DocumentInput PrefillDocument(string id) => UserErrorException.Translate(() =>
    {
        var item = Find(_ledger.PayPal.List(), id).Transaction;
        return new DocumentInput
        {
            Type = DocumentType.SalesElectronic.Code,
            IssuedOn = item.OccurredOn,
            CounterpartName = item.CounterpartName,
            Description = item.InvoiceNumber.Length > 0 ? $"PayPal {item.InvoiceNumber}" : "PayPal",
            Currency = item.Currency == Currency.Twd ? "" : item.Currency.Code,
            ForeignAmount = item.Currency == Currency.Twd ? 0 : item.Gross,
            Amount = item.Currency == Currency.Twd ? item.Gross : 0,
            AccountId = _ledger.Accounts.ByRole(AccountRole.ServiceRevenue).Id.ToString(),
            SettlementAccountId = _ledger.Accounts.ByRole(AccountRole.AccountsReceivable).Id.ToString(),
        };
    });

    /// <summary>計算會產生的傳票，不寫入任何資料。</summary>
    /// <exception cref="UserErrorException">內容還沒填完或不正確。</exception>
    public PayPalPostingPreview Preview(string id, PayPalEntry entry) => UserErrorException.Translate(() =>
    {
        var (ids, documentId, prepare) = Prepare(id, entry);
        var (voucher, accounts) = _ledger.PayPal.Preview(ids, documentId, prepare);
        var result = voucher.Lines.Where(line => accounts[line.AccountId].Role is AccountRole.ExchangeGain or AccountRole.ExchangeLoss).Sum(line => line.Credit - line.Debit);
        return new PayPalPostingPreview(
            voucher.Date, voucher.Description,
            [.. voucher.Lines.Select(line => new VoucherLineView(line.AccountId.ToString(), $"{accounts[line.AccountId].Code} {accounts[line.AccountId].Name}", line.Debit, line.Credit, line.Memo))],
            result == 0 ? "" : $"{(result > 0 ? "兌換利益" : "兌換損失")} {Report.Format(Math.Abs(result))} 元");
    });

    /// <returns>傳票號碼。</returns>
    public string Post(string id, PayPalEntry entry) => UserErrorException.Translate(() =>
    {
        var (ids, documentId, prepare) = Prepare(id, entry);
        return _ledger.PayPal.Post(ids, documentId, prepare).ToString();
    });

    /// <summary>以沖銷傳票取消入帳，回到待處理。只能從同一個幣別最近一筆開始。</summary>
    public void Undo(string id) => UserErrorException.Translate(() =>
    {
        var voucherId = Find(_ledger.PayPal.List(), id).VoucherId ?? throw new AccountingException(AccountingError.ReversalTargetInvalid);
        var original = _ledger.Vouchers.Get(voucherId);
        var date = new DocumentDrafting(_ledger, _timeProvider).OpenDate(_ledger.PayPal.EarliestReversal(voucherId));
        _ledger.Vouchers.Reverse(voucherId, date, $"沖銷 {original.Number}：{original.Content.Description}");
    });

    private static StoredPayPalTransaction Find(IReadOnlyList<StoredPayPalTransaction> all, string id) =>
        all.FirstOrDefault(item => item.Id == Ulid.Parse(id)) ?? throw new AccountingException(AccountingError.PayPalPosted);

    /// <returns>交易（換匯時來源在前）、對應的憑證，以及在交易內計算傳票的函式。</returns>
    private (IReadOnlyList<Ulid> Ids, Ulid? DocumentId, Func<PayPalSources, VoucherContent> Prepare) Prepare(string id, PayPalEntry entry)
    {
        var all = _ledger.PayPal.List();
        var stored = Find(all, id);
        var item = stored.Transaction;
        if (!stored.IsPending)
        {
            throw new AccountingException(AccountingError.PayPalPosted);
        }

        if (item.Net == 0 || (item.Net > 0) != (item.Gross > 0))
        {
            throw new UserErrorException("手續費大於或等於總額，還不支援這種交易。");
        }

        // 以下都在交易開始前讀取，因為它們會開啟自己的連線
        var drafting = new DocumentDrafting(_ledger, _timeProvider);
        var receivable = _ledger.Accounts.ByRole(AccountRole.AccountsReceivable).Id;
        switch (item.Kind)
        {
            case PayPalKind.Receipt:
                var documentId = entry.DocumentId.Length > 0 ? Ulid.Parse(entry.DocumentId)
                    : throw new UserErrorException("請選擇這筆收款對應的銷項憑證。收入由憑證入帳，營業稅才不會漏報。");
                var receiptRate = RateOf(item.Currency, entry);
                return ([stored.Id], documentId, sources =>
                {
                    var document = sources.Document!;
                    if (!IsMatch(document, item, receivable))
                    {
                        throw new UserErrorException("這張憑證不能對應這筆收款：必須已過帳、收款方式是應收帳款、幣別和金額相同，而且還沒收款。");
                    }

                    return Content(sources, $"收款 {document.Document.Number}", ExchangePosting.Receipt(
                        item, receivable, document.Document.Total, document.Document.Foreign, receiptRate, AccountsOf(sources, item.Currency)));
                });

            case PayPalKind.Other:
                var counter = AccountOf("請選擇對方科目。");
                var (value, rate) = ValueOf(item, entry);
                return ([stored.Id], null, sources => Content(sources, "", ExchangePosting.Other(
                    item, counter, value, rate, sources.PositionOf(item.Currency), AccountsOf(sources, item.Currency))));

            case PayPalKind.Withdrawal:
                var bank = AccountOf("請選擇存入的銀行科目。");
                if (entry.TwdAmount <= 0 || !IsTwd(entry.TwdAmount))
                {
                    throw new UserErrorException("請填寫銀行實際入帳的新臺幣金額。");
                }

                if (item.Currency == Currency.Twd && entry.TwdAmount > -item.Gross)
                {
                    throw new UserErrorException("銀行入帳的金額不能大於提領的金額。");
                }

                return ([stored.Id], null, sources => Content(sources, "", ExchangePosting.Withdrawal(
                    item, bank, entry.TwdAmount, sources.PositionOf(item.Currency), AccountsOf(sources, item.Currency))));

            case PayPalKind.Conversion:
                var pair = Pairs(all, stored).FirstOrDefault(other => other.Id.ToString() == entry.PairId)
                    ?? throw new UserErrorException("請選擇換匯的另一列。找不到時，請確認明細包含這次換匯的兩個幣別。");
                var (from, to) = item.IsInflow ? (pair, stored) : (stored, pair);
                var target = from.Transaction.Currency == Currency.Twd ? new RateInput(1, "") : RateOf(to.Transaction.Currency, entry);
                return ([from.Id, to.Id], null, sources => Content(sources, "", ExchangePosting.Conversion(
                    from.Transaction, to.Transaction, target, sources.PositionOf(from.Transaction.Currency), AccountsOf(sources, from.Transaction.Currency),
                    sources.AccountOf(AccountRole.PayPal(to.Transaction.Currency)).Id)));

            default:
                throw new UserErrorException("請先選擇這筆交易的分類。");
        }

        Ulid AccountOf(string message) => Accounts(item).Any(account => account.Id == entry.AccountId) ? Ulid.Parse(entry.AccountId) : throw new UserErrorException(message);

        // 日期不早於同一幣別最後的傳票，平均成本才能依傳票順序重算
        VoucherContent Content(PayPalSources sources, string subject, IReadOnlyList<JournalLine> lines)
        {
            var occurred = sources.Transactions.Max(other => other.Transaction.OccurredOn);
            var date = drafting.OpenDate(new[] { occurred, sources.LastDate ?? occurred, sources.DocumentVoucherDate ?? occurred }.Max());
            var parts = new[] { "PayPal", KindNames[item.Kind], subject, item.CounterpartName, date == occurred ? "" : string.Create(CultureInfo.InvariantCulture, $"（實際日期 {occurred:yyyy-MM-dd}）") };
            return new VoucherContent(VoucherKind.PayPal, date, string.Join(' ', parts.Where(part => part.Length > 0)), lines);
        }
    }

    private static ExchangeAccounts AccountsOf(PayPalSources sources, Currency currency) => new(
        sources.AccountOf(AccountRole.PayPal(currency)).Id, sources.AccountOf(AccountRole.FeeExpense).Id,
        sources.AccountOf(AccountRole.ExchangeGain).Id, sources.AccountOf(AccountRole.ExchangeLoss).Id);

    private static RateInput RateOf(Currency currency, PayPalEntry entry) => currency == Currency.Twd ? new RateInput(1, "")
        : !ExchangeRate.IsValid(entry.Rate) ? throw new UserErrorException($"請填寫匯率：1 {currency.Code} 等於多少新臺幣，最多 8 位小數。")
        : entry.RateSource.Trim() is not { Length: > 0 and <= MaxSourceLength } source ? throw new UserErrorException($"請填寫匯率來源，例如「某銀行 2026-03-05 即期買入」，最多 {MaxSourceLength} 個字。")
        : new RateInput(entry.Rate, source);

    /// <returns>總額的新臺幣金額，以及手續費使用的匯率。</returns>
    private static (decimal Value, RateInput Rate) ValueOf(PayPalTransaction item, PayPalEntry entry)
    {
        var gross = Math.Abs(item.Gross);
        if (item.Currency == Currency.Twd)
        {
            return (gross, new RateInput(1, ""));
        }

        if (entry.TwdAmount == 0)
        {
            var input = RateOf(item.Currency, entry);
            return (ExchangePosting.ToTwd(gross, input.Rate), input);
        }

        if (entry.Rate != 0)
        {
            throw new UserErrorException("匯率和新臺幣金額只能填一個。");
        }

        var rate = IsTwd(entry.TwdAmount) && entry.TwdAmount is > 0 and < 1_000_000_000_000m ? ExchangePosting.RateOf(entry.TwdAmount, gross) : 0;
        return ExchangeRate.IsValid(rate) ? (entry.TwdAmount, new RateInput(rate, "依新臺幣金額")) : throw new UserErrorException("新臺幣金額不正確，請重新確認。");
    }

    private static bool IsTwd(decimal amount) => decimal.Round(amount, Currency.Twd.DecimalPlaces) == amount;

    /// <summary>收款只能對應幣別與金額都相同的憑證，差額才能確定來自匯率。</summary>
    private static bool IsMatch(StoredDocument document, PayPalTransaction item, Ulid receivable) =>
        document is { IsRemoved: false, IsPosted: true, IsPaid: false, Document: { Type: { IsPurchase: false, IsAllowance: false }, NeedsVoucher: true } }
        && document.Document.SettlementAccountId == receivable
        && (item.Currency == Currency.Twd
            ? document.Document.Foreign is null && document.Document.Total == item.Gross
            : document.Document.Foreign is { } foreign && foreign.Currency == item.Currency && foreign.Amount == item.Gross);

    private List<StoredDocument> Documents(PayPalTransaction item)
    {
        var receivable = _ledger.Accounts.ByRole(AccountRole.AccountsReceivable).Id;
        return [.. _ledger.Documents.List().Where(document => IsMatch(document, item, receivable))];
    }

    private static string NameOf(TaxDocument document) => string.Join(' ', new[]
    {
        document.IssuedOn?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? document.Month.ToString(), document.Number, document.CounterpartName,
        document.Foreign is { } foreign ? ExchangePosting.Text(foreign.Amount, foreign.Currency) : "", $"{Report.Format(document.Total)} 元",
    }.Where(part => part.Length > 0));

    /// <summary>還沒處理、方向相反而且幣別不同的換匯。</summary>
    private static List<StoredPayPalTransaction> Pairs(IReadOnlyList<StoredPayPalTransaction> all, StoredPayPalTransaction stored) =>
        [.. all.Where(other => other.IsPending && other.Transaction.Kind == PayPalKind.Conversion && other.Transaction.IsInflow != stored.Transaction.IsInflow
            && other.Transaction.Currency != stored.Transaction.Currency).OrderBy(other => (other.Transaction.OccurredAt - stored.Transaction.OccurredAt).Duration())];

    /// <summary>先比對編號，再比對時間；只有剛好一筆符合時才自動選取。</summary>
    private static StoredPayPalTransaction? BestPair(List<StoredPayPalTransaction> pairs, StoredPayPalTransaction stored)
    {
        var item = stored.Transaction;
        var linked = pairs.Where(other => other.Transaction is var code && (code.Code == item.Code || code.Code == item.ReferenceCode || code.ReferenceCode == item.Code
            || (item.ReferenceCode.Length > 0 && code.ReferenceCode == item.ReferenceCode))).ToList();
        var sameTime = pairs.Where(other => other.Transaction.OccurredAt == item.OccurredAt).ToList();
        return linked.Count == 1 ? linked[0] : linked.Count == 0 && sameTime.Count == 1 ? sameTime[0] : linked.Intersect(sameTime).ToList() is [var both] ? both : null;
    }

    /// <summary>
    /// 不列出營業收入：收入一定要由憑證入帳，否則申報書會少列。收款也不能直接沖銷應收帳款。
    /// </summary>
    private List<AccountItem> Accounts(PayPalTransaction item)
    {
        var active = _ledger.Accounts.List().Where(usage => usage.Account.IsActive && !AccountRole.IsPayPal(usage.Account.Role));
        return item.Kind switch
        {
            PayPalKind.Withdrawal => [.. active.Where(usage => usage.Account.Type == AccountType.Asset).OrderByDescending(usage => usage.Account.Role == AccountRole.Bank).Select(AccountService.ToItem)],
            PayPalKind.Other =>
            [
                .. active.Where(usage => usage.Account.Type != AccountType.Revenue && !(item.IsInflow && usage.Account.Role == AccountRole.AccountsReceivable))
                    .Select(AccountService.ToItem),
            ],
            _ => [],
        };
    }

    /// <summary>程式認得的付款不能標示為不入帳，避免繞過漏報的檢查。</summary>
    private static IReadOnlyList<Choice> Kinds(PayPalTransaction item)
    {
        PayPalKind[] kinds = PayPalTypes.Classify(item) switch
        {
            PayPalKind.Unknown => item.IsInflow
                ? [PayPalKind.Receipt, PayPalKind.Other, PayPalKind.Conversion, PayPalKind.Hold]
                : [PayPalKind.Other, PayPalKind.Withdrawal, PayPalKind.Conversion, PayPalKind.Hold],
            PayPalKind.Receipt or PayPalKind.Other => item.IsInflow ? [PayPalKind.Receipt, PayPalKind.Other] : [PayPalKind.Other, PayPalKind.Withdrawal],
            _ => [],
        };
        return [.. kinds.Select(kind => new Choice(kind.ToString(), KindNames[kind]))];
    }

    private static List<string> Notes(IReadOnlyList<StoredPayPalTransaction> all, StoredPayPalTransaction stored, int documents, int pairs)
    {
        var item = stored.Transaction;
        var notes = new List<string>();
        var earlier = all.Count(other => other.IsPending && other.Transaction.Currency == item.Currency && other.Transaction.OccurredAt < item.OccurredAt);
        if (earlier > 0 && stored.IsPending)
        {
            notes.Add($"還有 {earlier} 筆較早的 {item.Currency.Code} 交易沒有處理。建議依時間順序處理，平均成本才會符合實際情況。");
        }

        if (item.Kind == PayPalKind.Receipt && documents == 0)
        {
            notes.Add("找不到幣別和金額相同的銷項憑證。請先登錄憑證並過帳，收款方式選「應收帳款」。");
        }

        if (item.Kind == PayPalKind.Conversion && pairs == 0)
        {
            notes.Add("找不到換匯的另一列。請確認下載的明細包含所有幣別。");
        }

        if (item.Kind == PayPalKind.Other && item.IsInflow)
        {
            notes.Add("如果這是客戶付的款項，請把分類改成「客戶付款」並對應銷項憑證，否則會漏報銷售額。");
        }

        if (item.Kind == PayPalKind.Other && PayPalTypes.SuggestRole(item) == AccountRole.AccountsReceivable)
        {
            notes.Add("退款給客戶時，請先在「憑證」頁登錄銷貨折讓單，收付方式選「應收帳款」並過帳，再把折讓單的總額填在新臺幣金額。");
        }

        return notes;
    }

    private static PayPalItem ToItem(StoredPayPalTransaction stored)
    {
        var item = stored.Transaction;
        return new PayPalItem(
            stored.Id.ToString(), item.OccurredOn, item.Kind.ToString(), KindNames[item.Kind], item.TypeName, item.CounterpartName, item.Currency.Code, item.Gross, item.Fee, item.Net,
            stored.IsPosted ? "已入帳" : item.Kind switch { PayPalKind.Hold => "不入帳", PayPalKind.Unknown => "待分類", _ => "待處理" },
            stored.IsPosted, stored.IsPending, stored.VoucherNumber?.ToString() ?? "");
    }

    private static List<DetailField> Fields(StoredPayPalTransaction stored)
    {
        var item = stored.Transaction;
        (string Name, string Value)[] fields =
        [
            ("時間（台灣）", Taiwan(item.OccurredAt)), ("類型", item.EventCode.Length > 0 ? $"{item.TypeName}（{item.EventCode}）" : item.TypeName), ("對象", item.CounterpartName),
            ("總額", ExchangePosting.Text(item.Gross, item.Currency)), ("手續費", item.Fee == 0 ? "" : ExchangePosting.Text(item.Fee, item.Currency)),
            ("淨額", item.Fee == 0 ? "" : ExchangePosting.Text(item.Net, item.Currency)), ("交易後餘額", item.Balance is { } balance ? ExchangePosting.Text(balance, item.Currency) : ""),
            ("交易編號", item.Code), ("相關交易", item.ReferenceCode), ("帳單編號", item.InvoiceNumber), ("傳票", stored.VoucherNumber?.ToString() ?? ""),
        ];
        return [.. fields.Where(field => field.Value.Length > 0).Select(field => new DetailField(field.Name, field.Value))];
    }

    /// <summary>檔案順序不一定照時間。同一時間有很多筆時，最後一筆的餘額不會是其他筆交易前的餘額。</summary>
    /// <returns>無法確定時為 null。</returns>
    private static decimal? LastBalance(List<PayPalTransaction> items)
    {
        var last = items.GroupBy(item => item.OccurredAt).MaxBy(group => group.Key)!.ToList();
        if (last.Any(item => item.Balance is null))
        {
            return null;
        }

        var before = last.Select(item => item.Balance - item.Net).ToList();
        var ends = last.Where(item => last.Count == 1 || !before.Contains(item.Balance)).Select(item => item.Balance).Distinct().ToList();
        return ends.Count == 1 ? ends[0] : null;
    }

    private static string AmountText(PayPalTransaction item) =>
        ExchangePosting.Text(item.Gross, item.Currency) + (item.Fee == 0 ? "" : $"，手續費 {ExchangePosting.Number(item.Fee, item.Currency)}");

    private static string Taiwan(DateTimeOffset time) => time.ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
}
