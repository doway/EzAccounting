using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly StartupService _startup;
    private readonly IReminderScheduler _reminders;

    public MainWindowViewModel(StartupService startup, IReminderScheduler reminders)
    {
        (_startup, _reminders) = (startup, reminders);
        Restore = NewRestore();
        Appearance = new AppearanceViewModel(startup.Appearance);

        // 備份在背景執行，要回到畫面執行緒才能更新
        startup.Backups.Changed += () => Dispatcher.UIThread.Post(() => (Content as ShellViewModel)?.RefreshBackup());
    }

    public AppearanceViewModel Appearance { get; }

    /// <summary>尚未完成時為 null。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoading), nameof(Failed), nameof(IsStarting))]
    public partial StartupResult? Result { get; private set; }

    /// <summary>資料庫就緒後的畫面：尚未設定公司時是設定引導，否則是主要畫面。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStarting))]
    public partial ObservableObject? Content { get; private set; }

    /// <summary>啟動失敗時的還原。</summary>
    [ObservableProperty]
    public partial RestoreViewModel Restore { get; private set; }

    /// <summary>正在備份，完成後就會關閉。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LoadingText))]
    public partial bool IsClosing { get; private set; }

    public string LoadingText => IsClosing ? "正在備份，完成後會自動關閉…" : "正在準備資料…";

    [ObservableProperty]
    public partial string? FolderMessage { get; set; }

    public bool IsLoading => Result is null;

    /// <summary>還在啟動或啟動失敗，主要畫面還不能使用。</summary>
    public bool IsStarting => Content is null;

    public StartupResult.Failed? Failed => Result as StartupResult.Failed;

    public string AppVersion => DataInfo.AppVersion;

    public string DataDirectory => _startup.Location.Directory;

    public bool IsCustomLocation => _startup.Location.IsCustom;

    public string CustomLocationNotice => DataInfo.CustomLocationNotice;

    /// <summary>視窗開啟後執行，也用於「重試」。升級可能需要一些時間，因此不佔用畫面執行緒。</summary>
    [RelayCommand]
    private async Task StartAsync()
    {
        FolderMessage = null;
        Content = null;
        Result = null;
        Restore = NewRestore();
        var result = await Task.Run(_startup.Start);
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
        _ = BackUpAsync();
    }

    /// <summary>今天還沒備份時在背景備份。開啟程式後與之後每小時呼叫。</summary>
    public Task BackUpAsync() =>
        Content is ShellViewModel ? Task.Run(() => _startup.Backups.BackUpIfNeeded(isClosing: false)) : Task.CompletedTask;

    /// <summary>關閉前要不要備份。</summary>
    public bool BacksUpOnClose => Content is ShellViewModel && _startup.Backups.Status().Folder is not null;

    /// <summary>關閉前備份今天的異動。失敗時會記下來，下次開啟時提醒。</summary>
    public async Task BackUpBeforeCloseAsync()
    {
        IsClosing = true;
        (Content, Result) = (null, null);
        await Task.Run(() => _startup.Backups.BackUpIfNeeded(isClosing: true));
    }

    /// <summary>還原並重新啟動。期間不能操作畫面，失敗時回到原來的畫面。</summary>
    /// <returns>失敗的原因；成功時為 null。</returns>
    private async Task<string?> RestoreAsync(RestorePreview preview)
    {
        var (content, result) = (Content, Result);
        (Content, Result) = (null, null);
        string message;
        try
        {
            message = await Task.Run(() => _startup.Backups.Restore(preview));
        }
        catch (UserErrorException exception)
        {
            (Content, Result) = (content, result);
            return exception.Message;
        }

        await StartAsync();
        (Content as ShellViewModel)?.ShowRestored(message);
        return null;
    }

    private RestoreViewModel NewRestore() => new(_startup.Backups, RestoreAsync);

    private ObservableObject CreateContent(StartupResult.Ready ready)
    {
        var data = new DataInfo(DataDirectory, IsCustomLocation, ready.DatabaseVersion, ready.BackupPath);
        return ready.Workspace.Company.Find() is null
            ? new SetupViewModel(ready.Workspace, NewRestore(), () => Content = NewShell())
            : NewShell();

        ShellViewModel NewShell() => new(ready.Workspace, data, _reminders, _startup.Backups, NewRestore(), Appearance);
    }
}

/// <param name="BackupPath">這次啟動有升級資料庫時，升級前的備份。</param>
public sealed record DataInfo(string Directory, bool IsCustomLocation, int DatabaseVersion, string? BackupPath)
{
    public static string AppVersion { get; } = typeof(DataInfo).Assembly.GetName().Version!.ToString();

    public static string CustomLocationNotice { get; } =
        $"目前使用環境變數 {DataLocation.EnvironmentVariable} 指定的資料位置，不是正式資料。";
}
