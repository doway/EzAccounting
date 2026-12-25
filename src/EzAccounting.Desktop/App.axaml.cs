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
            desktop.MainWindow = new MainWindow
            {
                DataContext = new MainWindowViewModel(new StartupService(DataLocation.FromEnvironment()), new MacReminderScheduler()),
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void OnHideClick(object? sender, EventArgs e) =>
        (TryGetFeature(typeof(IActivatableLifetime)) as IActivatableLifetime)?.TryEnterBackground();

    private void OnQuitClick(object? sender, EventArgs e) =>
        (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.TryShutdown();
}
