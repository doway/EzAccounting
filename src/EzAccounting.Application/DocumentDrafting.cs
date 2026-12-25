using System.Globalization;
using EzAccounting.Core;
using EzAccounting.Data;
using EzAccounting.Tax;

namespace EzAccounting.Application;

/// <summary>把憑證轉成傳票草稿，並依過去的分類帶入科目。一次操作讀取一次資料。</summary>
internal sealed class DocumentDrafting
{
    private readonly DateOnly _today;
    private readonly CompanyProfile _company;
    private readonly IReadOnlyList<PeriodStatus> _periods;
    private readonly Dictionary<Ulid, Account> _accounts;
    private readonly Ulid _inputVat;
    private readonly Ulid _outputVat;
    private readonly HashSet<AccountingMonth> _filedPeriods;

    public DocumentDrafting(Ledger ledger, TimeProvider timeProvider)
    {
        _today = TaiwanDate.Today(timeProvider);
        _company = ledger.Company.Find() ?? throw new UserErrorException("請先設定公司資料。");
        _periods = ledger.Periods.List();
        _accounts = ledger.Accounts.List().ToDictionary(usage => usage.Account.Id, usage => usage.Account);
        _inputVat = _accounts.Values.Single(account => account.Role == AccountRole.InputVat).Id;
        _outputVat = _accounts.Values.Single(account => account.Role == AccountRole.OutputVat).Id;
        Documents = ledger.Documents.List();
        _filedPeriods = [.. ledger.Returns.FiledPeriods()];
    }

    /// <summary>全部的憑證，由新到舊。</summary>
    public IReadOnlyList<StoredDocument> Documents { get; }

    public CompanyProfile Company => _company;

    public DateOnly Today => _today;

    public DocumentEntry Entry(TaxDocument document)
    {
        if (!document.NeedsVoucher || document.AccountId is null)
        {
            return new DocumentEntry(document, null);
        }

        var issued = document.IssuedOn ?? document.Month.LastDay;
        var date = OpenDate(issued > _today ? _today : issued);
        var parts = new[] { document.Type.Name, document.Number, document.CounterpartName, document.Description }.Where(part => part.Length > 0);
        var moved = AccountingMonth.Of(date) == document.Month ? "" : string.Create(CultureInfo.InvariantCulture, $"（憑證月份 {document.Month}）");
        return new DocumentEntry(document, new VoucherContent(
            VoucherKind.Document, date, string.Join(' ', parts) + moved, DocumentPosting.Lines(document, _inputVat, _outputVat)));
    }

    /// <summary>可以申報這張憑證、而且還沒申報的期別，由早到晚。漏報的銷項等只能在當期申報的憑證可能一個都沒有。</summary>
    public IReadOnlyList<AccountingMonth> OpenFilingPeriods(DocumentType type, AccountingMonth month) =>
        OpenFilingPeriods(type, month, _today, _filedPeriods);

    public static IReadOnlyList<AccountingMonth> OpenFilingPeriods(
        DocumentType type, AccountingMonth month, DateOnly today, IReadOnlyCollection<AccountingMonth> filedPeriods) =>
        [.. FilingPeriods.Choices(type, month, FilingPeriods.Of(AccountingMonth.Of(today))).Where(period => !filedPeriods.Contains(period))];

    /// <summary>早於帳務開始日或已關帳時，改用最早的開放日期。</summary>
    public DateOnly OpenDate(DateOnly date)
    {
        var earliest = date < _company.OpenedOn ? _company.OpenedOn : date;
        var firstOpen = _periods.First(period => !period.IsClosed).Month.FirstDay;
        return earliest < firstOpen ? firstOpen : earliest;
    }

    public bool AreAccountsActive(TaxDocument document) =>
        IsActive(document.AccountId) && IsActive(document.SettlementAccountId);

    /// <summary>
    /// 帶入同一對象最近一次的分類；找不到時原樣傳回。
    /// 過去標示為不可扣抵的，這次也視為不可扣抵；相反時不會自動改成可扣抵。
    /// </summary>
    public TaxDocument Suggest(TaxDocument document)
    {
        if (!document.NeedsVoucher || document.AccountId is not null)
        {
            return document;
        }

        var last = Documents.Where(stored => !stored.IsRemoved && stored.Document.AccountId is not null && IsSameCounterpart(stored.Document, document)
                && stored.Document.Type.IsPurchase == document.Type.IsPurchase && stored.Document.Type.IsAllowance == document.Type.IsAllowance
                && stored.Document.IsFixedAsset == document.IsFixedAsset && AreAccountsActive(stored.Document))
            .MaxBy(stored => stored.Id)?.Document;
        return last is null ? document : document with
        {
            AccountId = last.AccountId,
            SettlementAccountId = last.SettlementAccountId,
            CounterpartName = document.CounterpartName.Length > 0 ? document.CounterpartName : last.CounterpartName,
            NonDeductible = document.Type.IsInMediaFile && document.NonDeductible is null or NonDeductibleReason.Unspecified
                ? last.NonDeductible ?? document.NonDeductible
                : document.NonDeductible,
        };
    }

    private bool IsActive(Ulid? id) => id is { } value && _accounts[value].IsActive;

    /// <summary>有統一編號時比對編號，否則比對名稱。沒有名稱的個人客戶視為同一類；沒有名稱的進項無從判斷。</summary>
    private static bool IsSameCounterpart(TaxDocument left, TaxDocument right) =>
        left.CounterpartTaxId == right.CounterpartTaxId
        && (right.CounterpartTaxId is not null
            || ((right.CounterpartName.Length > 0 || !right.Type.IsPurchase)
                && string.Equals(left.CounterpartName, right.CounterpartName, StringComparison.OrdinalIgnoreCase)));
}
