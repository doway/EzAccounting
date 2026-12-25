using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

public sealed partial class MainWindowViewModel(StartupService startup) : ObservableObject
{
    /// <summary>尚未完成時為 null。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoading), nameof(Ready), nameof(Failed))]
    public partial StartupResult? Result { get; private set; }

    [ObservableProperty]
    public partial string? FolderMessage { get; set; }

    public bool IsLoading => Result is null;

    public StartupResult.Ready? Ready => Result as StartupResult.Ready;

    public StartupResult.Failed? Failed => Result as StartupResult.Failed;

    public string AppVersion { get; } = typeof(MainWindowViewModel).Assembly.GetName().Version!.ToString();

    public string DataDirectory => startup.Location.Directory;

    public bool IsCustomLocation => startup.Location.IsCustom;

    public string CustomLocationNotice { get; } =
        $"目前使用環境變數 {DataLocation.EnvironmentVariable} 指定的資料位置，不是正式資料。";

    /// <summary>視窗開啟後執行，也用於「重試」。升級可能需要一些時間，因此不佔用畫面執行緒。</summary>
    [RelayCommand]
    private async Task StartAsync()
    {
        FolderMessage = null;
        Result = null;
        Result = await Task.Run(startup.Start);
    }
}
