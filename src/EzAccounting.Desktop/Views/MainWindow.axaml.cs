using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace EzAccounting.Desktop;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _backupTimer = new() { Interval = TimeSpan.FromHours(1) };
    private bool _isBackingUp;
    private bool _canClose;

    public MainWindow()
    {
        InitializeComponent();
        _backupTimer.Tick += (_, _) => (DataContext as MainWindowViewModel)?.BackUpAsync();
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        (DataContext as MainWindowViewModel)?.StartCommand.Execute(null);
        _backupTimer.Start();
    }

    /// <summary>先備份今天的異動再關閉。系統關機時不等待，避免擋住關機。</summary>
    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || _canClose || e.CloseReason == WindowCloseReason.OSShutdown)
        {
            return;
        }

        if (_isBackingUp)
        {
            e.Cancel = true;
            return;
        }

        if (DataContext is MainWindowViewModel { BacksUpOnClose: true } viewModel)
        {
            e.Cancel = true;
            _isBackingUp = true;
            try
            {
                await viewModel.BackUpBeforeCloseAsync();
            }
            finally
            {
                CloseNow();
            }
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _backupTimer.Stop();
        base.OnClosed(e);
    }

    /// <summary>開啟著彈窗時切換到彈窗，因為這時不能操作主視窗。</summary>
    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        (OwnedWindows.LastOrDefault(window => window.IsDialog) ?? this).Activate();
    }

    /// <summary>備份位置沒有回應時也要能關閉。</summary>
    private void OnCloseNowClick(object? sender, RoutedEventArgs e) => CloseNow();

    private void CloseNow()
    {
        if (!_canClose)
        {
            _canClose = true;
            Close();
        }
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
