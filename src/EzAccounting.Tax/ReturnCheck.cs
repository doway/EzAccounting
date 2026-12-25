using System.Globalization;
using EzAccounting.Core;

namespace EzAccounting.Tax;

/// <summary>缺少的發票號碼。</summary>
/// <param name="NumberEnd">連續缺號的訖號，只有八碼數字；只缺一張時為 null。</param>
public sealed record InvoiceGap(string Number, string? NumberEnd)
{
    public override string ToString() => NumberEnd is null ? Number : $"{Number}～{NumberEnd}";
}

/// <summary>產生申報檔前後的檢查。</summary>
public static class ReturnCheck
{
    /// <summary>
    /// 把兩個檔案讀回來互相核對。官方軟體要到最後一步才會發現漏報，所以要在輸出前先檢查。
    /// 必須從檔案內容比較，不能比較計算過程，才會發現寫錯位置或漏寫。
    /// </summary>
    /// <param name="notInMediaFile">不寫入進銷項檔的憑證：國外勞務與收據。</param>
    /// <returns>不符的地方；相符時為空。</returns>
    public static IReadOnlyList<string> Compare(
        ReadOnlySpan<byte> mediaFile, ReadOnlySpan<byte> returnFile, IEnumerable<TaxDocument> notInMediaFile)
    {
        var rows = MediaFile.Parse(mediaFile);
        if (rows.FirstOrDefault(row => row.Problem is not null) is { } invalid)
        {
            return [$"進銷項檔第 {invalid.LineNumber} 列不正確：{invalid.Problem}"];
        }

        var actual = ReturnFile.Parse(returnFile);
        var expected = VatReturn.Calculate(
            actual.Period, [.. rows.Select(row => row.Document!), .. notInMediaFile.Where(document => !document.Type.IsInMediaFile)], actual[108]);
        return
        [
            .. expected.InvoiceCount == actual.InvoiceCount
                ? Array.Empty<string>() : [$"發票份數：進銷項檔 {expected.InvoiceCount}，申報書 {actual.InvoiceCount}"],
            .. ReturnFile.Boxes.Where(box => expected[box] != actual[box]).Order()
                .Select(box => string.Create(CultureInfo.InvariantCulture, $"第 {box} 欄：進銷項檔 {expected[box]:#,0}，申報書 {actual[box]:#,0}")),
        ];
    }

    /// <summary>同一字軌已登錄的號碼之間，沒有登錄的號碼。作廢與空白未使用也要登錄。</summary>
    public static IReadOnlyList<InvoiceGap> FindGaps(IEnumerable<TaxDocument> documents)
    {
        var gaps = new List<InvoiceGap>();
        foreach (var track in documents.Where(document => document.Type.IsSalesInvoice)
            .GroupBy(document => (document.Month.Year, Prefix: document.Number[..2])).OrderBy(track => track.Key.Year).ThenBy(track => track.Key.Prefix, StringComparer.Ordinal))
        {
            int? last = null;
            foreach (var (from, to) in track.Select(document => (From: Digits(document.Number[2..]), To: Digits(document.NumberEnd ?? document.Number[2..]))).Order())
            {
                if (last is { } previous && from > previous + 1)
                {
                    gaps.Add(new InvoiceGap(track.Key.Prefix + Text(previous + 1), from == previous + 2 ? null : Text(from - 1)));
                }

                last = Math.Max(last ?? 0, to);
            }
        }

        return gaps;

        static int Digits(string text) => int.Parse(text, CultureInfo.InvariantCulture);
        static string Text(int number) => number.ToString("D8", CultureInfo.InvariantCulture);
    }
}
