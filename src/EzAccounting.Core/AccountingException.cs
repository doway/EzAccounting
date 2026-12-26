namespace EzAccounting.Core;

/// <summary>會計規則拒絕某個操作的原因。給使用者看的說明由應用服務提供。</summary>
public enum AccountingError
{
    CompanyExists,
    CompanyLocked,
    AccountExists,
    AccountInUse,
    AccountLocked,
    AccountMissing,
    AccountInactive,
    PeriodNotOpen,
    PeriodNotEnded,
    PeriodNotNext,
    PeriodEarlierOpen,
    PeriodHasDrafts,
    PeriodLocked,
    VoucherMissing,
    VoucherPosted,
    VoucherLocked,
    VoucherMustStartAsDraft,
    VoucherBeforeOpening,
    VoucherInFuture,
    VoucherTooFewLines,
    VoucherUnbalanced,
    VoucherNumberNotNext,
    VoucherAlreadyReversed,
    ReversalTargetInvalid,
    ReversalBeforeOriginal,
    ReversalMismatch,
    LineAmountInvalid,
    LineLocked,
    VoucherFromDocument,
    DocumentExists,
    DocumentLocked,
    DocumentMissing,
    DocumentPosted,
    AttachmentLocked,
    ReturnFiled,
    ReturnLocked,
    ReturnMissing,
    ReturnNotLatest,
    ReturnNotNext,
    ReturnOutdated,
    DocumentPaid,
    DocumentNotPosted,
    ExchangeInsufficient,
    PayPalTransactionExists,
    PayPalTransactionLocked,
    PayPalPosted,
    PayPalNotLatest,
    PayPalDateOrder,
    PayPalAccountLocked,
}

/// <param name="detail">補充資訊，例如借貸差額；沒有時為空字串。</param>
public sealed class AccountingException(AccountingError error, string detail = "", Exception? inner = null)
    : Exception($"{error} {detail}".TrimEnd(), inner)
{
    public AccountingError Error { get; } = error;

    public string Detail { get; } = detail;
}
