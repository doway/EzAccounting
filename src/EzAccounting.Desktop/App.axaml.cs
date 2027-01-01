using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

// 要寫完整名稱：Application 在這裡會被解讀成 EzAccounting.Application 命名空間
public partial class App : Avalonia.Application
{
    internal SingleInstance? Instance { get; init; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // 選單列的「外觀」也要用
            DataContext = new MainWindowViewModel(new StartupService(DataLocation.FromEnvironment(), CurrentSystem.Host), new MacReminderScheduler());
            var window = new MainWindow { DataContext = DataContext };
            window.Opened += (_, _) => AboutWindow.Open(window);
            desktop.MainWindow = window;
            Instance?.OnOpenedAgain(() => Dispatcher.UIThread.Post(window.BringToFront));
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void OnAboutClick(object? sender, EventArgs e)
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } window })
        {
            AboutWindow.Open(window);
        }
    }

    private AppearanceViewModel? Appearance => (DataContext as MainWindowViewModel)?.Appearance;

    private void OnSystemAppearanceClick(object? sender, EventArgs e) => Appearance?.IsSystem = true;

    private void OnLightAppearanceClick(object? sender, EventArgs e) => Appearance?.IsLight = true;

    private void OnDarkAppearanceClick(object? sender, EventArgs e) => Appearance?.IsDark = true;

    private void OnHideClick(object? sender, EventArgs e) =>
        (TryGetFeature(typeof(IActivatableLifetime)) as IActivatableLifetime)?.TryEnterBackground();

    private void OnQuitClick(object? sender, EventArgs e) =>
        (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.TryShutdown();
}
