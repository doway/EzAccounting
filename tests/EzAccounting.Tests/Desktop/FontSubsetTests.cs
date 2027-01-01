using EzAccounting.Desktop;
using SkiaSharp;

namespace EzAccounting.Tests.Desktop;

public sealed class FontSubsetTests
{
    /// <summary>Arial 在兩種系統都有，而且是 TrueType 字型；é 由兩個字形組成。</summary>
    [Fact]
    public void 用到的字外觀相同而沒用到的字是空白()
    {
        using var source = SKFontManager.Default.MatchFamily("Arial");
        Assert.SkipWhen(source is null, "沒有 Arial");
        using var original = new SKFont(source, 1000);
        using var subset = FontSubset.Create(source, Characters(original, "Aé1,234"));
        Assert.NotNull(subset);
        using var kept = new SKFont(subset, 1000);

        foreach (var text in new[] { "A", "é", "1", ",", "4" })
        {
            Assert.Equal(Outline(original, text), Outline(kept, text));
            Assert.Equal(original.MeasureText(text), kept.MeasureText(text));
        }

        Assert.NotEqual("", Outline(original, "Z"));
        using var unused = kept.GetGlyphPath(original.GetGlyph('Z'));
        Assert.True(unused is null || unused.IsEmpty);
        Assert.Equal(0, kept.GetGlyph('Z'));
    }

    [Fact]
    public void 彩色的字不處理()
    {
        using var emoji = SKFontManager.Default.MatchCharacter(0x1F600);
        Assert.SkipWhen(emoji is null, "沒有表情符號的字型");
        using var font = new SKFont(emoji, 100);

        Assert.Null(FontSubset.Create(emoji, Characters(font, "😀")));
    }

    private static Dictionary<int, ushort> Characters(SKFont font, string text) =>
        text.EnumerateRunes().Select(rune => rune.Value).Distinct().ToDictionary(character => character, character => font.GetGlyph(character));

    private static string Outline(SKFont font, string text)
    {
        using var path = font.GetGlyphPath(font.GetGlyph(char.ConvertToUtf32(text, 0)));
        return path?.ToSvgPathData() ?? "";
    }
}
