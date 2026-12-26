using System.Globalization;
using EzAccounting.Core;
using EzAccounting.Data;
using EzAccounting.Tax;

namespace EzAccounting.Application;

/// <summary>下拉選單的一個選項。</summary>
public sealed record Choice(string Code, string Name);

/// <param name="HasTax">會列入進銷項檔，需要填稅額與申報期別。</param>
/// <param name="CanBeVoid">可以標示作廢、空白未使用，或填起訖號碼。</param>
public sealed record DocumentTypeItem(string Code, string Name, bool IsPurchase, bool IsAllowance, bool HasTax, bool CanBeVoid)
{
    public bool CanUseForeign => !IsPurchase && !IsAllowance;

    public string Display => $"{(IsPurchase ? "進項" : "銷項")}：{Name}";
}

/// <summary>憑證的輸入內容。沒有值的文字一律是空字串，代碼來自 <see cref="DocumentService"/> 的選項。</summary>
public sealed record DocumentInput
{
    public required string Type { get; init; }

    public string Number { get; init; } = "";

    /// <summary>連續發票的訖號，8 位數字。</summary>
    public string NumberEnd { get; init; } = "";

    /// <summary>匯入的憑證可能只有月份，這時日期為 null。</summary>
    public DateOnly? IssuedOn { get; init; }

    /// <summary>例如 2026-09。有日期時以日期為準。</summary>
    public string Month { get; init; } = "";

    /// <summary>申報期別的最後一個月，例如 2026-10；空字串代表憑證自己的期別。</summary>
    /// <remarks>儲存時，已經申報的期別會自動改成下一個可以申報的期別。</remarks>
    public string FilingPeriod { get; init; } = "";

    public string CounterpartTaxId { get; init; } = "";

    public string CounterpartName { get; init; } = "";

    public decimal Amount { get; init; }

    public decimal Tax { get; init; }

    public string Treatment { get; init; } = nameof(TaxTreatment.Taxable);

    public string Customs { get; init; } = "";

    public bool IsFixedAsset { get; init; }

    /// <summary>空字串代表可以扣抵。</summary>
    public string NonDeductible { get; init; } = "";

    public string Description { get; init; } = "";

    public string AccountId { get; init; } = "";

    public string SettlementAccountId { get; init; } = "";

    /// <summary>空字串代表新臺幣。有外幣時，銷售額與稅額由外幣金額與匯率計算，不使用輸入的金額。</summary>
    public string Currency { get; init; } = "";

    /// <summary>含稅的外幣總額。</summary>
    public decimal ForeignAmount { get; init; }

    public decimal ExchangeRate { get; init; }

    public string RateSource { get; init; } = "";
}

/// <param name="Tax">可以入帳的進項或銷項稅額；不可扣抵或沒有營業稅時為 0。</param>
/// <param name="Note">不可扣抵的原因等需要注意的事。</param>
public sealed record DocumentListItem(
    string Id, string DateText, string DirectionName, string TypeName, string Number, string Counterpart,
    decimal Total, decimal Tax, string StatusName, string Note, int AttachmentCount, bool IsRemoved);

/// <summary>內容頁的一個欄位。</summary>
public sealed record DetailField(string Name, string Value);

public sealed record AttachmentItem(string Id, string FileName, string SizeText);

/// <param name="VoucherNumber">傳票還是草稿或沒有傳票時為空字串。</param>
/// <param name="IsPosted">傳票已過帳：只能改申報期別、名稱與說明，其他內容要先沖銷才能更正。</param>
/// <param name="IsFiled">所屬期別已申報：只能改名稱與說明，也不能沖銷或移除。</param>
/// <param name="IsPaid">已對應 PayPal 收款：要先取消收款才能更正。</param>
public sealed record DocumentDetail(
    string Id, DocumentInput Input, string StatusName, string VoucherNumber, bool IsPosted, bool IsFiled, bool IsRemoved, bool IsPaid,
    IReadOnlyList<DetailField> Fields, IReadOnlyList<string> Warnings, IReadOnlyList<AttachmentItem> Attachments);

/// <summary>分類可以選的科目。</summary>
public sealed record DocumentAccounts(IReadOnlyList<AccountItem> Purposes, IReadOnlyList<AccountItem> Settlements);

/// <summary>進銷項憑證：輸入、匯入、分類、附件，以及產生傳票。</summary>
public sealed class DocumentService
{
    /// <summary>輸入外幣時顯示。收外幣不代表適用零稅率，由使用者判斷。</summary>
    public const string ForeignNotice =
        "收外幣不代表適用零稅率。外銷勞務，或在國內提供而在國外使用的勞務，並且有外匯證明文件，才適用（營業稅法第 7 條）。不確定時請先詢問國稅局。EzAccounting 還不能申報零稅率銷售。";

    private static readonly IReadOnlyDictionary<string, string> CurrencyNames = new Dictionary<string, string>
    {
        ["TWD"] = "新臺幣", ["USD"] = "美元", ["EUR"] = "歐元", ["JPY"] = "日圓", ["AUD"] = "澳幣", ["BRL"] = "巴西里拉", ["CAD"] = "加幣", ["CHF"] = "瑞士法郎",
        ["CNY"] = "人民幣", ["CZK"] = "捷克克朗", ["DKK"] = "丹麥克朗", ["GBP"] = "英鎊", ["HKD"] = "港幣", ["HUF"] = "匈牙利福林", ["ILS"] = "以色列謝克爾",
        ["MXN"] = "墨西哥披索", ["MYR"] = "馬來西亞令吉", ["NOK"] = "挪威克朗", ["NZD"] = "紐西蘭幣", ["PHP"] = "菲律賓披索", ["PLN"] = "波蘭茲羅提",
        ["SEK"] = "瑞典克朗", ["SGD"] = "新加坡幣", ["THB"] = "泰銖",
    };

    private const decimal MaxForeignAmount = 1_000_000_000_000m;

    private static readonly IReadOnlyDictionary<NonDeductibleReason, string> ReasonNames = new Dictionary<NonDeductibleReason, string>
    {
        [NonDeductibleReason.Entertainment] = "交際應酬",
        [NonDeductibleReason.Employee] = "酬勞員工個人",
        [NonDeductibleReason.PassengerCar] = "自用乘人小汽車",
        [NonDeductibleReason.NotBusiness] = "不是供本業使用",
        [NonDeductibleReason.MissingDocument] = "沒有合法的憑證",
        [NonDeductibleReason.NoInputTax] = "免稅或零稅率，沒有稅額",
        [NonDeductibleReason.Other] = "其他",
        [NonDeductibleReason.Unspecified] = "還沒填原因",
    };

    private readonly Ledger _ledger;
    private readonly TimeProvider _timeProvider;

    internal DocumentService(Ledger ledger, TimeProvider timeProvider)
    {
        _ledger = ledger;
        _timeProvider = timeProvider;
    }

    public static IReadOnlyList<DocumentTypeItem> Types { get; } =
    [
        .. DocumentType.All.Select(type => new DocumentTypeItem(
            type.Code, type.Name, type.IsPurchase, type.IsAllowance, type.IsInMediaFile, type.IsSalesInvoice)),
    ];

    public static IReadOnlyList<Choice> NonDeductibleReasons { get; } =
        [new Choice("", "可以扣抵"), .. ReasonNames.Select(pair => new Choice(pair.Key.ToString(), $"不可扣抵：{pair.Value}"))];

    public static IReadOnlyList<Choice> CustomsChoices { get; } = [new("1", "非經海關出口（例如勞務）"), new("2", "經海關出口")];

    /// <summary>新臺幣的代碼是空字串。</summary>
    public static IReadOnlyList<Choice> Currencies { get; } =
        [.. Currency.All.Select(currency => new Choice(currency == Currency.Twd ? "" : currency.Code, $"{currency.Code} {CurrencyNames[currency.Code]}"))];

    /// <summary>可以附加的副檔名，不含點。</summary>
    public static IReadOnlyList<string> AttachmentExtensions => AttachmentStore.Extensions;

    public DateOnly Today => TaiwanDate.Today(_timeProvider);

    public static IReadOnlyList<Choice> Treatments(string type) =>
    [
        new(nameof(TaxTreatment.Taxable), "應稅"), new(nameof(TaxTreatment.ZeroRated), "零稅率"), new(nameof(TaxTreatment.Exempt), "免稅"),
        .. DocumentType.FromCode(type).IsSalesInvoice
            ? new Choice[] { new(nameof(TaxTreatment.Void), "作廢"), new(nameof(TaxTreatment.Unused), "空白未使用") } : [],
    ];

    /// <summary>某個月份的憑證可以申報的期別，不包含已經申報的；都已申報時只列出憑證自己的期別，儲存時會說明原因。</summary>
    public IReadOnlyList<Choice> FilingPeriodChoices(string type, string month) => UserErrorException.Translate(() =>
        OpenPeriods(DocumentType.FromCode(type), AccountingMonth.Parse(month)).Select(ToChoice).ToList());

    /// <summary>清單可以篩選的期別，由新到舊。</summary>
    public IReadOnlyList<Choice> ListPeriods() => UserErrorException.Translate(() =>
        _ledger.Documents.List().Select(stored => stored.Document.FilingPeriod)
            .Append(FilingPeriods.Of(AccountingMonth.Of(Today))).Distinct().OrderDescending().Select(ToChoice).ToList());

    /// <param name="accountId">已經選取的用途。科目停用後仍會列出，避免修改其他欄位時遺失原本的分類。</param>
    /// <param name="settlementAccountId">已經選取的收付方式，規則相同。</param>
    public DocumentAccounts Accounts(string type, string accountId = "", string settlementAccountId = "") => UserErrorException.Translate(() =>
    {
        var found = DocumentType.FromCode(type);
        var choices = new VoucherService(_ledger, _timeProvider).Choices(found.IsPurchase ? EntryMode.Expense : EntryMode.Income);
        if (found.IsPurchase)
        {
            return new DocumentAccounts(Keep(choices.To, accountId), Keep(choices.From, settlementAccountId));
        }

        // 折讓單把「銷貨折讓」排在最前面，發票則排在最後面
        var allowance = _ledger.Accounts.ByRole(AccountRole.SalesAllowance).Id.ToString();
        return new DocumentAccounts(
            Keep([.. choices.From.OrderBy(item => (item.Id == allowance) != found.IsAllowance)], accountId), Keep(choices.To, settlementAccountId));

        IReadOnlyList<AccountItem> Keep(IReadOnlyList<AccountItem> active, string id) =>
            id.Length == 0 || active.Any(item => item.Id == id)
                || _ledger.Accounts.List().FirstOrDefault(usage => usage.Account.Id.ToString() == id && !usage.Account.IsActive) is not { } usage
                ? active
                : [.. active, AccountService.ToItem(usage) with { Name = $"{usage.Account.Name}（已停用）" }];
    });

    /// <param name="filingPeriod">例如 2026-10；空字串代表全部。</param>
    public IReadOnlyList<DocumentListItem> List(string filingPeriod = "") => UserErrorException.Translate(() =>
        _ledger.Documents.List(filingPeriod.Length == 0 ? null : AccountingMonth.Parse(filingPeriod)).Select(stored =>
        {
            var document = stored.Document;
            return new DocumentListItem(
                stored.Id.ToString(), document.IssuedOn?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? document.Month.ToString(),
                DirectionName(document.Type), document.Type.Name, NumberText(document),
                document.CounterpartName.Length > 0 ? document.CounterpartName : document.CounterpartTaxId ?? "",
                document.Total, DocumentPosting.Split(document).Tax, StatusName(stored),
                document.NonDeductible is { } reason ? $"不可扣抵：{ReasonNames[reason]}" : "", stored.AttachmentCount, stored.IsRemoved);
        }).ToList());

    public DocumentDetail Get(string id) => UserErrorException.Translate(() =>
    {
        var stored = _ledger.Documents.Get(Ulid.Parse(id));
        return new DocumentDetail(
            id, ToInput(stored.Document), StatusName(stored), stored.VoucherNumber?.ToString() ?? "",
            stored.IsPosted, stored.IsFiled, stored.IsRemoved, stored.IsPaid, Fields(stored),
            [.. DocumentRules.Check(stored.Document, _ledger.Company.Find()?.BusinessTaxId, Today).Select(problem => problem.Message)],
            [.. _ledger.Attachments.ListForDocument(stored.Id).Select(ToItem)]);
    });

    /// <summary>依規則應有的稅額，供輸入時自動帶入。</summary>
    public decimal SuggestTax(DocumentInput input) => DocumentRules.ExpectedTax(ToDocument(input));

    /// <summary>由外幣金額與匯率算出銷售額與稅額；沒有外幣時原樣傳回。</summary>
    public DocumentInput ConvertForeign(DocumentInput input) =>
        ToDocument(input) is { Foreign: not null } document ? input with { Amount = document.Amount, Tax = document.Tax } : input;

    /// <summary>這種憑證的銷售額是否要填含稅總額。</summary>
    public bool IsTaxInclusive(DocumentInput input) => ToDocument(input) is var document
        && DocumentRules.IsTaxInclusive(document.Type, document.Number, document.CounterpartTaxId);

    /// <summary>這張憑證會產生的分錄；資料還沒填完時為空。</summary>
    public IReadOnlyList<VoucherLineView> PreviewLines(DocumentInput input) => UserErrorException.Translate(() =>
    {
        var document = ToDocument(input);
        if (!document.NeedsVoucher || document.Amount <= 0 || document.AccountId is null || document.SettlementAccountId is null)
        {
            return [];
        }

        var accounts = _ledger.Accounts.List().Select(usage => usage.Account).ToList();
        var names = accounts.ToDictionary(account => account.Id, account => $"{account.Code} {account.Name}");
        return DocumentPosting.Lines(document, IdOf(AccountRole.InputVat), IdOf(AccountRole.OutputVat))
            .Select(line => new VoucherLineView(line.AccountId.ToString(), names[line.AccountId], line.Debit, line.Credit, line.Memo)).ToList();

        Ulid IdOf(string role) => accounts.Single(account => account.Role == role).Id;
    });

    /// <summary>同一對象最近一次的分類；沒有時原樣傳回。</summary>
    public DocumentInput SuggestClassification(DocumentInput input) =>
        UserErrorException.Translate(() => ToInput(new DocumentDrafting(_ledger, _timeProvider).Suggest(ToDocument(input))));

    /// <param name="id">要修改的憑證；null 代表新增。</param>
    /// <returns>憑證的識別碼，以及不影響儲存的提醒。</returns>
    /// <exception cref="UserErrorException">內容不正確，訊息列出所有要修正的地方。</exception>
    public (string Id, IReadOnlyList<string> Warnings) Save(string? id, DocumentInput input) => UserErrorException.Translate(() =>
    {
        if (input.IssuedOn is null && input.Month.Length == 0)
        {
            throw new UserErrorException("請填寫憑證日期。");
        }

        if (input.AccountId.Length == 0 != (input.SettlementAccountId.Length == 0))
        {
            throw new UserErrorException("科目與收付方式要一起選，或都先不選。");
        }

        var document = ToDocument(input);
        if (input.FilingPeriod.Length == 0)
        {
            document = document with { FilingPeriod = OpenPeriods(document.Type, document.Month)[0] };
        }

        var problems = DocumentRules.Check(document, _ledger.Company.Find()?.BusinessTaxId, Today);
        if (problems.Any(problem => problem.IsBlocking))
        {
            throw new UserErrorException(string.Join('\n', problems.Where(problem => problem.IsBlocking).Select(problem => problem.Message)));
        }

        var entry = new DocumentDrafting(_ledger, _timeProvider).Entry(document);
        if (id is null)
        {
            id = _ledger.Documents.Add(entry).ToString();
        }
        else
        {
            _ledger.Documents.Update(Ulid.Parse(id), entry);
        }

        return (id, (IReadOnlyList<string>)[.. problems.Select(problem => problem.Message)]);
    });

    /// <summary>移除登錄。資料與附件仍保留，但不列入申報，也不能再修改。</summary>
    public void Remove(string id) => UserErrorException.Translate(() => _ledger.Documents.Remove(Ulid.Parse(id)));

    /// <summary>沖銷已過帳的傳票，讓憑證可以更正。</summary>
    public void Reopen(string id) => UserErrorException.Translate(() =>
    {
        var stored = _ledger.Documents.Get(Ulid.Parse(id));
        if (stored is not { IsPosted: true, VoucherId: { } voucherId })
        {
            throw new AccountingException(AccountingError.ReversalTargetInvalid);
        }

        var drafting = new DocumentDrafting(_ledger, _timeProvider);
        var original = _ledger.Vouchers.Get(voucherId);

        // 原月份還沒關帳就用原日期，兩張傳票會在同一個月互相抵銷
        _ledger.Documents.Reopen(
            stored.Id, drafting.OpenDate(original.Content.Date), $"沖銷 {original.Number}：{original.Content.Description}",
            drafting.AreAccountsActive(stored.Document) ? drafting.Entry(stored.Document).Voucher : null);
    });

    /// <summary>為待分類的憑證帶入同一對象過去的分類，並產生傳票草稿。</summary>
    /// <returns>完成分類的張數。</returns>
    public int ClassifyAll() => UserErrorException.Translate(() =>
    {
        var drafting = new DocumentDrafting(_ledger, _timeProvider);
        var changes = drafting.Documents
            .Where(stored => !stored.IsRemoved && stored.Document is { NeedsVoucher: true, AccountId: null })
            .Select(stored => (stored.Id, Document: drafting.Suggest(stored.Document)))
            .Where(change => change.Document.AccountId is not null)
            .Select(change => (change.Id, drafting.Entry(change.Document))).ToList();
        _ledger.Documents.UpdateAll(changes);
        return changes.Count;
    });

    /// <summary>將這些憑證的草稿一次過帳，任何一張失敗時全部不過帳。</summary>
    /// <returns>過帳的張數。</returns>
    public int PostDrafts(IEnumerable<string> ids) =>
        UserErrorException.Translate(() => _ledger.Documents.PostDrafts([.. ids.Select(Ulid.Parse)]));

    /// <summary>讀取媒體申報檔並比對現有的憑證，不寫入任何資料。</summary>
    public ImportPreview PreviewImport(string path) => UserErrorException.Translate(() =>
    {
        var rows = MediaFile.Parse(InputFile.Read(path, "媒體申報檔"));
        if (rows.All(row => row.Document is null) && rows.Count > 0)
        {
            throw new UserErrorException($"這不是媒體申報檔（.TXT，每列 81 個字元），或沒有任何可以匯入的資料。第 {rows[0].LineNumber} 列：{rows[0].Problem}");
        }

        return rows.Count > 0
            ? DocumentImport.Preview(Path.GetFileName(path), rows, new DocumentDrafting(_ledger, _timeProvider))
            : throw new UserErrorException("檔案裡沒有任何資料。");
    });

    /// <summary>寫入預覽中標示為新增的憑證，全部成功或全部不生效。</summary>
    public void Import(ImportPreview preview) => UserErrorException.Translate(() => _ledger.Documents.Import(preview.Entries));

    public void AddAttachment(string id, string path) =>
        UserErrorException.Translate(() => _ledger.Attachments.AddToDocument(Ulid.Parse(id), path));

    /// <summary>移除附件。檔案仍保留在資料資料夾。</summary>
    public void RemoveAttachment(string attachmentId) => UserErrorException.Translate(() => _ledger.Attachments.Remove(Ulid.Parse(attachmentId)));

    /// <summary>附件檔案的路徑，已確認內容和登錄時相同。</summary>
    public string GetAttachmentPath(string attachmentId) =>
        UserErrorException.Translate(() => _ledger.Attachments.GetVerifiedPath(Ulid.Parse(attachmentId)));

    internal static string NumberText(TaxDocument document) =>
        document.NumberEnd is { } end ? $"{document.Number}～{end}（{document.Count} 張）" : document.Number;

    private static string StatusName(StoredDocument stored) => stored switch
    {
        { IsRemoved: true } => "已移除",
        { Document.Treatment: TaxTreatment.Void } => "作廢",
        { Document.Treatment: TaxTreatment.Unused } => "空白未使用",
        { Document.AccountId: null } => "待分類",
        { IsFiled: true } => "已申報",
        { IsPosted: true } => "已過帳",
        { VoucherId: not null } => "草稿",

        // 從傳票頁沖銷後還沒更正，或更正時科目已停用
        _ => "尚未入帳",
    };

    internal static string DirectionName(DocumentType type) => DirectionName(type.IsPurchase, type.IsAllowance);

    /// <summary>折讓會減少銷項或進項，要和一般憑證分得出來。</summary>
    internal static string DirectionName(bool isPurchase, bool isAllowance) => (isPurchase ? "進項" : "銷項") + (isAllowance ? "折讓" : "");

    /// <summary>有內容的欄位，依閱讀順序排列。</summary>
    private List<DetailField> Fields(StoredDocument stored)
    {
        var document = stored.Document;
        var names = _ledger.Accounts.List().ToDictionary(usage => usage.Account.Id, usage => $"{usage.Account.Code} {usage.Account.Name}");
        var counterpart = document.Type.IsPurchase ? "賣方" : "買方";
        var hasTax = document.Type.IsInMediaFile;
        var (net, tax) = DocumentPosting.Split(document);
        (string Name, string? Value)[] fields =
        [
            ("種類", $"{(document.Type.IsPurchase ? "進項" : "銷項")}：{document.Type.Name}"),
            ("日期", document.IssuedOn?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? $"{document.Month}（檔案沒有日期）"),
            (counterpart, document.CounterpartName),
            ($"{counterpart}統一編號", document.CounterpartTaxId ?? (document.Type.IsPurchase || !document.NeedsVoucher ? null : "沒有（個人）")),
            ("外幣", document.Foreign is { } foreign ? ExchangePosting.Memo(foreign, document.RateSource) : null),
            ("總額", Money(document.Total)),
            (document.Type.IsPurchase ? "可扣抵稅額" : "銷項稅額", hasTax && document.NeedsVoucher ? Money(tax) : null),
            ("不含稅金額", tax > 0 ? Money(net) : null),
            ("課稅別", hasTax ? Treatments(document.Type.Code).Single(choice => choice.Code == document.Treatment.ToString()).Name : null),
            ("通關方式", CustomsChoices.FirstOrDefault(choice => choice.Code == document.Customs)?.Name),
            ("可否扣抵", document.Type.IsPurchase && hasTax ? NonDeductibleReasons.Single(choice => choice.Code == (document.NonDeductible?.ToString() ?? "")).Name : null),
            ("固定資產", document.IsFixedAsset ? "是" : null),
            ("申報期別", hasTax || document.Type == DocumentType.ForeignService ? FilingPeriods.Name(document.FilingPeriod) : null),
            ("用途", document.AccountId is { } account ? names[account] : null),
            (document.Type.IsPurchase != document.Type.IsAllowance ? "付款方式" : "收款方式", document.SettlementAccountId is { } settlement ? names[settlement] : null),
            ("PayPal 收款", stored.IsPaid ? "已收款" : null),
            ("說明", document.Description),
        ];
        return [.. fields.Where(field => field.Value is { Length: > 0 }).Select(field => new DetailField(field.Name, field.Value!))];

        static string Money(decimal amount) => amount.ToString("#,0", CultureInfo.InvariantCulture) + " 元";
    }

    /// <returns>由早到晚，至少一個。</returns>
    private IReadOnlyList<AccountingMonth> OpenPeriods(DocumentType type, AccountingMonth month) =>
        DocumentDrafting.OpenFilingPeriods(type, month, Today, _ledger.Returns.FiledPeriods()) is { Count: > 0 } periods ? periods : [FilingPeriods.Of(month)];

    private static Choice ToChoice(AccountingMonth period) => new(period.ToString(), FilingPeriods.Name(period));

    internal static AttachmentItem ToItem(StoredAttachment file) => new(file.Id.ToString(), file.FileName, SizeText(file.Size));

    private static string SizeText(long bytes) => bytes < 1024 * 1024
        ? string.Create(CultureInfo.InvariantCulture, $"{Math.Max(1, bytes / 1024)} KB")
        : string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024 / 1024m:0.0} MB");

    private static DocumentInput ToInput(TaxDocument document) => new()
    {
        Type = document.Type.Code,
        Number = document.Number,
        NumberEnd = document.NumberEnd ?? "",
        IssuedOn = document.IssuedOn,
        Month = document.Month.ToString(),
        FilingPeriod = document.FilingPeriod.ToString(),
        CounterpartTaxId = document.CounterpartTaxId ?? "",
        CounterpartName = document.CounterpartName,
        Amount = document.Amount,
        Tax = document.Tax,
        Treatment = document.Treatment.ToString(),
        Customs = document.Customs ?? "",
        IsFixedAsset = document.IsFixedAsset,
        NonDeductible = document.NonDeductible?.ToString() ?? "",
        Description = document.Description,
        AccountId = document.AccountId?.ToString() ?? "",
        SettlementAccountId = document.SettlementAccountId?.ToString() ?? "",
        Currency = document.Foreign?.Currency.Code ?? "",
        ForeignAmount = document.Foreign?.Amount ?? 0,
        ExchangeRate = document.Foreign?.Rate ?? 0,
        RateSource = document.RateSource,
    };

    /// <summary>轉成憑證，並清除這種憑證用不到的欄位，避免切換種類後留下看不見的內容。</summary>
    private TaxDocument ToDocument(DocumentInput input)
    {
        var type = DocumentType.FromCode(input.Type);
        var month = input.IssuedOn is { } issued ? AccountingMonth.Of(issued)
            : input.Month.Length > 0 ? AccountingMonth.Parse(input.Month) : AccountingMonth.Of(Today);
        var treatment = Enum.Parse<TaxTreatment>(input.Treatment);
        if (!type.IsInMediaFile || (!type.IsSalesInvoice && treatment is TaxTreatment.Void or TaxTreatment.Unused))
        {
            treatment = TaxTreatment.Taxable;
        }

        var hasAmount = treatment is not (TaxTreatment.Void or TaxTreatment.Unused);
        var document = new TaxDocument
        {
            Type = type,
            Number = type.IsInMediaFile ? input.Number.Trim().ToUpperInvariant() : input.Number.Trim(),
            NumberEnd = type.IsSalesInvoice ? NullIfEmpty(input.NumberEnd) : null,
            Month = month,
            IssuedOn = input.IssuedOn,
            FilingPeriod = input.FilingPeriod.Length > 0 ? AccountingMonth.Parse(input.FilingPeriod) : FilingPeriods.Of(month),
            CounterpartTaxId = hasAmount && type != DocumentType.SalesDuplicate ? NullIfEmpty(input.CounterpartTaxId) : null,
            CounterpartName = input.CounterpartName.Trim(),
            Amount = hasAmount ? input.Amount : 0,
            Tax = hasAmount && type.IsInMediaFile ? input.Tax : 0,
            Treatment = treatment,
            Customs = !type.IsPurchase && !type.IsAllowance && treatment == TaxTreatment.ZeroRated ? NullIfEmpty(input.Customs) : null,
            IsFixedAsset = type.IsPurchase && type.IsInMediaFile && input.IsFixedAsset,
            NonDeductible = !type.IsPurchase || !type.IsInMediaFile ? null
                : input.NonDeductible.Length > 0 ? Enum.Parse<NonDeductibleReason>(input.NonDeductible)
                : treatment == TaxTreatment.Taxable ? null : NonDeductibleReason.NoInputTax,
            Description = input.Description.Trim(),
            AccountId = hasAmount && input.AccountId.Length > 0 ? Ulid.Parse(input.AccountId) : null,
            SettlementAccountId = hasAmount && input.SettlementAccountId.Length > 0 ? Ulid.Parse(input.SettlementAccountId) : null,
        };
        if (input.Currency.Length == 0 || !hasAmount || type.IsPurchase || type.IsAllowance)
        {
            return document;
        }

        // 還沒填完時金額是 0，由 DocumentRules 說明要修正的地方
        var foreign = new ForeignAmount(Currency.FromCode(input.Currency), input.ForeignAmount, input.ExchangeRate);
        var total = ExchangeRate.IsValid(foreign.Rate) && foreign.Amount is > 0 and < MaxForeignAmount ? ExchangePosting.ToWholeTwd(foreign.Amount, foreign.Rate) : 0;
        var isNet = document.Treatment == TaxTreatment.Taxable && !DocumentRules.IsAmountInclusive(document) && !DocumentRules.HasNoTax(type);
        var (amount, tax) = isNet ? VatRules.For(month).SplitInclusive(total) : (total, 0);
        return document with { Foreign = foreign, RateSource = input.RateSource.Trim(), Amount = amount, Tax = tax };

        static string? NullIfEmpty(string text) => text.Trim() is { Length: > 0 } trimmed ? trimmed : null;
    }
}
