using System.Globalization;
using System.Text;
using EzAccounting.Application;
using SkiaSharp;

namespace EzAccounting.Desktop;

/// <summary>把報表排成 A4 直式的 PDF。每一頁都有表頭與頁碼，金額不會被截斷。</summary>
internal static class ReportPdf
{
    // 單位是點，1 點是 1/72 英寸
    private const float PageWidth = 595;
    private const float PageHeight = 842;
    private const float Margin = 42;
    private const float ContentWidth = PageWidth - (2 * Margin);
    private const float ContentBottom = PageHeight - Margin - 14;
    private const float CellGap = 10;
    private const float Indent = 12;

    /// <summary>文字欄至少要這麼寬；金額很大時縮小字型，不讓金額換行。</summary>
    private const float MinTextWidth = 130;
    private const float MaxFontSize = 9;
    private const float MinFontSize = 5;

    /// <param name="families">依序嘗試的字型；測試用。</param>
    public static byte[] Write(Report report, params string[] families)
    {
        using var fonts = new FontSet(families);
        var (size, widths) = Columns(report, fonts);
        var header = Row(report, fonts, size, widths, new ReportRow(ReportRowStyle.Heading, [.. report.Columns.Select(column => new ReportCell(column.Name))]), isHeader: true);
        var pages = Paginate(Blocks(report, fonts, size, widths), HeaderTop + header.Height + 4);

        // 先畫一次但不輸出，才知道要嵌入哪些字
        using (var nowhere = new SKNoDrawCanvas((int)PageWidth, (int)PageHeight))
        {
            for (var i = 0; i < pages.Count; i++)
            {
                DrawPage(nowhere, i);
            }
        }

        fonts.KeepDrawnOnly();
        using var stream = new MemoryStream();
        using (var document = SKDocument.CreatePdf(stream, new SKDocumentPdfMetadata { Title = $"{report.CompanyName} {report.Title} {report.PeriodText}" }))
        {
            for (var i = 0; i < pages.Count; i++)
            {
                DrawPage(document.BeginPage(PageWidth, PageHeight), i);
                document.EndPage();
            }

            document.Close();
        }

        return stream.ToArray();

        void DrawPage(SKCanvas canvas, int index)
        {
            DrawTitle(canvas, report, fonts);
            Line(canvas, HeaderTop - 2, 0.8f);
            header.Draw(canvas, HeaderTop);
            Line(canvas, HeaderTop + header.Height + 1, 0.8f);
            foreach (var (block, top) in pages[index])
            {
                block.Draw(canvas, top);
            }

            var number = $"第 {index + 1} 頁，共 {pages.Count} 頁";
            fonts.Draw(canvas, number, (PageWidth - fonts.Measure(number, 8, false)) / 2, PageHeight - Margin + 6, 8, false);
        }
    }

    private const float HeaderTop = Margin + 62;

    /// <param name="KeepWithNext">不可單獨留在頁尾，例如標題。</param>
    private sealed record Block(float Height, bool KeepWithNext, Action<SKCanvas, float> Draw);

    private static void DrawTitle(SKCanvas canvas, Report report, FontSet fonts)
    {
        Centered(report.CompanyName, Margin + 8, 11, false);
        Centered(report.Title, Margin + 28, 15, true);
        Centered(report.PeriodText, Margin + 44, 9, false);
        fonts.Draw(canvas, Report.UnitText, PageWidth - Margin - fonts.Measure(Report.UnitText, 8, false), Margin + 54, 8, false);

        // 名稱很長時縮小，不可截斷
        void Centered(string text, float baseline, float size, bool isBold)
        {
            var fitted = MathF.Min(size, size * ContentWidth / MathF.Max(1, fonts.Measure(text, size, isBold)));
            fonts.Draw(canvas, text, (PageWidth - fonts.Measure(text, fitted, isBold)) / 2, baseline, fitted, isBold);
        }
    }

    /// <summary>金額與日期欄依內容決定寬度，剩下的給文字欄。</summary>
    internal static (float Size, float[] Widths) Columns(Report report, FontSet fonts)
    {
        var fixedColumns = report.Columns.Select((column, index) => (column.Kind, Longest: column.Kind == ReportColumnKind.Text ? [] : Longest(report, index))).ToList();

        // 金額欄很多時不留最小寬度，否則會為了空白而縮小字型
        var minAmountWidth = report.Columns.Count(column => column.Kind == ReportColumnKind.Amount) > 4 ? 0 : 56;
        for (var size = MaxFontSize; ; size -= 0.5f)
        {
            var widths = fixedColumns.Select(column => column.Kind == ReportColumnKind.Text
                ? 0 : MathF.Max(column.Kind == ReportColumnKind.Amount ? minAmountWidth : 0, column.Longest.Max(text => fonts.Measure(text, size, true))) + CellGap).ToArray();
            var rest = ContentWidth - widths.Sum();
            if (rest >= MinTextWidth || size <= MinFontSize)
            {
                return (size, [.. widths.Select((width, index) => report.Columns[index].Kind == ReportColumnKind.Text ? MathF.Max(rest, MinTextWidth / 2) : width)]);
            }
        }
    }

    /// <summary>標題與字數最多的幾個，用來估計寬度；每個數字一樣寬，不必量每一列。標題的中文字較寬，字數少也一定要量。</summary>
    private static string[] Longest(Report report, int column) =>
        [.. report.Rows.Select(row => row.Cells[column].Text).Distinct().OrderByDescending(text => text.Length).Take(20), report.Columns[column].Name];

    private static IEnumerable<Block> Blocks(Report report, FontSet fonts, float size, float[] widths)
    {
        foreach (var row in report.Rows)
        {
            yield return Row(report, fonts, size, widths, row, isHeader: false);
        }

        yield return new Block(8, true, (_, _) => { });
        foreach (var note in report.Imbalance is { } imbalance ? [imbalance, .. report.Notes] : report.Notes)
        {
            var isBold = note == report.Imbalance;
            foreach (var line in fonts.Wrap("※ " + note, 8, isBold, ContentWidth))
            {
                yield return new Block(12, false, (canvas, top) => fonts.Draw(canvas, line, Margin, top + 9, 8, isBold));
            }
        }
    }

    private static Block Row(Report report, FontSet fonts, float size, float[] widths, ReportRow row, bool isHeader)
    {
        var isBold = row.Style != ReportRowStyle.Normal;
        var indent = report.IsIndented(row) ? Indent : 0;
        var cells = row.Cells.Select((cell, index) => (
            IsRight: report.Columns[index].Kind == ReportColumnKind.Amount,
            Lines: cell.Amount is not null ? [cell.Text] : fonts.Wrap(cell.Text, size, isBold, widths[index] - CellGap - (index == 0 ? indent : 0)))).ToList();
        var lineHeight = size * 1.45f;
        return new Block(cells.Max(cell => cell.Lines.Count) * lineHeight + 3, row.Style == ReportRowStyle.Heading, (canvas, top) =>
        {
            var left = Margin;
            for (var i = 0; i < cells.Count; i++)
            {
                for (var line = 0; line < cells[i].Lines.Count; line++)
                {
                    var text = cells[i].Lines[line];
                    var x = cells[i].IsRight ? left + widths[i] - fonts.Measure(text, size, isBold) : left + (i == 0 ? indent : 0);
                    fonts.Draw(canvas, text, x, top + 1.5f + (size * 1.05f) + (line * lineHeight), size, isBold);
                }

                left += widths[i];
            }

            if (!isHeader && row.Style is ReportRowStyle.Subtotal or ReportRowStyle.Total)
            {
                Line(canvas, top, row.Style == ReportRowStyle.Total ? 0.8f : 0.4f);
            }
        });
    }

    private static List<List<(Block Block, float Top)>> Paginate(IEnumerable<Block> blocks, float contentTop)
    {
        var pages = new List<List<(Block, float)>> { new() };
        var top = contentTop;
        var kept = new List<Block>();
        foreach (var block in blocks)
        {
            kept.Add(block);
            if (block.KeepWithNext)
            {
                continue;
            }

            if (top + kept.Sum(item => item.Height) > ContentBottom && pages[^1].Count > 0)
            {
                pages.Add([]);
                top = contentTop;
            }

            Place();
        }

        Place();
        return pages;

        void Place()
        {
            foreach (var item in kept)
            {
                pages[^1].Add((item, top));
                top += item.Height;
            }

            kept.Clear();
        }
    }

    private static void Line(SKCanvas canvas, float y, float thickness)
    {
        using var paint = new SKPaint { Color = SKColors.Black, StrokeWidth = thickness, IsStroke = true };
        canvas.DrawLine(Margin, y, PageWidth - Margin, y, paint);
    }

    /// <summary>繁體中文字型。蘋方沒有的字（例如韓文），逐字改用系統建議的字型。</summary>
    internal sealed class FontSet : IDisposable
    {
        /// <summary>不可放在行首的標點。</summary>
        private const string ClosingMarks = "，。、；：？！）」』》…";

        private static readonly string[] Families = ["PingFang TC", "Microsoft JhengHei"];

        private readonly Dictionary<bool, SKTypeface> _main;
        private readonly Dictionary<(int Character, bool IsBold), SKTypeface> _others = [];
        private readonly Dictionary<(SKTypeface Typeface, float Size), SKFont> _fonts = [];

        /// <summary>每種字型畫過的字碼與字形，以及只含這些字形的字型。</summary>
        private readonly Dictionary<SKTypeface, Dictionary<int, ushort>> _drawn = [];
        private readonly Dictionary<SKTypeface, SKTypeface> _subsets = [];
        private bool _isFinal;
        private readonly SKPaint _paint = new() { Color = SKColors.Black, IsAntialias = true };

        public FontSet(params string[] families)
        {
            var names = families.Length > 0 ? families : Families;
            _main = new() { [false] = Load(names, SKFontStyle.Normal), [true] = Load(names, SKFontStyle.Bold) };
        }

        public float Measure(string text, float size, bool isBold) =>
            Runs(text, isBold).Sum(run => Font(run.Typeface, size).MeasureText(run.Text));

        public void Draw(SKCanvas canvas, string text, float x, float baseline, float size, bool isBold)
        {
            foreach (var (typeface, run) in Runs(text, isBold))
            {
                var font = Font(typeface, size);
                if (!_isFinal)
                {
                    var drawn = _drawn.TryGetValue(typeface, out var found) ? found : _drawn[typeface] = [];
                    foreach (var rune in run.EnumerateRunes())
                    {
                        drawn[rune.Value] = font.GetGlyph(rune.Value);
                    }
                }

                if (_isFinal && !_subsets.ContainsKey(typeface))
                {
                    DrawMarked(canvas, run, x, baseline, font);
                }
                else
                {
                    canvas.DrawText(run, x, baseline, SKTextAlign.Left, Font(_subsets.GetValueOrDefault(typeface, typeface), size), _paint);
                }

                x += font.MeasureText(run);
            }
        }

        /// <summary>
        /// 不能更換字碼對照表的字型，把原文一起交給 SkiaSharp，由它在 PDF 標記對照表不正確的字（ActualText）。
        /// 「預覽程式」、Chrome 與 Edge 會使用這個標記，Firefox 不會。
        /// </summary>
        private void DrawMarked(SKCanvas canvas, string text, float x, float baseline, SKFont font)
        {
            // 空白的格子
            if (text.Length == 0)
            {
                return;
            }

            var glyphs = font.GetGlyphs(text);
            var content = Encoding.UTF8.GetBytes(text);
            var starts = new uint[glyphs.Length];
            var start = 0;
            foreach (var (index, rune) in text.EnumerateRunes().Index())
            {
                starts[index] = (uint)start;
                start += rune.Utf8SequenceLength;
            }

            using var builder = new SKTextBlobBuilder();
            var run = builder.AllocateHorizontalTextRun(font, glyphs.Length, 0, content.Length);
            run.SetGlyphs(glyphs);
            run.SetPositions(font.GetGlyphOffsets(text));
            run.SetText(content);
            run.SetClusters(starts);
            using var blob = builder.Build();
            canvas.DrawText(blob, x, baseline, _paint);
        }

        /// <summary>之後只用畫過的字，寫出的檔案才不會嵌入整套字型，文字也才能搜尋。</summary>
        public void KeepDrawnOnly()
        {
            _isFinal = true;
            foreach (var (typeface, characters) in _drawn)
            {
                if (FontSubset.Create(typeface, characters) is { } subset)
                {
                    _subsets[typeface] = subset;
                }
            }
        }

        /// <summary>依寬度換行。中文可以在任何字之間換行，英文單字盡量不拆開。</summary>
        public IReadOnlyList<string> Wrap(string text, float size, bool isBold, float width)
        {
            var clean = Clean(text);
            if (Measure(clean, size, isBold) <= width)
            {
                return [clean];
            }

            var lines = new List<string>();
            var line = "";
            var elements = StringInfo.GetTextElementEnumerator(clean);
            while (elements.MoveNext())
            {
                var element = elements.GetTextElement();
                if (line.Length > 0 && Measure(line + element, size, isBold) > width)
                {
                    var space = char.IsAsciiLetterOrDigit(element[0]) && char.IsAsciiLetterOrDigit(line[^1]) ? line.LastIndexOf(' ') : -1;
                    if (ClosingMarks.Contains(element, StringComparison.Ordinal) && line.Length > 1 && !char.IsSurrogate(line[^1]))
                    {
                        // 連同前一個字移到下一行
                        lines.Add(line[..^1]);
                        line = line[^1..];
                    }
                    else
                    {
                        lines.Add(space > 0 ? line[..space] : line.TrimEnd());
                        line = space > 0 ? line[(space + 1)..] : "";
                    }
                }

                line = line.Length == 0 && element == " " && lines.Count > 0 ? "" : line + element;
            }

            return [.. lines, line];
        }

        public void Dispose()
        {
            foreach (var item in _fonts.Values.Cast<IDisposable>().Concat(_main.Values).Concat(_others.Values).Concat(_subsets.Values).Distinct())
            {
                item.Dispose();
            }

            _paint.Dispose();
        }

        private static string Clean(string text) => string.Concat(text.Select(character => char.IsControl(character) ? ' ' : character));

        private static SKTypeface Load(string[] families, SKFontStyle style)
        {
            foreach (var family in families)
            {
                var typeface = SKFontManager.Default.MatchFamily(family, style);
                if (typeface is not null)
                {
                    return typeface;
                }
            }

            return SKFontManager.Default.MatchCharacter(null, style, ["zh-Hant"], '會') ?? SKTypeface.Default;
        }

        private SKFont Font(SKTypeface typeface, float size)
        {
            if (!_fonts.TryGetValue((typeface, size), out var font))
            {
                _fonts[(typeface, size)] = font = new SKFont(typeface, size) { Subpixel = true };
            }

            return font;
        }

        /// <summary>把文字拆成使用同一種字型的片段。</summary>
        private List<(SKTypeface Typeface, string Text)> Runs(string text, bool isBold)
        {
            var main = _main[isBold];
            if (Font(main, MaxFontSize).ContainsGlyphs(text))
            {
                return [(main, text)];
            }

            var runs = new List<(SKTypeface Typeface, string Text)>();
            foreach (var rune in text.EnumerateRunes())
            {
                var typeface = Font(main, MaxFontSize).ContainsGlyph(rune.Value) ? main : Other(rune, isBold);
                if (runs.Count > 0 && ReferenceEquals(runs[^1].Typeface, typeface))
                {
                    runs[^1] = (typeface, runs[^1].Text + rune);
                }
                else
                {
                    runs.Add((typeface, rune.ToString()));
                }
            }

            return runs;
        }

        private SKTypeface Other(Rune rune, bool isBold)
        {
            if (!_others.TryGetValue((rune.Value, isBold), out var typeface))
            {
                var main = _main[isBold];
                typeface = SKFontManager.Default.MatchCharacter(main.FamilyName, main.FontStyle, ["zh-Hant"], rune.Value) ?? main;

                // 同一種字型只保留一份，連續的文字才能一起輸出
                typeface = _others.Values.FirstOrDefault(other => other.FamilyName == typeface.FamilyName && other.FontWeight == typeface.FontWeight) ?? typeface;
                _others[(rune.Value, isBold)] = typeface;
            }

            return typeface;
        }
    }
}
