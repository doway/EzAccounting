using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using EzAccounting.Application;
using EzAccounting.Data;
using EzAccounting.Desktop;
using EzAccounting.Tests.Data;

namespace EzAccounting.Tests.Desktop;

/// <summary>開啟使用真正資料庫的主視窗，並像使用者一樣點選與輸入。</summary>
/// <param name="now">固定的現在時間，台灣時間。</param>
public abstract class WindowTest(string now) : IDisposable
{
    private readonly TestDirectory _directory = new();
    private readonly TestClock _clock = new(now);

    protected virtual string DataDirectory => _directory.Path;

    /// <summary>改變現在時間，台灣時間。</summary>
    protected string Now
    {
        set => _clock.Now = new TestClock(value).Now;
    }

    protected FakeReminderScheduler Scheduler { get; } = new();

    /// <summary>不經過畫面直接操作同一個資料庫，用來準備資料與檢查結果。</summary>
    protected Workspace OpenWorkspace() => new(new DatabaseInitializer(DataDirectory).Initialize().DatabasePath, _clock);

    public void Dispose()
    {
        _directory.Dispose();
        GC.SuppressFinalize(this);
    }

    protected static void AssertFits(Window window, string page)
    {
        var controls = window.GetVisualDescendants().OfType<Control>().Where(control =>
            control.IsEffectivelyVisible && control is Button or TextBox or ComboBox or CalendarDatePicker && control.Bounds.Width > 0
            && control.FindAncestorOfType<Avalonia.Controls.Primitives.ScrollBar>() is null);
        foreach (var control in controls)
        {
            var right = control.TranslatePoint(new Point(control.Bounds.Width, 0), window)!.Value.X;
            Assert.True(right <= window.Width + 0.5, $"{page}：{control.GetType().Name} {control.Name} 超出右邊 {right}");
        }

        // 金額被截斷會讓人看錯數字：文字需要的寬度不可大於實際分到的寬度
        foreach (var text in window.GetVisualDescendants().OfType<TextBlock>().Where(text =>
            text.IsEffectivelyVisible && text.Text is { Length: > 0 } value && char.IsAsciiDigit(value[^1])))
        {
            var ancestors = text.GetVisualAncestors().OfType<Control>().Where(control => control.Bounds.Width > 0);
            Assert.All(ancestors, ancestor =>
                Assert.True(text.TranslatePoint(new Point(text.Bounds.Width, 0), ancestor)!.Value.X <= ancestor.Bounds.Width + 0.5, $"{page}：{text.Text} 被截斷"));
        }
    }

    /// <summary>檢查文字在淺色與深色外觀都看得清楚；測試已經指定外觀時只檢查那一種。設定環境變數時把畫面存成圖片，供人工檢查版面。</summary>
    protected static void Snapshot(Window window, string name)
    {
        var requested = window.RequestedThemeVariant;
        ThemeVariant[] themes = requested is null || requested == ThemeVariant.Default ? [ThemeVariant.Light, ThemeVariant.Dark] : [requested];
        foreach (var theme in themes)
        {
            window.RequestedThemeVariant = theme;
            Settle(window);
            if (Environment.GetEnvironmentVariable("EZACCOUNTING_SNAPSHOT_DIR") is { Length: > 0 } directory)
            {
                Directory.CreateDirectory(directory);
                var suffix = themes.Length > 1 && theme == ThemeVariant.Dark ? "（深色）" : "";
                window.CaptureRenderedFrame()!.Save(Path.Combine(directory, $"{name}{suffix}.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            }

            Readability.AssertReadable(window, name);
        }

        window.RequestedThemeVariant = requested;
        Settle(window);
    }

    /// <summary>開啟程式並停在傳票頁；停在第一頁時用 <paramref name="startOnHome"/>。</summary>
    /// <param name="isTestData">false 時和正式資料一樣會安排提醒，但仍使用測試用的資料夾。</param>
    /// <param name="company">預設是還沒有統一編號、2026-01-15 開始記帳的公司。</param>
    protected async Task<MainWindow> OpenAsync(
        bool setUp = true, decimal capital = 0, CompanyProfile? company = null, bool startOnHome = false, bool isTestData = true,
        HostSystem host = HostSystem.Mac)
    {
        if (setUp)
        {
            var ready = new DatabaseInitializer(DataDirectory).Initialize();
            new Ledger(ready.DatabasePath, _clock).Company.SetUp(company ?? new CompanyProfile("測試有限公司", new DateOnly(2026, 1, 15)), capital);
        }

        var service = new StartupService(
            new DataLocation(DataDirectory, isTestData), directory => new DatabaseInitializer(directory).Initialize(), _clock, host);
        var window = new MainWindow { DataContext = new MainWindowViewModel(service, Scheduler) };
        window.Show();
        await MainWindowTests.WaitUntilStarted(window);
        if (!startOnHome && ((MainWindowViewModel)window.DataContext).Content is ShellViewModel shell)
        {
            shell.SelectedPage = shell.Pages.OfType<VouchersViewModel>().Single();
        }

        Settle(window);
        return window;
    }

    protected static ShellViewModel Shell(MainWindow window) => (ShellViewModel)((MainWindowViewModel)window.DataContext!).Content!;

    protected static T Page<T>(MainWindow window)
        where T : PageViewModel => (T)Shell(window).SelectedPage;

    protected static AccountItem Account(VouchersViewModel vouchers, string code) => vouchers.Editor!.ToChoices.Single(item => item.Code == code);

    protected static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    protected static T Find<T>(Window window, string name, bool mustBeVisible = true)
        where T : Control =>
        window.GetVisualDescendants().OfType<T>().First(control => control.Name == name && (!mustBeVisible || control.IsEffectivelyVisible));

    protected static T Find<TParent, T>(Window window, string name)
        where TParent : Control
        where T : Control =>
        window.GetVisualDescendants().OfType<TParent>().Single().GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

    protected static void Type(Window window, string name, string text)
    {
        var box = Find<TextBox>(window, name);
        box.Focus();
        box.SelectAll();
        window.KeyTextInput(text);
        Settle(window);
        Assert.Equal(text, box.Text);
    }

    protected static void Choose(Window window, string name, string display)
    {
        var box = Find<ComboBox>(window, name);
        box.SelectedItem = box.ItemsSource!.Cast<AccountItem>().Single(item => item.Display == display);
        Settle(window);
    }

    protected static void Click(Window window, string name) => Click(window, Find<Button>(window, name));

    protected static void Click(Window window, Button button)
    {
        button.BringIntoView();
        Settle(window);
        var center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        Settle(window);
    }
}
