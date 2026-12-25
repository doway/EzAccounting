using EzAccounting.Core;

namespace EzAccounting.Tax;

/// <summary>結轉營業稅用到的科目。</summary>
/// <param name="Refund">應收的退稅款。</param>
/// <param name="Rounding">含稅憑證逐張入帳與彙總申報的尾差。</param>
public sealed record SettlementAccounts(Ulid OutputVat, Ulid InputVat, Ulid CarriedForward, Ulid Payable, Ulid Refund, Ulid Rounding);

/// <summary>申報後，把這一期的進項與銷項稅額轉成應付、留抵或應收退稅。</summary>
public static class VatSettlement
{
    /// <param name="documents">這一期的全部憑證。不可改用科目餘額，因為延後申報的進項已經入帳但還沒扣抵。</param>
    /// <returns>沒有任何金額時為空。</returns>
    /// <exception cref="InvalidOperationException">帳上稅額和申報書的差額不是四捨五入造成的。</exception>
    public static IReadOnlyList<JournalLine> Lines(VatReturn vatReturn, IReadOnlyCollection<TaxDocument> documents, SettlementAccounts accounts)
    {
        var output = Posted(document => !document.Type.IsPurchase);
        var input = Posted(document => document.Type.IsPurchase);

        // 每張最多差 0.5 元，彙總後也最多差 0.5 元，所以差額不會超過張數
        var difference = output - vatReturn[101] - (input - vatReturn[107]);
        if (Math.Abs(difference) > documents.Count(VatReturn.IsAggregated))
        {
            throw new InvalidOperationException($"帳上的營業稅和申報書相差 {difference} 元，不是四捨五入造成的。");
        }

        // 正數為借方，負數為貸方
        (Ulid Account, decimal Debit, string Memo)[] entries =
        [
            (accounts.OutputVat, output, ""),
            (accounts.InputVat, -input, ""),
            (accounts.CarriedForward, vatReturn[115] - vatReturn[108], ""),
            (accounts.Refund, vatReturn[114], ""),
            (accounts.Payable, -vatReturn[111], ""),
            (accounts.Rounding, -difference, "營業稅尾差"),
        ];
        return
        [
            .. entries.Where(entry => entry.Debit > 0).Select(entry => JournalLine.DebitOf(entry.Account, entry.Debit, entry.Memo)),
            .. entries.Where(entry => entry.Debit < 0).Select(entry => JournalLine.CreditOf(entry.Account, -entry.Debit, entry.Memo)),
        ];

        decimal Posted(Func<TaxDocument, bool> filter) => documents.Where(document => document.NeedsVoucher && filter(document))
            .Sum(document => DocumentPosting.Split(document).Tax * (document.Type.IsAllowance ? -1 : 1));
    }
}
