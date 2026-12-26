using EzAccounting.Core;

namespace EzAccounting.Tax;

/// <param name="IsBlocking">true 時不能儲存；false 是提醒，憑證本身可能就是如此。</param>
public sealed record DocumentProblem(bool IsBlocking, string Message);

/// <summary>每種憑證的欄位規則。來源是作業要點第二十點與官方申報軟體（BLR 11600.00）內附的進項、銷項說明。</summary>
public static class DocumentRules
{
    // 官方檔案的銷售額 12 碼、稅額 10 碼
    private const decimal MaxAmount = 999_999_999_999m;
    private const decimal MaxTax = 9_999_999_999m;

    /// <summary>銷售額要填含稅總額、稅額填 0：二聯式發票、開給個人的發票，以及二聯式收銀機發票的進項。</summary>
    public static bool IsTaxInclusive(DocumentType type, string number, string? counterpartTaxId) =>
        type == DocumentType.SalesDuplicate
        || ((type == DocumentType.SalesTriplicate || type == DocumentType.SalesElectronic || type == DocumentType.SalesWithoutInvoice) && counterpartTaxId is null)
        || (type == DocumentType.PurchaseOther && DocumentType.IsInvoiceNumber(number));

    /// <summary>
    /// 這張憑證的銷售額已含稅，要自行換算。除了規定要填含稅總額的種類，
    /// 其他載有稅額的憑證沒有填稅額時也視為含稅；其他種類的稅額是 0 就是 0，不能自己算出憑證上沒有的稅額。
    /// </summary>
    public static bool IsAmountInclusive(TaxDocument document) =>
        IsTaxInclusive(document.Type, document.Number, document.CounterpartTaxId)
        || (document.Type == DocumentType.PurchaseOther && document.Tax == 0);

    /// <summary>沒有稅額可言：國外勞務與沒有營業稅的收據。</summary>
    public static bool HasNoTax(DocumentType type) => !type.IsInMediaFile;

    /// <summary>
    /// 官方申報軟體會把這個憑證號碼當成發票字軌，並標示錯誤。官方說明只禁止「2 碼英文加 8 碼數字」，
    /// 但 BLR 11600.00 實測格式 22 與 24 只要前 2 碼都是英文就會標示；格式 34 與 36 不會。
    /// </summary>
    public static bool IsNumberMistakenForInvoice(TaxDocument document) =>
        (document.Type == DocumentType.PurchaseOther || document.Type == DocumentType.PurchaseOtherAllowance)
        && !DocumentType.IsInvoiceNumber(document.Number)
        && document.Number.Length >= 2 && char.IsAsciiLetter(document.Number[0]) && char.IsAsciiLetter(document.Number[1]);

    /// <summary>依規則應有的稅額。</summary>
    public static decimal ExpectedTax(TaxDocument document) =>
        TaxMustBeZero(document) ? 0 : VatRules.For(document.Month).TaxOn(document.Amount);

    /// <summary>不合規定的地方，必須修正的排在前面。</summary>
    /// <param name="companyTaxId">公司的統一編號；成立前為 null。</param>
    public static IReadOnlyList<DocumentProblem> Check(TaxDocument document, string? companyTaxId, DateOnly today) =>
    [
        .. Errors(document, companyTaxId, today).Select(message => new DocumentProblem(true, message)),
        .. Warnings(document).Select(message => new DocumentProblem(false, message)),
    ];

    private static IEnumerable<string> Errors(TaxDocument document, string? companyTaxId, DateOnly today)
    {
        var type = document.Type;
        if (NumberProblem(type, document.Number) is { } numberProblem)
        {
            yield return numberProblem;
        }

        if (document.NumberEnd is { } end)
        {
            if (!type.IsSalesInvoice || document.CounterpartTaxId is not null)
            {
                yield return "只有開給個人、作廢或空白未使用的銷項發票，才能填起訖號碼。";
            }
            else if (end.Length != 8 || !end.All(char.IsAsciiDigit)
                || !DocumentType.IsInvoiceNumber(document.Number) || string.CompareOrdinal(end, document.Number[2..]) <= 0)
            {
                yield return "發票訖號必須是 8 位數字，而且大於起號。";
            }
        }

        if (document.CounterpartTaxId is { } taxId)
        {
            if (!BusinessTaxId.IsValid(taxId))
            {
                yield return $"{Counterpart(type)}統一編號 {taxId} 不正確。";
            }
            else if (taxId == companyTaxId)
            {
                yield return $"{Counterpart(type)}統一編號不能是自己公司。";
            }

            if (type == DocumentType.SalesDuplicate)
            {
                yield return "二聯式發票是開給個人的，不能填買方統一編號。";
            }
        }
        else if (type.IsPurchase && type.IsInMediaFile
            && (type != DocumentType.PurchaseOther || DocumentType.IsInvoiceNumber(document.Number)))
        {
            yield return "必須填賣方統一編號。";
        }

        if (document.Month > AccountingMonth.Of(today) || document.IssuedOn > today)
        {
            yield return "憑證日期不能晚於今天。";
        }

        if (document.IssuedOn is { } issued && AccountingMonth.Of(issued) != document.Month)
        {
            yield return "憑證日期和月份不同。";
        }

        if (!FilingPeriods.IsAllowed(type, document.Month, document.FilingPeriod))
        {
            yield return $"這張憑證不能在 {document.FilingPeriod} 的期別申報，可以申報的是 {FilingPeriods.Name(FilingPeriods.Of(document.Month))}"
                + (FilingPeriods.Latest(type, document.Month) == FilingPeriods.Of(document.Month) ? "。" : "或之後的期別。");
        }

        foreach (var message in AmountErrors(document).Concat(ForeignErrors(document)))
        {
            yield return message;
        }

        if (!type.IsPurchase && (document.IsFixedAsset || document.NonDeductible is not null))
        {
            yield return "銷項憑證沒有可否扣抵的區分。";
        }

        if (type.IsPurchase && type.IsInMediaFile && document is { Treatment: not TaxTreatment.Taxable, NonDeductible: null })
        {
            yield return "免稅或零稅率的進項沒有稅額可以扣抵，請標示為不可扣抵。";
        }

        var needsCustoms = !type.IsPurchase && !type.IsAllowance && document.Treatment == TaxTreatment.ZeroRated;
        if (needsCustoms != document.Customs is not null)
        {
            yield return needsCustoms ? "零稅率銷售必須選擇通關方式。" : "只有零稅率銷售才需要通關方式。";
        }
    }

    private static IEnumerable<string> AmountErrors(TaxDocument document)
    {
        var (amount, tax) = (document.Amount, document.Tax);
        if (amount != decimal.Truncate(amount) || tax != decimal.Truncate(tax))
        {
            yield return "銷售額與稅額必須是整數元。";
        }

        if (amount is < 0 or > MaxAmount || tax is < 0 or > MaxTax)
        {
            yield return "銷售額或稅額超出範圍。折讓單也請填正數。";
        }

        if (document.Treatment is TaxTreatment.Void or TaxTreatment.Unused)
        {
            if (!document.Type.IsSalesInvoice)
            {
                yield return "只有銷項發票才能標示作廢或空白未使用。";
            }

            if (amount != 0 || tax != 0 || document.CounterpartTaxId is not null)
            {
                yield return "作廢或空白未使用的發票，金額必須是 0，也不填買方。";
            }

            yield break;
        }

        if (amount == 0)
        {
            yield return "請填寫大於 0 的金額。";
        }

        if (tax != 0 && TaxMustBeZero(document))
        {
            yield return document.Treatment == TaxTreatment.Taxable && !HasNoTax(document.Type)
                ? "這種憑證的銷售額要填含稅總額，稅額填 0。"
                : "這張憑證沒有營業稅，稅額必須是 0。";
        }
    }

    private static IEnumerable<string> ForeignErrors(TaxDocument document)
    {
        if (document.Foreign is not { } foreign)
        {
            yield break;
        }

        if (foreign.Amount >= 1_000_000_000_000m)
        {
            yield return "外幣金額太大，請重新確認。";
            yield break;
        }

        if (document.Type.IsPurchase || document.Type.IsAllowance || !document.NeedsVoucher || document.NumberEnd is not null || foreign.Currency == Currency.Twd)
        {
            yield return "只有單張的銷項憑證才能填外幣金額。";
        }

        if (foreign.Amount <= 0 || decimal.Round(foreign.Amount, foreign.Currency.DecimalPlaces) != foreign.Amount)
        {
            yield return $"外幣金額必須大於 0，而且最多 {foreign.Currency.DecimalPlaces} 位小數。";
        }

        if (!ExchangeRate.IsValid(foreign.Rate))
        {
            yield return "匯率必須大於 0，而且最多 8 位小數。";
        }
        else if (document.Total != ExchangePosting.ToWholeTwd(foreign.Amount, foreign.Rate))
        {
            yield return $"新臺幣總額必須等於外幣金額乘以匯率（{ExchangePosting.ToWholeTwd(foreign.Amount, foreign.Rate):#,0} 元）。";
        }

        if (document.RateSource.Length is 0 or > 100)
        {
            yield return "請填寫匯率來源，例如「玉山銀行 2026-03-05 即期買入」，最多 100 個字。";
        }
    }

    private static IEnumerable<string> Warnings(TaxDocument document)
    {
        // 其他載有稅額的憑證可以只填含稅總額，這時稅額為 0 是正確的
        var expected = ExpectedTax(document);
        if (expected != document.Tax && expected != 0 && !(document.Type == DocumentType.PurchaseOther && document.Tax == 0))
        {
            yield return $"稅額 {document.Tax:#,0} 元和銷售額的 5%（{expected:#,0} 元）不同，請核對憑證。";
        }

        if (IsNumberMistakenForInvoice(document))
        {
            yield return "號碼的前 2 碼都是英文，官方申報軟體會當成發票字軌而標示錯誤，請核對憑證上的號碼。";
        }

        if (document.NonDeductible == NonDeductibleReason.Unspecified)
        {
            yield return "標示為不可扣抵，但沒有填原因。";
        }

        var own = FilingPeriods.Of(document.Month);
        if (document.Type is { IsPurchase: true, IsInMediaFile: true } && document.FilingPeriod > FilingPeriods.NextOf(own))
        {
            yield return "進項延後超過一期才申報，申報時要敘明理由。";
        }

        if (!document.Type.IsPurchase && document.Treatment is (TaxTreatment.ZeroRated or TaxTreatment.Exempt))
        {
            yield return "目前還不能產生含零稅率或免稅銷售的申報檔。";
        }
    }

    private static bool TaxMustBeZero(TaxDocument document) =>
        document.Treatment != TaxTreatment.Taxable || HasNoTax(document.Type)
        || IsTaxInclusive(document.Type, document.Number, document.CounterpartTaxId);

    private static string? NumberProblem(DocumentType type, string number)
    {
        var isInvoice = DocumentType.IsInvoiceNumber(number);
        return type.NumberRule switch
        {
            DocumentNumberRule.Invoice when !isInvoice => "發票號碼必須是 2 個大寫英文字母加 8 位數字。",
            DocumentNumberRule.InvoiceOrOther when !isInvoice && (number.Length is 0 or > 10 || !number.All(char.IsAsciiLetterOrDigit)) =>
                "請填發票號碼，或最多 10 碼英文與數字的憑證號碼。",
            DocumentNumberRule.Digits when number.Length is 0 or > 10 || !number.All(char.IsAsciiDigit) => "憑證號碼必須是最多 10 碼的數字。",
            DocumentNumberRule.Optional when number.Length > 40 => "號碼最多 40 個字。",
            _ => null,
        };
    }

    private static string Counterpart(DocumentType type) => type.IsPurchase ? "賣方" : "買方";
}
