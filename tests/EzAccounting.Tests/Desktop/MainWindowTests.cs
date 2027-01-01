using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using EzAccounting.Application;
using EzAccounting.Data;
using EzAccounting.Desktop;

namespace EzAccounting.Tests.Desktop;

public sealed class MainWindowTests : IDisposable
{
    // 比實際可能遇到的更長，確認換行後仍放得下
    private const string LongDirectory = "/Users/使用者名稱/Library/Mobile Documents/很長的資料夾名稱 一人公司帳務資料/EzAccounting 測試用的資料位置";

    private readonly TestDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    [AvaloniaFact]
    public void 預設與最小尺寸符合規格()
    {
        var window = new MainWindow();

        Assert.Equal((1080, 720), (window.Width, window.Height));
        Assert.Equal((720, 480), (window.MinWidth, window.MinHeight));
        Assert.Equal("EzAccounting", window.Title);
    }

    [AvaloniaFact]
    public async Task 啟動完成前顯示準備中而完成後進入設定引導()
    {
        using var gate = new ManualResetEventSlim();
        var service = new StartupService(new DataLocation(_directory.Path, IsCustom: false), directory =>
        {
            gate.Wait(TimeSpan.FromSeconds(30));
            return new DatabaseInitializer(directory).Initialize();
        });
        var window = Show(service);

        Assert.True(Find<StackPanel>(window, "LoadingView").IsVisible);

        gate.Set();
        await WaitUntilStarted(window);

        Assert.False(Find<ScrollViewer>(window, "Scroller").IsVisible);
        Assert.IsType<SetupViewModel>(Find<ContentControl>(window, "MainContent").Content);
    }

    [AvaloniaFact]
    public async Task 啟動失敗時也標示自訂的資料位置()
    {
        var window = Show(new StartupService(
            DataLocation.Resolve(_directory.Path), _ => throw new DatabaseStartupException(DatabaseStartupError.Busy, "測試")));
        await WaitUntilStarted(window);

        var notice = Find<SelectableTextBlock>(window, "CustomLocationText");
        Assert.True(notice.IsVisible);
        Assert.Contains(DataLocation.EnvironmentVariable, notice.Text);
        Assert.Equal(_directory.Path, Find<SelectableTextBlock>(window, "DataDirectoryText").Text);
    }

    [AvaloniaFact]
    public async Task 失敗時顯示原因並可重試()
    {
        var attempts = 0;
        var service = new StartupService(new DataLocation(_directory.Path, IsCustom: false), directory =>
            ++attempts == 1
                ? throw new DatabaseStartupException(DatabaseStartupError.Busy, "測試")
                : new DatabaseInitializer(directory).Initialize());
        var window = Show(service);
        await WaitUntilStarted(window);

        Assert.True(Find<StackPanel>(window, "FailedView").IsVisible);
        Assert.Equal(StartupService.Describe(DatabaseStartupError.Busy).Title, Find<SelectableTextBlock>(window, "FailureTitle").Text);
        Assert.Equal(["重試", "開啟資料夾"], VisibleButtons(window));

        Click(window, Find<Button>(window, "RetryButton"));
        await WaitUntilStarted(window);

        Assert.Equal(2, attempts);
        Assert.IsType<SetupViewModel>(Find<ContentControl>(window, "MainContent").Content);
    }

    [AvaloniaFact]
    public async Task 最小尺寸下每一種失敗畫面都完整顯示()
    {
        var failures = Enum.GetValues<DatabaseStartupError>().Select(error =>
            new StartupService(DataLocation.Resolve(LongDirectory), _ => throw new DatabaseStartupException(error, "detail")));

        foreach (var service in failures)
        {
            var window = Show(service);
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            await WaitUntilStarted(window);

            var scroller = Find<ScrollViewer>(window, "Scroller");
            Assert.Equal(window.MinHeight, scroller.Viewport.Height);
            Assert.True(
                scroller.Extent.Height <= scroller.Viewport.Height && scroller.Extent.Width <= scroller.Viewport.Width,
                $"內容 {scroller.Extent} 超出 {scroller.Viewport}：{Find<SelectableTextBlock>(window, "FailureTitle").Text}");
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task 開啟不存在的資料夾時顯示訊息()
    {
        var window = Show(new StartupService(DataLocation.Resolve(_directory.File("不存在")), _ => throw new DatabaseStartupException(DatabaseStartupError.AccessDenied, "測試")));
        await WaitUntilStarted(window);

        Click(window, Find<Button>(window, "OpenFolderButton"));

        Assert.True(Find<TextBlock>(window, "FolderMessageText").IsVisible);
    }

    [AvaloniaFact]
    public async Task 切換深淺色時不必重開就改變()
    {
        var window = Show(new StartupService(DataLocation.Resolve(_directory.Path), HostSystem.Mac));
        await WaitUntilStarted(window);
        var app = Avalonia.Application.Current!;
        try
        {
            app.RequestedThemeVariant = ThemeVariant.Light;
            var light = AverageBrightness(window);
            app.RequestedThemeVariant = ThemeVariant.Dark;
            var dark = AverageBrightness(window);

            Assert.True(light > 200, $"淺色外觀的平均亮度為 {light}");
            Assert.True(dark < 70, $"深色外觀的平均亮度為 {dark}");
        }
        finally
        {
            app.RequestedThemeVariant = ThemeVariant.Default;
        }
    }

    [AvaloniaFact]
    public void 文字框右鍵選單是中文()
    {
        Assert.True(Avalonia.Application.Current!.TryGetResource("StringTextFlyoutCutText", ThemeVariant.Default, out var cut));
        Assert.True(Avalonia.Application.Current.TryGetResource("StringTextFlyoutCopyText", ThemeVariant.Default, out var copy));
        Assert.True(Avalonia.Application.Current.TryGetResource("StringTextFlyoutPasteText", ThemeVariant.Default, out var paste));

        // 兩種系統的用詞不同：macOS 是「拷貝」，Windows 是「複製」
        Assert.Equal(["剪下", OperatingSystem.IsWindows() ? "複製" : "拷貝", "貼上"], new[] { cut, copy, paste });
    }

    private static MainWindow Show(StartupService service)
    {
        var window = new MainWindow { DataContext = new MainWindowViewModel(service, new FakeReminderScheduler()) };
        window.Show();
        return window;
    }

    internal static async Task WaitUntilStarted(MainWindow window)
    {
        var viewModel = (MainWindowViewModel)window.DataContext!;
        var deadline = TimeProvider.System.GetTimestamp();
        while (viewModel.Result is null)
        {
            Assert.True(TimeProvider.System.GetElapsedTime(deadline) < TimeSpan.FromSeconds(30), "啟動逾時");
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static T Find<T>(MainWindow window, string name)
        where T : Control =>
        window.GetVisualDescendants().OfType<T>().FirstOrDefault(control => control.Name == name) ?? window.FindControl<T>(name) ?? throw new InvalidOperationException($"找不到 {name}");

    private static IEnumerable<string?> VisibleButtons(MainWindow window) =>
        window.GetVisualDescendants().OfType<Button>()
            .Where(button => button.IsEffectivelyVisible && button.Name is not null && button.Name.EndsWith("Button", StringComparison.Ordinal))
            .Select(button => button.Content as string);

    private static void Click(MainWindow window, Button button)
    {
        var center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static double AverageBrightness(MainWindow window)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame()!;
        using var buffer = frame.Lock();
        var bytes = new byte[buffer.RowBytes * buffer.Size.Height];
        System.Runtime.InteropServices.Marshal.Copy(buffer.Address, bytes, 0, bytes.Length);

        // 每 4 個位元組是一個像素，最後一個是透明度
        return bytes.Where((_, index) => index % 4 != 3).Average(value => (double)value);
    }
}
