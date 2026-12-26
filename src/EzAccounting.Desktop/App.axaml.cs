using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

// 要寫完整名稱：Application 在這裡會被解讀成 EzAccounting.Application 命名空間
public partial class App : Avalonia.Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow
            {
                DataContext = new MainWindowViewModel(new StartupService(DataLocation.FromEnvironment()), new MacReminderScheduler()),
            };
            window.Opened += (_, _) => AboutWindow.Open(window);
            desktop.MainWindow = window;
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

    private void OnHideClick(object? sender, EventArgs e) =>
        (TryGetFeature(typeof(IActivatableLifetime)) as IActivatableLifetime)?.TryEnterBackground();

    private void OnQuitClick(object? sender, EventArgs e) =>
        (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.TryShutdown();
}
