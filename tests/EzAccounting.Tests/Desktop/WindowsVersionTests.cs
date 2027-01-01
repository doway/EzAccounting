using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using EzAccounting.Application;
using EzAccounting.Desktop;
using EzAccounting.Tests.Rules;

namespace EzAccounting.Tests.Desktop;

/// <summary>Windows 版和 macOS 版不同的地方。多數可以在兩種系統測試。</summary>
public sealed class WindowsVersionTests() : WindowTest("2026-11-05 10:00")
{
    /// <summary>可以輸入中文的欄位，以繫結的名稱表示。其他欄位都要標示為 plain。</summary>
    private static readonly string[] TextFields =
        ["Name", "Representative", "Address", "FilerName", "EditName", "NewName", "Description", "Source", "CounterpartName", "RateSource"];

    /// <summary>注音的中文模式會把數字鍵變成注音符號，漏掉任何一個欄位都會輸入不進去。</summary>
    [Fact]
    public void 每個輸入框都已標示是否使用輸入法()
    {
        var boxes = RepositoryFiles.Sources("Desktop", "*.axaml").SelectMany(path => XDocument.Load(path).Descendants().Where(element => element.Name.LocalName == "TextBox")
            .Select(element => (File: Path.GetFileName(path), Text: (string?)element.Attribute("Text") ?? "", IsPlain: IsPlain(element)))).ToList();

        Assert.InRange(boxes.Count, 30, 100);
        Assert.All(boxes, box => Assert.True(
            box.IsPlain != TextFields.Any(name => box.Text == $"{{Binding {name}}}"),
            $"{box.File} 的 {box.Text}：只有數字、英文或密碼時加上 Classes=\"plain\"，可以輸入中文時加進 TextFields"));

        static bool IsPlain(XElement element) =>
            ((string?)element.Attribute("Classes"))?.Split(' ').Contains("plain") == true || element.Attribute("Classes.plain") is not null;
    }

    [AvaloniaFact]
    public void 只有數字與英文的欄位在Windows不使用輸入法()
    {
        var (number, text, date) = (new TextBox { Classes = { "plain" } }, new TextBox(), new CalendarDatePicker());
        var window = new Window { Content = new StackPanel { Children = { number, text, date } } };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(!OperatingSystem.IsWindows(), InputMethod.GetIsInputMethodEnabled(number));
        Assert.Equal(!OperatingSystem.IsWindows(), InputMethod.GetIsInputMethodEnabled(date.GetVisualDescendants().OfType<TextBox>().Single()));
        Assert.True(InputMethod.GetIsInputMethodEnabled(text));
    }

    [AvaloniaFact]
    public void 右鍵選單用系統習慣的文字()
    {
        Assert.True(Avalonia.Application.Current!.TryGetResource("StringTextFlyoutCopyText", ThemeVariant.Light, out var text));
        Assert.Equal(OperatingSystem.IsWindows() ? "複製" : "拷貝", text);
    }

    /// <summary>收據等憑證的號碼可以有中文，發票號碼不行。</summary>
    [AvaloniaFact]
    public async Task 憑證號碼依種類決定是否使用輸入法()
    {
        var window = await OpenAsync();
        var shell = Shell(window);
        var documents = shell.Pages.OfType<DocumentsViewModel>().Single();
        shell.SelectedPage = documents;
        documents.NewCommand.Execute(null);
        foreach (var type in DocumentEditorViewModel.Types)
        {
            documents.Editor!.SelectedType = type;
            Settle(window);
            Assert.Equal(type.Code is not ("receipt" or "foreign_service"), Find<TextBox>(window, "NumberBox").Classes.Contains("plain"));
        }
    }

    [AvaloniaTheory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public async Task 最小的視窗也有關於的入口(string theme)
    {
        var window = await OpenAsync(startOnHome: true, host: HostSystem.Windows);
        window.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
        Settle(window);
        Snapshot(window, $"Windows {theme}");

        foreach (var name in new[] { "ManualLink", "VideoLink", "AboutLink" })
        {
            var bounds = Find<HyperlinkButton>(window, name).GetTransformedBounds()!.Value;
            Assert.True(bounds.Clip.Contains(bounds.Bounds.TransformToAABB(bounds.Transform)), $"{name} 沒有完整顯示");
        }

        var scroll = Find<ListBox>(window, "PageList").GetVisualDescendants().OfType<ScrollViewer>().First();
        Assert.True(scroll.Extent.Height <= scroll.Viewport.Height + 0.5, $"頁面清單需要 {scroll.Extent.Height}，只有 {scroll.Viewport.Height}");

        Click(window, Find<HyperlinkButton>(window, "AboutLink"));
        Assert.IsType<AboutWindow>(Assert.Single(window.OwnedWindows));
    }

    [AvaloniaTheory]
    [InlineData(HostSystem.Mac, "https://www.youtube.com/watch?v=O2FMokQhqU4")]
    [InlineData(HostSystem.Windows, "https://www.youtube.com/watch?v=6Z5QsY2J8ao")]
    public async Task 教學影片依系統開啟對應的版本(HostSystem host, string address)
    {
        var setup = await OpenAsync(setUp: false, host: host);
        Assert.IsType<SetupViewModel>(((MainWindowViewModel)setup.DataContext!).Content);
        Assert.Equal(address, Find<HyperlinkButton>(setup, "VideoLink").NavigateUri!.AbsoluteUri);
        setup.Close();

        var window = await OpenAsync(host: host);
        Assert.Equal(address, Find<HyperlinkButton>(window, "VideoLink").NavigateUri!.AbsoluteUri);
    }

    [AvaloniaFact]
    public async Task macOS從選單列開啟關於所以主畫面沒有入口()
    {
        var window = await OpenAsync();

        Assert.False(Find<HyperlinkButton>(window, "AboutLink", mustBeVisible: false).IsVisible);
    }

    [AvaloniaFact]
    public async Task 說明沒有系統通知而且不提到Mac()
    {
        Scheduler.Access = ReminderAccess.Unavailable;
        var window = await OpenAsync(startOnHome: true, isTestData: false, host: HostSystem.Windows);
        var status = Find<TextBlock>(window, "ReminderStatus").Text!;
        Assert.Contains("沒有系統通知", status);
        Assert.Contains("查看期限", status);

        var shell = Shell(window);
        foreach (var page in shell.Pages)
        {
            shell.SelectedPage = page;
            Settle(window);
            Assert.DoesNotContain(
                window.GetVisualDescendants().OfType<TextBlock>().Where(text => text.IsEffectivelyVisible).Select(text => text.Text ?? ""),
                text => text.Contains("Mac", StringComparison.Ordinal) || text.Contains("iCloud", StringComparison.Ordinal) || text.Contains(".app", StringComparison.Ordinal));
        }

        Snapshot(window, "Windows 公司");
    }

    [AvaloniaFact]
    public async Task 再次開啟時還原縮小的視窗()
    {
        var window = await OpenAsync();
        window.WindowState = WindowState.Minimized;

        window.BringToFront();

        Assert.Equal(WindowState.Normal, window.WindowState);
    }

    [Fact]
    public async Task 同一份資料只開啟一份()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "macOS 由系統處理");
        var opened = new SemaphoreSlim(0);
        using (var first = SingleInstance.Start(DataDirectory))
        {
            // 視窗準備好之前就再次開啟，通知不可遺失；路徑的寫法不同也是同一份
            Assert.NotNull(first);
            Assert.Null(SingleInstance.Start(DataDirectory.ToUpperInvariant() + Path.DirectorySeparatorChar));
            first.OnOpenedAgain(() => opened.Release());
            Assert.True(await opened.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

            Assert.Null(SingleInstance.Start(DataDirectory));
            Assert.True(await opened.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

            using var other = SingleInstance.Start(Path.Combine(DataDirectory, "另一份"));
            Assert.NotNull(other);
        }

        using var again = SingleInstance.Start(DataDirectory);
        Assert.NotNull(again);
    }
}
