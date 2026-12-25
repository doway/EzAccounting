using System.Globalization;
using System.Text;
using EzAccounting.Core;

namespace EzAccounting.Tax;

/// <summary>申報書檔的營業人與申報人。</summary>
/// <param name="County">縣市別代號，見 <see cref="Counties"/>。</param>
/// <param name="Name">申報人姓名，最多 12 字。</param>
public sealed record ReturnFiler(
    string BusinessTaxId, string RegistrationNumber, string County, string Name, string PhoneArea, string Phone, string PhoneExtension = "");

/// <summary>
/// 營業稅申報書檔（.TET_U）：一列 112 欄。欄位順序見 docs/vat-filing/README.md，
/// 金額以最後一碼同時表示數字與正負號。
/// </summary>
public static class ReturnFile
{
    private const int FieldCount = 112;
    private const string PositiveDigits = "{ABCDEFGHI";
    private const string NegativeDigits = "}JKLMNOPQR";

    /// <summary>連續欄位的起始欄序、長度與各欄的申報書代號。官方格式改版時依期別選用新的一份。</summary>
    private static readonly (int First, int Width, int[] Boxes)[] Layout =
    [
        (9, 12, [1, 5, 9, 13, 17, 21]),
        (15, 10, [2, 6, 10, 14, 18, 22]),
        (21, 12, [82, 7, 15, 19, 23, 4, 8, 12, 16, 20, 24]),
        (32, 12, [52]), (33, 10, [53]), (34, 12, [54]), (35, 10, [55]), (36, 12, [56]),
        (37, 10, [57]), (38, 12, [58]), (39, 10, [59]), (40, 12, [60]), (41, 10, [61]),
        (42, 12, [62, 63]), (44, 10, [64]), (45, 12, [65]), (46, 10, [66]),
        (47, 12, [25, 26, 27, 28, 30, 32, 34, 36, 38, 40, 42, 44, 46]),
        (60, 10, [29, 31, 33, 35, 37, 39, 41, 43, 45, 47]),
        (70, 12, [48, 49]), (73, 10, [51]),
        (74, 12, [78, 80, 73, 74]),
        (78, 10, [79, 81, 75, 76]),
        (82, 10, [101, 103, 104, 105, 106, 107, 108, 109, 110, 111, 112, 113, 114, 115]),
        (105, 12, [67, 69, 71]), (108, 10, [68, 70, 72]), (111, 12, [84]), (112, 10, [85]),
    ];

    /// <summary>申報書檔中的全部金額欄位代號。</summary>
    public static IReadOnlyList<int> Boxes { get; } = [.. Layout.SelectMany(part => part.Boxes)];

    public static byte[] Write(ReturnFiler filer, VatReturn vatReturn)
    {
        var fields = new string[FieldCount + 1];
        foreach (var (first, width, boxes) in Layout)
        {
            for (var i = 0; i < boxes.Length; i++)
            {
                fields[first + i] = Signed(vatReturn[boxes[i]], width);
            }
        }

        (fields[1], fields[2], fields[3], fields[4]) = ("1", "00000000", filer.BusinessTaxId, RocMonth.Format(vatReturn.Period));
        (fields[5], fields[6], fields[7]) = ("1", filer.RegistrationNumber, "0");
        fields[8] = vatReturn.InvoiceCount.ToString("D10", CultureInfo.InvariantCulture);
        fields[72] = "000";
        (fields[96], fields[97], fields[98], fields[99], fields[100]) = ("1", filer.County, "1", "", filer.Name);
        (fields[101], fields[102], fields[103], fields[104]) = (filer.PhoneArea, filer.Phone, filer.PhoneExtension, "");
        if (fields.Skip(1).Any(field => field is null || field.AsSpan().ContainsAny('|', '\r', '\n')))
        {
            throw new ArgumentException("申報書欄位不完整，或含有分隔符號。", nameof(filer));
        }

        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(string.Join('|', fields.Skip(1)) + "\r\n");
    }

    /// <exception cref="FormatException">不是 401 申報書檔。</exception>
    public static VatReturn Parse(ReadOnlySpan<byte> content)
    {
        string[] fields = ["", .. Encoding.UTF8.GetString(content).TrimEnd('\r', '\n').Split('|')];
        if (fields.Length != FieldCount + 1 || fields[1] != "1" || RocMonth.TryParse(fields[4]) is not { } period
            || !int.TryParse(fields[8], NumberStyles.None, CultureInfo.InvariantCulture, out var count))
        {
            throw new FormatException("不是 401 申報書檔。");
        }

        return new VatReturn(period, count, Layout.SelectMany(part => part.Boxes.Select((box, i) => (box, Value: Value(fields[part.First + i], part.Width))))
            .ToDictionary(item => item.box, item => item.Value));
    }

    private static string Signed(decimal value, int width)
    {
        var digits = Math.Abs(value).ToString("0", CultureInfo.InvariantCulture).PadLeft(width, '0');
        return decimal.Truncate(value) == value && digits.Length == width
            ? digits[..^1] + (value < 0 ? NegativeDigits : PositiveDigits)[digits[^1] - '0']
            : throw new ArgumentOutOfRangeException(nameof(value), value, $"申報書金額必須是 {width} 位以內的整數。");
    }

    private static decimal Value(string text, int width)
    {
        if (text.Length == width && decimal.TryParse(text[..^1], NumberStyles.None, CultureInfo.InvariantCulture, out var leading))
        {
            if (PositiveDigits.IndexOf(text[^1], StringComparison.Ordinal) is >= 0 and var positive)
            {
                return (leading * 10) + positive;
            }

            if (NegativeDigits.IndexOf(text[^1], StringComparison.Ordinal) is >= 0 and var negative)
            {
                return -((leading * 10) + negative);
            }
        }

        throw new FormatException($"申報書金額「{text}」不正確。");
    }
}
