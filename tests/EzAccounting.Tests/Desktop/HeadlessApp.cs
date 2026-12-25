using Avalonia;
using Avalonia.Headless;
using EzAccounting.Desktop;

[assembly: AvaloniaTestApplication(typeof(EzAccounting.Tests.Desktop.HeadlessApp))]

namespace EzAccounting.Tests.Desktop;

/// <summary>沒有螢幕的介面測試環境。使用正式的 App，但不會建立主視窗，因此不碰觸正式資料。</summary>
public static class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
