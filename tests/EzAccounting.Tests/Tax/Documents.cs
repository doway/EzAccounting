using EzAccounting.Core;
using EzAccounting.Tax;

namespace EzAccounting.Tests.Tax;

/// <summary>測試用的憑證，都是 2026 年 9 月。統一編號是符合檢查碼規則的假號碼。</summary>
internal static class Documents
{
    public const string Company = "12345675";
    public const string Other = "10000200";

    /// <summary>規定要填含稅總額的種類不填稅額，其他依 5% 計算。</summary>
    public static TaxDocument Of(DocumentType type, decimal amount = 1_000, string? counterpart = Other, string? number = null)
    {
        var document = new TaxDocument
        {
            Type = type,
            Number = number ?? type.NumberRule switch
            {
                DocumentNumberRule.Digits => "0000000001",
                DocumentNumberRule.Optional => "",
                DocumentNumberRule.InvoiceOrOther when !type.IsAllowance => "A123",
                _ => "AB12345678",
            },
            Month = new AccountingMonth(2026, 9),
            IssuedOn = new DateOnly(2026, 9, 15),
            FilingPeriod = new AccountingMonth(2026, 10),
            CounterpartTaxId = type == DocumentType.SalesDuplicate ? null : counterpart,
            Amount = amount,
        };
        return document with { Tax = DocumentRules.ExpectedTax(document) };
    }
}
