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

    /// <summary>完整的蘋方是 CFF 格式。只更換字碼對照表，外觀與寬度都不變。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CFF字型的外觀與寬度不變(bool isBold)
    {
        using var source = SKFontManager.Default.MatchFamily("PingFang TC", isBold ? SKFontStyle.Bold : SKFontStyle.Normal);
        Assert.SkipWhen(source is null || source.GetTableSize(0x43464620) == 0, "沒有 CFF 格式的蘋方");
        using var original = new SKFont(source, 1000);
        using var subset = FontSubset.Create(source, Characters(original, "目日，A1"));
        Assert.NotNull(subset);
        using var kept = new SKFont(subset, 1000);

        foreach (var text in new[] { "目", "日", "，", "A", "1" })
        {
            Assert.NotEqual("", Outline(original, text));
            Assert.Equal(Outline(original, text), Outline(kept, text));
            Assert.Equal(original.MeasureText(text), kept.MeasureText(text));
        }

        // 沒有用到的字與外觀相同的部首符號都不在對照表
        Assert.NotEqual(0, original.GetGlyph(0x2F6C));
        Assert.All(new[] { 0x2F6C, 'Z' }, character => Assert.Equal(0, kept.GetGlyph(character)));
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
