namespace EzAccounting.Core;

public enum AccountType
{
    Asset,
    Liability,
    Equity,
    Revenue,
    Cost,
    Expense,
    NonOperatingIncome,
    NonOperatingExpense,
    IncomeTax,
}

/// <summary>程式需要辨識的科目。使用者可以改名稱，所以不能用名稱或編號尋找。</summary>
public static class AccountRole
{
    public const string Cash = "cash";
    public const string Bank = "bank";
    public const string AccountsReceivable = "accounts_receivable";
    public const string InputVat = "input_vat";
    public const string VatCarriedForward = "vat_carried_forward";
    public const string AccountsPayable = "accounts_payable";
    public const string VatPayable = "vat_payable";
    public const string OutputVat = "output_vat";
    public const string VatRefund = "vat_refund";
    public const string OwnerAccount = "owner_account";
    public const string Capital = "capital";
    public const string RetainedEarnings = "retained_earnings";
    public const string ServiceRevenue = "service_revenue";
    public const string SalesAllowance = "sales_allowance";
    public const string SoftwareExpense = "software_expense";
    public const string FeeExpense = "fee_expense";
    public const string ExchangeGain = "exchange_gain";
    public const string ExchangeLoss = "exchange_loss";
}

public sealed record Account(Ulid Id, string Code, string Name, AccountType Type, string? Role, bool IsActive);
