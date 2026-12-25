using EzAccounting.Core;

namespace EzAccounting.Tax;

/// <summary>由憑證產生分錄，並依可否扣抵與買受人拆出營業稅。</summary>
public static class DocumentPosting
{
    /// <summary>憑證的銷售額與可以入帳到進項或銷項稅額的金額，兩者相加等於總額。</summary>
    public static (decimal Net, decimal Tax) Split(TaxDocument document)
    {
        if (document.Treatment != TaxTreatment.Taxable || DocumentRules.HasNoTax(document.Type) || document.NonDeductible is not null)
        {
            return (document.Total, 0);
        }

        // 只有規定要填含稅總額的憑證才拆分；其他憑證的稅額是 0 就是 0，不能自己算出憑證上沒有的稅額
        var isInclusive = DocumentRules.IsTaxInclusive(document.Type, document.Number, document.CounterpartTaxId)
            || (document.Type == DocumentType.PurchaseOther && document.Tax == 0);
        return isInclusive ? VatRules.For(document.Month).SplitInclusive(document.Amount) : (document.Amount, document.Tax);
    }

    /// <param name="inputVatId">「進項稅額」科目。</param>
    /// <param name="outputVatId">「銷項稅額」科目。</param>
    /// <exception cref="ArgumentException">憑證還沒有分類，或不需要傳票。</exception>
    public static IReadOnlyList<JournalLine> Lines(TaxDocument document, Ulid inputVatId, Ulid outputVatId)
    {
        if (!document.NeedsVoucher || document.AccountId is not { } account || document.SettlementAccountId is not { } settlement)
        {
            throw new ArgumentException("憑證還沒有分類，或不需要傳票。", nameof(document));
        }

        var (net, tax) = Split(document);
        IReadOnlyList<JournalLine> purchase =
        [
            JournalLine.DebitOf(account, net),
            .. tax == 0 ? Array.Empty<JournalLine>() : [JournalLine.DebitOf(document.Type.IsPurchase ? inputVatId : outputVatId, tax)],
            JournalLine.CreditOf(settlement, net + tax),
        ];

        // 銷貨折讓和進貨同方向（借方減少收入），進貨折讓和銷貨同方向
        return document.Type.IsPurchase != document.Type.IsAllowance ? purchase : [.. purchase.Reverse().Select(line => line.Reversed())];
    }
}
