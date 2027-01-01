using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using EzAccounting.Desktop;

namespace EzAccounting.Tests.Desktop;

public sealed class AboutWindowTests : IDisposable
{
    private readonly TestDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    [AvaloniaFact]
    public void 內容包含版號版權授權與作者()
    {
        var window = Show();

        Assert.NotNull(window.FindControl<Image>("AppIcon")!.Source);
        Assert.Equal($"版本 {DataInfo.AppVersion}", window.FindControl<TextBlock>("VersionText")!.Text);
        Assert.Contains("多維科技有限公司", Text(window, "CopyrightText"));
        Assert.Contains("GPL-3.0", Text(window, "LicenseText"));
        Assert.Contains("不提供任何擔保", Text(window, "WarrantyText"));
        Assert.Contains("多維科技", Text(window, "AuthorText"));
        Assert.Equal("https://www.doway.com.tw/zh-tw/", window.FindControl<HyperlinkButton>("WebsiteLink")!.NavigateUri!.AbsoluteUri);
        Assert.Equal("https://github.com/doway/EzAccounting", window.FindControl<HyperlinkButton>("SourceLink")!.NavigateUri!.AbsoluteUri);
    }

    [AvaloniaFact]
    public void 標誌連到官網而且聲明不在授權範圍內()
    {
        var window = Show();
        var logo = window.FindControl<HyperlinkButton>("LogoLink")!;

        Assert.Equal("https://www.doway.com.tw/zh-tw/", logo.NavigateUri!.AbsoluteUri);
        Assert.Contains("DOWAY", AutomationProperties.GetName(logo));

        // 不可改變標誌的比例
        var image = window.FindControl<Image>("LogoImage")!;
        Assert.Equal(image.Source!.Size.AspectRatio, image.Bounds.Size.AspectRatio, 0.05);

        // DOWAY 還沒有註冊商標
        Assert.Contains("不在 GPL-3.0 的授權範圍內", Text(window, "LogoNoticeText"));
        Assert.DoesNotContain("商標", Text(window, "LogoNoticeText"));
    }

    [AvaloniaFact]
    public void 其他產品都有連結()
    {
        var links = Show().FindControl<Grid>("Products")!.Children.OfType<HyperlinkButton>();

        Assert.Equal(
            [
                ("戰股策", "https://www.stockwar.com.tw/"),
                ("PageSnap 拍頁", "https://www.pagesnap.biz/zh-tw/"),
                ("PageHello 頁問", "https://www.pagehello.biz/zh-tw"),
                ("TracePixels", "https://github.com/flight-tom/TracePixels"),
            ],
            links.Select(link => ((string)link.Content!, link.NavigateUri!.AbsoluteUri)));
    }

    [AvaloniaFact]
    public void 有操作手冊與教學影片的連結()
    {
        var links = Show().GetVisualDescendants().OfType<HelpLinks>().Single().Children.OfType<HyperlinkButton>();

        Assert.Equal(
            [
                ("操作手冊", "https://github.com/doway/EzAccounting/blob/main/docs/manual/README.md"),
                ("教學影片", OperatingSystem.IsWindows() ? "https://www.youtube.com/watch?v=6Z5QsY2J8ao" : "https://www.youtube.com/watch?v=O2FMokQhqU4"),
            ],
            links.Select(link => ((string)link.Content!, link.NavigateUri!.AbsoluteUri)));
    }

    [AvaloniaFact]
    public void 標誌與每個連結都按得到()
    {
        var window = Show();
        var links = window.GetVisualDescendants().OfType<HyperlinkButton>().ToList();
        Assert.Equal(9, links.Count);

        foreach (var link in links)
        {
            var clicked = false;
            link.Click += (_, _) => clicked = true;
            var center = link.TranslatePoint(new Point(link.Bounds.Width / 2, link.Bounds.Height / 2), window)!.Value;

            window.MouseMove(center);
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);

            Assert.True(clicked, $"{link.NavigateUri} 按不到");
        }
    }

    [AvaloniaTheory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void 深色與淺色外觀都完整顯示(string theme)
    {
        var window = Show();
        window.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        window.FindControl<SelectableTextBlock>("MessageText")!.Text = "無法開啟授權檔，請到「原始碼」頁面查看。";
        Dispatcher.UIThread.RunJobs();

        using var frame = window.CaptureRenderedFrame()!;
        if (Environment.GetEnvironmentVariable("EZACCOUNTING_SNAPSHOT_DIR") is { Length: > 0 } directory)
        {
            frame.Save(Path.Combine(directory, $"關於 {theme}.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }

        Readability.AssertReadable(window, "關於");
        foreach (var link in window.GetVisualDescendants().OfType<HyperlinkButton>())
        {
            link.IsVisited = true;
        }

        Dispatcher.UIThread.RunJobs();
        Readability.AssertReadable(window, "關於，連結都按過");

        // 最小的 MacBook 螢幕扣掉選單列與 Dock 後仍放得下
        Assert.InRange(window.ClientSize.Height, 300, 680);
        Assert.All(
            window.GetVisualDescendants().OfType<Control>().Where(control => control.IsEffectivelyVisible && control is TextBlock or Button),
            control =>
            {
                var bounds = control.GetTransformedBounds()!.Value;
                Assert.True(bounds.Bounds.Width <= bounds.Clip.Width + 1 && bounds.Bounds.Height <= bounds.Clip.Height + 1, $"{control.Name} 沒有完整顯示");
            });
    }

    [AvaloniaFact]
    public void 重複開啟時只有一個而且關閉前不能操作主視窗()
    {
        var owner = new Window();
        owner.Show();

        AboutWindow.Open(owner);
        AboutWindow.Open(owner);

        var about = Assert.IsType<AboutWindow>(Assert.Single(owner.OwnedWindows));
        Assert.True(about.IsDialog);

        about.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(owner.OwnedWindows);

        AboutWindow.Open(owner);
        Assert.Single(owner.OwnedWindows).FindControl<Button>("CloseButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Empty(owner.OwnedWindows);
    }

    [AvaloniaTheory]
    [InlineData("LicenseButton")]
    [InlineData("ThirdPartyButton")]
    public void 沒有授權檔時說明去哪裡看(string button)
    {
        var window = Show();
        Assert.False(window.FindControl<SelectableTextBlock>("MessageText")!.IsVisible);

        window.FindControl<Button>(button)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        Assert.True(window.FindControl<SelectableTextBlock>("MessageText")!.IsVisible);
        Assert.Contains("原始碼", Text(window, "MessageText"));
    }

    [AvaloniaFact]
    public void 選單第一項是關於()
    {
        var items = NativeMenu.GetMenu(Avalonia.Application.Current!)!.Items.OfType<NativeMenuItem>().Where(item => item is not NativeMenuItemSeparator);

        Assert.Equal(["關於 EzAccounting", "外觀", "隱藏 EzAccounting", "結束 EzAccounting"], items.Select(item => item.Header));
    }

    private static string Text(Window window, string name) => window.FindControl<SelectableTextBlock>(name)!.Text!;

    private AboutWindow Show()
    {
        var window = new AboutWindow { NoticeDirectory = _directory.Path };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }
}
