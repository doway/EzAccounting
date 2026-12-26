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

    /// <summary>年底評價的損益，報稅時不計入。</summary>
    public const string UnrealizedExchangeGain = "unrealized_exchange_gain";
    public const string UnrealizedExchangeLoss = "unrealized_exchange_loss";

    private const string PayPalPrefix = "paypal_";

    /// <summary>每個幣別一個 PayPal 科目，例如 paypal_usd。</summary>
    public static string PayPal(Currency currency) => PayPalPrefix + currency.Code.ToLowerInvariant();

    /// <summary>不可以用在一般傳票與憑證，否則原幣餘額會不正確。</summary>
    public static bool IsPayPal(string? role) => role?.StartsWith(PayPalPrefix, StringComparison.Ordinal) == true;
}

public sealed record Account(Ulid Id, string Code, string Name, AccountType Type, string? Role, bool IsActive);
