using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

public sealed partial class MainWindowViewModel(StartupService startup, IReminderScheduler reminders) : ObservableObject
{
    /// <summary>尚未完成時為 null。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoading), nameof(Failed), nameof(IsStarting))]
    public partial StartupResult? Result { get; private set; }

    /// <summary>資料庫就緒後的畫面：尚未設定公司時是設定引導，否則是主要畫面。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStarting))]
    public partial ObservableObject? Content { get; private set; }

    [ObservableProperty]
    public partial string? FolderMessage { get; set; }

    public bool IsLoading => Result is null;

    /// <summary>還在啟動或啟動失敗，主要畫面還不能使用。</summary>
    public bool IsStarting => Content is null;

    public StartupResult.Failed? Failed => Result as StartupResult.Failed;

    public string AppVersion => DataInfo.AppVersion;

    public string DataDirectory => startup.Location.Directory;

    public bool IsCustomLocation => startup.Location.IsCustom;

    public string CustomLocationNotice => DataInfo.CustomLocationNotice;

    /// <summary>視窗開啟後執行，也用於「重試」。升級可能需要一些時間，因此不佔用畫面執行緒。</summary>
    [RelayCommand]
    private async Task StartAsync()
    {
        FolderMessage = null;
        Content = null;
        Result = null;
        var result = await Task.Run(startup.Start);
        if (result is StartupResult.Ready ready)
        {
            try
            {
                Content = CreateContent(ready);
            }
            catch (UserErrorException exception)
            {
                result = new StartupResult.Failed("無法讀取帳務資料", exception.Message, exception.ToString());
            }
        }

        Result = result;
    }

    private ObservableObject CreateContent(StartupResult.Ready ready)
    {
        var data = new DataInfo(DataDirectory, IsCustomLocation, ready.DatabaseVersion, ready.BackupPath);
        return ready.Workspace.Company.Find() is null
            ? new SetupViewModel(ready.Workspace, () => Content = new ShellViewModel(ready.Workspace, data, reminders))
            : new ShellViewModel(ready.Workspace, data, reminders);
    }
}

/// <param name="BackupPath">這次啟動有升級資料庫時，升級前的備份。</param>
public sealed record DataInfo(string Directory, bool IsCustomLocation, int DatabaseVersion, string? BackupPath)
{
    public static string AppVersion { get; } = typeof(DataInfo).Assembly.GetName().Version!.ToString();

    public static string CustomLocationNotice { get; } =
        $"目前使用環境變數 {DataLocation.EnvironmentVariable} 指定的資料位置，不是正式資料。";
}
