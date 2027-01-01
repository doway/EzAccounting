using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace EzAccounting.Tests.Desktop;

/// <summary>PDF 裡供搜尋與複製的文字。</summary>
/// <param name="Mapped">文字對照表（ToUnicode）的目的字碼。</param>
/// <param name="Marked">另外標記的原文（ActualText）；只用在無法更正對照表的字型。</param>
internal sealed partial record PdfText(IReadOnlySet<int> Mapped, IReadOnlySet<int> Marked)
{
    /// <summary>外觀和一般的字相同的部首符號。</summary>
    public static bool IsRadical(int character) => character is >= 0x2E80 and <= 0x2FDF;

    public static PdfText Read(byte[] pdf)
    {
        var (mapped, marked) = (new HashSet<int>(), new HashSet<int>());
        foreach (var content in Stream().Matches(Encoding.Latin1.GetString(pdf)).Select(match => Inflate(Encoding.Latin1.GetBytes(match.Groups[1].Value))))
        {
            foreach (var line in Mappings().Matches(content).SelectMany(match => match.Groups[2].Value.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
            {
                // 單字：<字形> <字碼>；連續的字：<第一個字形> <最後一個字形> <第一個字碼>
                var values = Hex().Matches(line).Select(match => match.Groups[1].Value).ToList();
                var first = char.ConvertToUtf32(Decode(values[^1]), 0);
                var count = values.Count == 3 ? Number(values[1]) - Number(values[0]) + 1 : 1;
                mapped.UnionWith(Enumerable.Range(first, count));
            }

            foreach (var text in ActualText().Matches(content).Select(match => Decode(match.Groups[1].Value)))
            {
                marked.UnionWith(text.EnumerateRunes().Select(rune => rune.Value));
            }
        }

        return new PdfText(mapped, marked);
    }

    private static int Number(string hex) => int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private static string Decode(string hex) => Encoding.BigEndianUnicode.GetString(Convert.FromHexString(hex));

    private static string Inflate(byte[] content)
    {
        try
        {
            using var stream = new ZLibStream(new MemoryStream(content), CompressionMode.Decompress);
            using var reader = new StreamReader(stream, Encoding.Latin1);
            return reader.ReadToEnd();
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException)
        {
            return "";
        }
    }

    [GeneratedRegex(@"stream\r?\n(.*?)\r?\nendstream", RegexOptions.Singleline)]
    private static partial Regex Stream();

    [GeneratedRegex(@"beginbf(char|range)\s(.*?)endbf", RegexOptions.Singleline)]
    private static partial Regex Mappings();

    [GeneratedRegex("<([0-9A-Fa-f]+)>")]
    private static partial Regex Hex();

    [GeneratedRegex("/ActualText <FEFF([0-9A-Fa-f]+)>")]
    private static partial Regex ActualText();
}
