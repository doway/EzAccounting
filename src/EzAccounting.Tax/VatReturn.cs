using EzAccounting.Core;

namespace EzAccounting.Tax;

/// <summary>
/// 401 申報書（專營應稅營業人）的各欄金額，以官方的欄位代號表示。
/// 欄位對應與公式的出處見 specs/004-vat-return/research.md R1。
/// </summary>
public sealed class VatReturn
{
    /// <summary>退回與折讓的欄位是減項，欄位本身填正數。</summary>
    private static readonly int[] Subtracted = [17, 18, 40, 41, 42, 43];

    /// <summary>合計欄由哪些欄位組成；48 與 49 另外包含直接計入的不可扣抵憑證與收據。</summary>
    private static readonly IReadOnlyDictionary<int, int[]> Totals = new Dictionary<int, int[]>
    {
        [21] = [1, 5, 9, 13, 17],
        [22] = [2, 6, 10, 14, 18],
        [44] = [28, 32, 36, 40],
        [45] = [29, 33, 37, 41],
        [46] = [30, 34, 38, 42],
        [47] = [31, 35, 39, 43],
        [48] = [28, 32, 36, 40, 48],
        [49] = [30, 34, 38, 42, 49],
        [107] = [29, 33, 37, 41, 31, 35, 39, 43],
    };

    private readonly IReadOnlyDictionary<int, decimal> _boxes;

    internal VatReturn(AccountingMonth period, int invoiceCount, IReadOnlyDictionary<int, decimal> boxes) =>
        (Period, InvoiceCount, _boxes) = (period, invoiceCount, boxes);

    /// <summary>期別的最後一個月。</summary>
    public AccountingMonth Period { get; }

    /// <summary>使用發票份數，不含作廢與空白未使用。</summary>
    public int InvoiceCount { get; }

    /// <param name="box">官方的欄位代號；沒有金額時為 0。</param>
    public decimal this[int box] => _boxes.GetValueOrDefault(box);

    /// <param name="documents">這一期的全部憑證。零稅率與免稅銷售不支援，也不會計入，必須先以 <see cref="IsUnsupported"/> 擋下。</param>
    /// <param name="carriedForward">上期累積留抵稅額。</param>
    public static VatReturn Calculate(AccountingMonth period, IReadOnlyCollection<TaxDocument> documents, decimal carriedForward)
    {
        var direct = new Dictionary<int, decimal>();
        foreach (var group in documents.Select(document => (Document: document, Target: TargetOf(document)))
            .Where(item => item.Target is not null).GroupBy(item => item.Target!.Value, item => item.Document))
        {
            // 含稅的憑證先加總再一次換算，和官方軟體相同；逐張四捨五入會有差額
            var (amount, tax) = VatRules.For(period).SplitInclusive(group.Where(IsAggregated).Sum(document => document.Amount));
            foreach (var document in group.Where(document => !IsAggregated(document)))
            {
                var split = DocumentPosting.Split(document);
                (amount, tax) = (amount + split.Net, tax + split.Tax);
            }

            Add(group.Key.AmountBox, group.Key.IsSubtracted ? -amount : amount);
            if (group.Key.TaxBox is { } taxBox)
            {
                Add(taxBox, tax);
            }
        }

        decimal Direct(int box) => direct.GetValueOrDefault(box);
        void Add(int box, decimal value) => direct[box] = Direct(box) + value;

        var boxes = new Dictionary<int, decimal>(direct);
        foreach (var (total, parts) in Totals)
        {
            boxes[total] = parts.Sum(box => Subtracted.Contains(box) ? -Direct(box) : Direct(box));
        }

        boxes[25] = boxes[21];
        boxes[101] = boxes[22];
        boxes[108] = carriedForward;
        boxes[110] = boxes[107] + carriedForward;
        boxes[111] = Math.Max(boxes[101] - boxes[110], 0);
        boxes[112] = Math.Max(boxes[110] - boxes[101], 0);
        boxes[113] = boxes[47];
        boxes[114] = Math.Max(Math.Min(boxes[112], boxes[113]), 0);
        boxes[115] = boxes[112] - boxes[114];
        return new VatReturn(
            period, documents.Where(document => document.Type.IsSalesInvoice && document.NeedsVoucher).Sum(document => document.Count), boxes);
    }

    /// <summary>零稅率或免稅的銷售要用其他欄位或申報書申報，目前還不支援。</summary>
    public static bool IsUnsupported(TaxDocument document) =>
        !document.Type.IsPurchase && document.Treatment is TaxTreatment.ZeroRated or TaxTreatment.Exempt;

    /// <summary>
    /// 一張憑證在某一欄的金額（減項為負數），不屬於那一欄時為 null。
    /// 含稅的憑證是單張換算的結果，加總後和彙總換算的欄位可能差幾元。
    /// </summary>
    public static decimal? ContributionOf(TaxDocument document, int box)
    {
        if (TargetOf(document) is not { } target)
        {
            return null;
        }

        var sources = Totals.GetValueOrDefault(box switch { 25 => 21, 101 => 22, 113 => 47, _ => box }) ?? [box];
        var (net, tax) = DocumentPosting.Split(document);
        return sources.Contains(target.AmountBox) ? Signed(net)
            : target.TaxBox is { } taxBox && sources.Contains(taxBox) ? Signed(tax)
            : null;

        decimal Signed(decimal value) => document.Type.IsAllowance ? -value : value;
    }

    /// <summary>這張憑證的金額已含稅，要和同欄的其他含稅憑證加總後換算。</summary>
    internal static bool IsAggregated(TaxDocument document) =>
        TargetOf(document)?.TaxBox is not null && DocumentRules.IsAmountInclusive(document);

    private static Target? TargetOf(TaxDocument document)
    {
        var type = document.Type;
        if (!document.NeedsVoucher || IsUnsupported(document))
        {
            return null;
        }

        if (type == DocumentType.ForeignService)
        {
            return new Target(74, null, false);
        }

        // 不可扣抵的折讓沒有自己的欄位，直接從進項總金額扣除
        if (type == DocumentType.Receipt || document.NonDeductible is not null)
        {
            return new Target(document.IsFixedAsset ? 49 : 48, null, type.IsAllowance);
        }

        var box = type.Code switch
        {
            "31" => 1,
            "35" => 5,
            "32" => 9,
            "36" => 13,
            "33" or "34" => 17,
            "21" => 28,
            "25" => 32,
            "22" => 36,
            "23" or "24" => 40,
            _ => throw new ArgumentException($"不知道種類 {type.Code} 要填在哪一欄。", nameof(document)),
        };
        var asset = document.IsFixedAsset ? 2 : 0;
        return new Target(box + asset, box + asset + 1, false);
    }

    private readonly record struct Target(int AmountBox, int? TaxBox, bool IsSubtracted);
}
