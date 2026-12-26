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

        return DocumentRules.IsAmountInclusive(document) ? VatRules.For(document.Month).SplitInclusive(document.Amount) : (document.Amount, document.Tax);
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
            JournalLine.CreditOf(settlement, net + tax, document.Foreign is null ? "" : ExchangePosting.Memo(document.Foreign, document.RateSource)) with
            {
                Foreign = document.Foreign,
            },
        ];

        // 銷貨折讓和進貨同方向（借方減少收入），進貨折讓和銷貨同方向
        return document.Type.IsPurchase != document.Type.IsAllowance ? purchase : [.. purchase.Reverse().Select(line => line.Reversed())];
    }
}
