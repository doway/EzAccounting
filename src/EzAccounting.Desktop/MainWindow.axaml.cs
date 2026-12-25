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
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        var opened = Directory.Exists(viewModel.DataDirectory)
            && await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(viewModel.DataDirectory));
        viewModel.FolderMessage = opened ? null : "無法開啟資料夾，請確認它是否存在。";
    }
}
