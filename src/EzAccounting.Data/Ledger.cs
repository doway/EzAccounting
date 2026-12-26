namespace EzAccounting.Data;

/// <summary>帳務資料的入口。資料庫必須已由 <see cref="DatabaseInitializer"/> 準備好。</summary>
public sealed class Ledger
{
    public Ledger(string databasePath, TimeProvider timeProvider)
    {
        var database = new LedgerDatabase(databasePath, timeProvider);
        Company = new CompanyStore(database);
        Accounts = new AccountStore(database);
        Periods = new PeriodStore(database);
        Vouchers = new VoucherStore(database);
        Documents = new DocumentStore(database);
        Attachments = new AttachmentStore(database);
        Returns = new VatReturnStore(database);
        TaskSteps = new TaskStepStore(database);
        Reports = new ReportStore(database);
        PayPal = new PayPalStore(database);
    }

    public CompanyStore Company { get; }

    public AccountStore Accounts { get; }

    public PeriodStore Periods { get; }

    public VoucherStore Vouchers { get; }

    public DocumentStore Documents { get; }

    public AttachmentStore Attachments { get; }

    public VatReturnStore Returns { get; }

    public TaskStepStore TaskSteps { get; }

    public ReportStore Reports { get; }

    public PayPalStore PayPal { get; }
}
