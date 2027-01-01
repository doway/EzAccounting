using Avalonia;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        using var instance = SingleInstance.Start(DataLocation.FromEnvironment().Directory);
        return instance is null ? 0 : BuildAvaloniaApp(instance).StartWithClassicDesktopLifetime(args);
    }

    private static AppBuilder BuildAvaloniaApp(SingleInstance instance) =>
        AppBuilder.Configure(() => new App { Instance = instance })
            .UsePlatformDetect()
            // 內建的選單只有英文，改由 App.axaml 提供繁體中文選單
            .With(new MacOSPlatformOptions { DisableDefaultApplicationMenuItems = true })
            .LogToTrace();
}
