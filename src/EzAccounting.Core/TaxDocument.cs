using System.Text.RegularExpressions;

namespace EzAccounting.Core;

public enum DocumentNumberRule
{
    /// <summary>必須是發票字軌號碼：兩碼英文加八碼數字。</summary>
    Invoice,

    /// <summary>發票字軌號碼，或最多十碼的其他憑證號碼。</summary>
    InvoiceOrOther,

    /// <summary>最多十碼數字。</summary>
    Digits,

    /// <summary>不列入進銷項檔，號碼可以不填。</summary>
    Optional,
}

/// <summary>憑證種類。兩碼數字的是營業稅進銷項檔的格式代號。</summary>
public sealed partial record DocumentType
{
    public static readonly DocumentType PurchaseTriplicate = new("21", "三聯式發票", true, false, DocumentNumberRule.Invoice);
    public static readonly DocumentType PurchaseOther = new("22", "二聯式收銀機發票或其他載有稅額的憑證", true, false, DocumentNumberRule.InvoiceOrOther);
    public static readonly DocumentType PurchaseAllowance = new("23", "三聯式或電子發票的進貨折讓單", true, true, DocumentNumberRule.Invoice);
    public static readonly DocumentType PurchaseOtherAllowance = new("24", "二聯式或其他憑證的進貨折讓單", true, true, DocumentNumberRule.InvoiceOrOther);
    public static readonly DocumentType PurchaseElectronic = new("25", "電子發票或三聯式收銀機發票", true, false, DocumentNumberRule.Invoice);
    public static readonly DocumentType SalesTriplicate = new("31", "三聯式發票", false, false, DocumentNumberRule.Invoice);
    public static readonly DocumentType SalesDuplicate = new("32", "二聯式發票", false, false, DocumentNumberRule.Invoice);
    public static readonly DocumentType SalesAllowance = new("33", "三聯式或電子發票的銷貨折讓單", false, true, DocumentNumberRule.Invoice);
    public static readonly DocumentType SalesOtherAllowance = new("34", "二聯式發票或免用發票的銷貨折讓單", false, true, DocumentNumberRule.InvoiceOrOther);
    public static readonly DocumentType SalesElectronic = new("35", "電子發票或三聯式收銀機發票", false, false, DocumentNumberRule.Invoice);
    public static readonly DocumentType SalesWithoutInvoice = new("36", "免用統一發票的銷售", false, false, DocumentNumberRule.Digits);
    public static readonly DocumentType ForeignService = new("foreign_service", "國外軟體或勞務", true, false, DocumentNumberRule.Optional);
    public static readonly DocumentType Receipt = new("receipt", "沒有營業稅的收據", true, false, DocumentNumberRule.Optional);

    private DocumentType(string code, string name, bool isPurchase, bool isAllowance, DocumentNumberRule numberRule) =>
        (Code, Name, IsPurchase, IsAllowance, NumberRule) = (code, name, isPurchase, isAllowance, numberRule);

    public static IReadOnlyList<DocumentType> All { get; } =
    [
        PurchaseElectronic, PurchaseTriplicate, PurchaseOther, Receipt, ForeignService, PurchaseAllowance, PurchaseOtherAllowance,
        SalesElectronic, SalesTriplicate, SalesDuplicate, SalesWithoutInvoice, SalesAllowance, SalesOtherAllowance,
    ];

    public string Code { get; }

    public string Name { get; }

    /// <summary>進項為 true，銷項為 false。</summary>
    public bool IsPurchase { get; }

    /// <summary>退回或折讓，金額是減項。</summary>
    public bool IsAllowance { get; }

    public DocumentNumberRule NumberRule { get; }

    /// <summary>會寫入營業稅進銷項檔。</summary>
    public bool IsInMediaFile => Code.Length == 2;

    /// <summary>銷項發票才能作廢、標示空白未使用，或以起訖號碼合併登錄。</summary>
    public bool IsSalesInvoice => this == SalesTriplicate || this == SalesDuplicate || this == SalesElectronic;

    public static DocumentType? Find(string code) => All.FirstOrDefault(type => type.Code == code);

    public static DocumentType FromCode(string code) => Find(code) ?? throw new ArgumentException($"不認得的憑證種類「{code}」。", nameof(code));

    public static bool IsInvoiceNumber(string number) => InvoiceNumber().IsMatch(number);

    [GeneratedRegex("^[A-Z]{2}[0-9]{8}$")]
    private static partial Regex InvoiceNumber();
}

public enum TaxTreatment
{
    Taxable,
    ZeroRated,
    Exempt,
    Void,
    Unused,
}

/// <summary>進項稅額不可扣抵的原因。前五項依序是營業稅法第 19 條第 1 項各款。</summary>
public enum NonDeductibleReason
{
    MissingDocument,
    NotBusiness,
    Entertainment,
    Employee,
    PassengerCar,
    NoInputTax,
    Other,

    /// <summary>匯入檔只標示不可扣抵，沒有原因。</summary>
    Unspecified,
}

/// <summary>
/// 進項或銷項憑證。金額是新臺幣整數元，意義和官方進銷項檔相同：
/// 開給個人的發票與二聯式收銀機發票，<see cref="Amount"/> 含稅而 <see cref="Tax"/> 為 0。
/// </summary>
public sealed record TaxDocument
{
    public required DocumentType Type { get; init; }

    /// <summary>折讓單填原發票的號碼。</summary>
    public string Number { get; init; } = "";

    /// <summary>連續發票的訖號，只有八碼數字。</summary>
    public string? NumberEnd { get; init; }

    public required AccountingMonth Month { get; init; }

    /// <summary>匯入檔只有月份，所以可能沒有日期。</summary>
    public DateOnly? IssuedOn { get; init; }

    /// <summary>申報期別的最後一個月。</summary>
    public required AccountingMonth FilingPeriod { get; init; }

    /// <summary>進項是賣方，銷項是買方；沒有時為 null。</summary>
    public string? CounterpartTaxId { get; init; }

    public string CounterpartName { get; init; } = "";

    public decimal Amount { get; init; }

    public decimal Tax { get; init; }

    public TaxTreatment Treatment { get; init; }

    /// <summary>零稅率銷項的通關方式：1 非經海關、2 經海關。</summary>
    public string? Customs { get; init; }

    public bool IsFixedAsset { get; init; }

    /// <summary>null 代表進項稅額可以扣抵。</summary>
    public NonDeductibleReason? NonDeductible { get; init; }

    public string Description { get; init; } = "";

    /// <summary>用途科目：費用、資產或收入。待分類時為 null。</summary>
    public Ulid? AccountId { get; init; }

    /// <summary>收付方式的科目。待分類時為 null。</summary>
    public Ulid? SettlementAccountId { get; init; }

    /// <summary>以 PayPal 收款的外幣銷售才有值，是含稅的原幣總額。</summary>
    public ForeignAmount? Foreign { get; init; }

    /// <summary>匯率來源；沒有外幣時為空字串。</summary>
    public string RateSource { get; init; } = "";

    public decimal Total => Amount + Tax;

    /// <summary>發票張數；連續發票是起訖號之間的張數。</summary>
    public int Count => NumberEnd is null ? 1 : int.Parse(NumberEnd, System.Globalization.CultureInfo.InvariantCulture)
        - int.Parse(Number[2..], System.Globalization.CultureInfo.InvariantCulture) + 1;

    /// <summary>作廢與空白未使用的發票沒有金額，不需要傳票。</summary>
    public bool NeedsVoucher => Treatment is not (TaxTreatment.Void or TaxTreatment.Unused);
}
