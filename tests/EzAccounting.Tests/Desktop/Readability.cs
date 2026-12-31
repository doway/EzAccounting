using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace EzAccounting.Tests.Desktop;

/// <summary>檢查畫面上的文字看不看得清楚：對比要符合 WCAG AA，深色外觀不可使用純白的文字。</summary>
internal static class Readability
{
    private const double MinimumContrast = 4.5;

    public static void AssertReadable(Window window, string name)
    {
        var violations = Violations(window);
        Assert.True(violations.Count == 0, $"{name}（{window.ActualThemeVariant}）看不清楚：\n{string.Join('\n', violations)}");
    }

    public static double Contrast(Color left, Color right)
    {
        var (a, b) = (Luminance(left), Luminance(right));
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static List<string> Violations(Window window)
    {
        using var frame = window.CaptureRenderedFrame()!;
        var violations = new List<string>();
        foreach (var (control, text, brush) in Texts(window))
        {
            // 停用的控制項不在 WCAG 的範圍內
            if (!control.IsEffectivelyVisible || !control.IsEffectivelyEnabled || string.IsNullOrWhiteSpace(text)
                || brush is not ISolidColorBrush solid || control.GetTransformedBounds() is not { } bounds)
            {
                continue;
            }

            var area = PixelRect.FromRect(bounds.Bounds.TransformToAABB(bounds.Transform).Intersect(bounds.Clip), frame.PixelSize.Width / window.ClientSize.Width);
            area = area.Intersect(new PixelRect(frame.PixelSize));
            if (area.Width < 4 || area.Height < 4)
            {
                continue;
            }

            // 文字只佔少數像素，範圍內最多的顏色就是底色
            var background = MostCommon(frame, area);
            var opacity = control.GetSelfAndVisualAncestors().Aggregate(solid.Opacity * solid.Color.A / 255, (value, visual) => value * visual.Opacity);
            var foreground = Blend(solid.Color, background, opacity);
            var contrast = Contrast(foreground, background);
            if (contrast < MinimumContrast)
            {
                violations.Add($"「{text}」{control.Name} {foreground} 在 {background} 上的對比是 {contrast:0.00}");
            }
            else if (window.ActualThemeVariant == ThemeVariant.Dark && foreground == Colors.White)
            {
                violations.Add($"「{text}」{control.Name} 是純白的文字");
            }
        }

        return [.. violations.Distinct()];
    }

    private static IEnumerable<(Control Control, string? Text, IBrush? Brush)> Texts(Window window) =>
        window.GetVisualDescendants().Select(visual => visual switch
        {
            TextBlock block => (block, block.Text, block.Foreground),
            TextPresenter presenter => ((Control)presenter, presenter.Text, presenter.Foreground),
            _ => default,
        }).Where(item => item.Item1 is not null);

    private static Color MostCommon(Bitmap frame, PixelRect area)
    {
        var pixels = new int[area.Width * area.Height];
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            frame.CopyPixels(area, handle.AddrOfPinnedObject(), pixels.Length * sizeof(int), area.Width * sizeof(int));
        }
        finally
        {
            handle.Free();
        }

        var pixel = pixels.CountBy(value => value).MaxBy(group => group.Value).Key;
        var (first, green, third) = ((byte)pixel, (byte)(pixel >> 8), (byte)(pixel >> 16));
        return frame.Format == Avalonia.Platform.PixelFormats.Rgba8888 ? Color.FromRgb(first, green, third) : Color.FromRgb(third, green, first);
    }

    private static Color Blend(Color foreground, Color background, double opacity)
    {
        return Color.FromRgb(Mix(foreground.R, background.R), Mix(foreground.G, background.G), Mix(foreground.B, background.B));

        byte Mix(byte front, byte back) => (byte)Math.Round((front * opacity) + (back * (1 - opacity)));
    }

    private static double Luminance(Color color)
    {
        return (0.2126 * Linear(color.R)) + (0.7152 * Linear(color.G)) + (0.0722 * Linear(color.B));

        static double Linear(byte value) => value / 255.0 is var part && part <= 0.04045 ? part / 12.92 : Math.Pow((part + 0.055) / 1.055, 2.4);
    }
}
