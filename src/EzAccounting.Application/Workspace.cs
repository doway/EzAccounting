using EzAccounting.Data;

namespace EzAccounting.Application;

/// <summary>資料庫就緒後，介面使用的所有服務。</summary>
public sealed class Workspace
{
    internal Workspace(string databasePath, TimeProvider timeProvider, HostSystem host = HostSystem.Mac)
    {
        Host = host;
        var ledger = new Ledger(databasePath, timeProvider);
        Company = new CompanyService(ledger, timeProvider, OnTasksChanged);
        Accounts = new AccountService(ledger);
        Vouchers = new VoucherService(ledger, timeProvider);
        Periods = new PeriodService(ledger, timeProvider);
        Documents = new DocumentService(ledger, timeProvider);
        VatReturns = new VatReturnService(ledger, timeProvider, OnTasksChanged);
        Tasks = new TaskService(ledger, timeProvider, VatReturns, host, OnTasksChanged);
        Reports = new ReportService(ledger, timeProvider, VatReturns);
        PayPal = new PayPalService(ledger, timeProvider);
        Revaluation = new RevaluationService(ledger, timeProvider);

        void OnTasksChanged() => TasksChanged?.Invoke();
    }

    public HostSystem Host { get; }

    /// <summary>工作完成、取消完成或期限改變，需要重新安排提醒。</summary>
    public event Action? TasksChanged;

    public CompanyService Company { get; }

    public AccountService Accounts { get; }

    public VoucherService Vouchers { get; }

    public PeriodService Periods { get; }

    public DocumentService Documents { get; }

    public VatReturnService VatReturns { get; }

    public TaskService Tasks { get; }

    public ReportService Reports { get; }

    public PayPalService PayPal { get; }

    public RevaluationService Revaluation { get; }
}
