using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace EzAccounting.Desktop;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        (DataContext as MainWindowViewModel)?.StartCommand.Execute(null);
    }

    private async void OnOpenFolderClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.FolderMessage = await this.OpenFolderAsync(viewModel.DataDirectory);
        }
    }
}

internal static class FolderLauncher
{
    /// <returns>無法開啟時的說明；成功時為 null。</returns>
    public static async Task<string?> OpenFolderAsync(this Control control, string directory) =>
        Directory.Exists(directory) && TopLevel.GetTopLevel(control) is { } window
            && await window.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(directory))
                ? null
                : "無法開啟資料夾，請確認它是否存在。";
}
