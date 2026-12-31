using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using EzAccounting.Application;
using EzAccounting.Data;
using EzAccounting.Desktop;

namespace EzAccounting.Tests.Desktop;

/// <summary>切換淺色、深色與跟隨系統。</summary>
public sealed class AppearanceTests : WindowTest, IDisposable
{
    public AppearanceTests()
        : base("2026-03-10 09:00")
    {
    }

    private static Avalonia.Application App => Avalonia.Application.Current!;

    private AppearanceSettings Saved => new(DataLocation.Resolve(DataDirectory));

    void IDisposable.Dispose()
    {
        // 所有測試共用同一個程式
        App.RequestedThemeVariant = ThemeVariant.Default;
        Dispose();
    }

    [AvaloniaFact]
    public async Task 在公司頁切換時立即套用到所有視窗並記住()
    {
        var window = await OpenAsync();
        ShowCompany(window);
        AboutWindow.Open(window);
        var about = Assert.Single(window.OwnedWindows);
        Assert.True(Find<RadioButton>(window, "SystemAppearance").IsChecked);
        Assert.Equal(ThemeVariant.Default, App.RequestedThemeVariant);
        about.Close();

        Click(window, Find<RadioButton>(window, "DarkAppearance"));
        AboutWindow.Open(window);
        about = Assert.Single(window.OwnedWindows);
        Assert.Equal([ThemeVariant.Dark, ThemeVariant.Dark], new[] { window.ActualThemeVariant, about.ActualThemeVariant });
        Assert.Equal(Appearance.Dark, Saved.Load());

        // 視窗開著時也要跟著改變
        ((MainWindowViewModel)window.DataContext!).Appearance.IsLight = true;
        Settle(window);
        Assert.Equal([ThemeVariant.Light, ThemeVariant.Light], new[] { window.ActualThemeVariant, about.ActualThemeVariant });
        Assert.True(Find<RadioButton>(window, "LightAppearance").IsChecked);
        Assert.False(Find<RadioButton>(window, "DarkAppearance").IsChecked);
        about.Close();

        Click(window, Find<RadioButton>(window, "SystemAppearance"));
        Assert.Equal(ThemeVariant.Default, App.RequestedThemeVariant);
        Assert.Equal(Appearance.System, Saved.Load());
    }

    [AvaloniaTheory]
    [InlineData(Appearance.Light)]
    [InlineData(Appearance.Dark)]
    public void 視窗出現前就套用上次的選擇(Appearance appearance)
    {
        Saved.Save(appearance);
        var service = new StartupService(DataLocation.Resolve(DataDirectory), _ => throw new DatabaseStartupException(DatabaseStartupError.Busy, "測試"));

        var viewModel = new MainWindowViewModel(service, Scheduler);

        var expected = appearance == Appearance.Dark ? ThemeVariant.Dark : ThemeVariant.Light;
        Assert.Equal(expected, App.RequestedThemeVariant);

        // 建立視窗後的第一個畫面，資料庫還沒準備好
        var window = new MainWindow { DataContext = viewModel };
        Assert.Equal(expected, window.ActualThemeVariant);
    }

    [AvaloniaFact]
    public async Task 可以只用鍵盤切換而且有名稱()
    {
        var window = await OpenAsync();
        ShowCompany(window);
        foreach (var (name, text, expected) in new[]
        {
            ("DarkAppearance", "深色", Appearance.Dark), ("LightAppearance", "淺色", Appearance.Light), ("SystemAppearance", "跟隨系統", Appearance.System),
        })
        {
            var option = Find<RadioButton>(window, name);
            Assert.Equal(text, Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(option).GetName());
            Assert.True(option.Focus(NavigationMethod.Tab));
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Settle(window);
            Assert.Equal(expected, Saved.Load());
        }
    }

    [AvaloniaFact]
    public async Task 無法記住時仍然套用並說明()
    {
        var window = await OpenAsync();
        ShowCompany(window);

        // 同名的資料夾會讓檔案寫不進去
        Directory.CreateDirectory(Path.Combine(DataDirectory, "appearance.json", "占用"));
        Click(window, Find<RadioButton>(window, "DarkAppearance"));

        Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
        Assert.Contains("沒有記住", Find<SelectableTextBlock>(window, "AppearanceMessage").Text);
        Snapshot(window, "公司 外觀沒有記住");
    }

    [AvaloniaFact]
    public void 選單列有三種外觀()
    {
        var menu = NativeMenu.GetMenu(App)!.Items.OfType<NativeMenuItem>().Single(item => item.Header == "外觀").Menu!;

        Assert.Equal(["跟隨系統", "淺色", "深色"], menu.Items.OfType<NativeMenuItem>().Select(item => item.Header));
        Assert.All(menu.Items.OfType<NativeMenuItem>(), item => Assert.Equal(MenuItemToggleType.Radio, item.ToggleType));
    }

    [AvaloniaTheory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void 清單的每種狀態都看得清楚(string theme)
    {
        var list = new ListBox { ItemsSource = new[] { "一般", "已處理" }, ItemTemplate = new FuncDataTemplate<string>((text, _) => Row(text)) };
        var window = new Window
        {
            Width = 300, Height = 200, Content = list, RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light,
        };
        window.Show();
        Settle(window);
        Readability.AssertReadable(window, "清單");

        for (var index = 0; index < 2; index++)
        {
            var item = list.ContainerFromIndex(index)!;
            var center = item.TranslatePoint(new Point(item.Bounds.Width / 2, item.Bounds.Height / 2), window)!.Value;
            list.SelectedIndex = -1;
            window.MouseMove(center);
            Settle(window);
            Readability.AssertReadable(window, $"第 {index + 1} 列滑過");

            list.SelectedIndex = index;
            Settle(window);
            Readability.AssertReadable(window, $"第 {index + 1} 列選取並滑過");

            window.MouseMove(new Point(290, 190));
            Settle(window);
            Readability.AssertReadable(window, $"第 {index + 1} 列選取");
        }

        window.Close();

        static StackPanel Row(string text)
        {
            var row = new StackPanel { Children = { new TextBlock { Text = text }, new TextBlock { Text = "說明", Classes = { "label" } } } };
            row.Classes.Set("dimmed", text == "已處理");
            return row;
        }
    }

    private static void ShowCompany(MainWindow window)
    {
        Shell(window).SelectedPage = Shell(window).Pages.OfType<CompanyViewModel>().Single();
        Settle(window);
    }
}
