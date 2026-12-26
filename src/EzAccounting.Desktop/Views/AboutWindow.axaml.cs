using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace EzAccounting.Desktop;

/// <summary>版權、授權與作者。每次開啟程式時顯示，也可以從選單開啟。</summary>
public partial class AboutWindow : Window
{
    public AboutWindow() => InitializeComponent();

    /// <summary>寫在 src/Directory.Build.props。</summary>
    public static string Copyright { get; } =
        typeof(AboutWindow).Assembly.GetCustomAttribute<AssemblyCopyrightAttribute>()!.Copyright;

    /// <summary>打包時放授權檔的位置，見 scripts/build-app.sh。</summary>
    internal string NoticeDirectory { get; init; } = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Resources"));

    /// <summary>使用者關閉之前不能操作 <paramref name="owner"/>。已經開啟時不會再開一個。</summary>
    public static void Open(Window owner)
    {
        if (owner.OwnedWindows.OfType<AboutWindow>().FirstOrDefault() is { } opened)
        {
            opened.Activate();
            return;
        }

        // 從選單開啟時主視窗可能縮到 Dock，不還原就看不到彈窗，主視窗也不能操作
        if (owner.WindowState == WindowState.Minimized)
        {
            owner.WindowState = WindowState.Normal;
        }

        _ = new AboutWindow().ShowDialog(owner);
    }

    private async void OnOpenNoticeClick(object? sender, RoutedEventArgs e)
    {
        var file = new FileInfo(Path.Combine(NoticeDirectory, (string)((Button)sender!).Tag!));
        MessageText.Text = file.Exists && await Launcher.LaunchFileInfoAsync(file)
            ? null
            : "無法開啟授權檔，請到「原始碼」頁面查看。";
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
