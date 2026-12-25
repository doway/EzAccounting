using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

/// <summary>選擇備份、核對、比較，再由使用者確認還原。備份頁、設定引導與啟動失敗的畫面共用。</summary>
/// <param name="restore">還原並重新啟動，回傳失敗的原因。</param>
public sealed partial class RestoreViewModel(BackupService backups, Func<RestorePreview, Task<string?>> restore) : PageViewModel
{
    private string? _path;

    public override string Title => "從備份還原";

    [ObservableProperty]
    public partial string? FileName { get; private set; }

    /// <summary>備份有加密，正在等待輸入密碼。</summary>
    [ObservableProperty]
    public partial bool NeedsPassword { get; private set; }

    [ObservableProperty]
    public partial string Password { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WarningText), nameof(ConfirmText))]
    public partial RestorePreview? Preview { get; private set; }

    public string WarningText => string.Join('\n', Preview?.Warnings ?? []);

    public string ConfirmText => Preview is { HasCurrent: false }
        ? "備份檢查通過，可以還原。"
        : "備份檢查通過。還原會取代目前所有的帳務資料，還沒存檔的輸入也會消失。目前的資料會先保留，還原後可以復原。";

    public async Task SelectAsync(string path)
    {
        Cancel();
        var isEncrypted = false;
        if (await TryInBackgroundAsync(() => isEncrypted = BackupService.IsEncrypted(path)))
        {
            (_path, FileName, NeedsPassword) = (path, Path.GetFileName(path), isEncrypted);
            if (!isEncrypted)
            {
                await CheckAsync();
            }
        }
    }

    /// <summary>準備復原到上次還原前。</summary>
    public async Task SelectUndoAsync()
    {
        Cancel();
        FileName = "還原前的資料";
        await LoadAsync(backups.CheckUndo);
    }

    [RelayCommand]
    private Task CheckAsync()
    {
        var (path, password) = (_path!, Password);
        return LoadAsync(() => backups.Check(path, password));
    }

    [RelayCommand]
    private async Task RestoreAsync()
    {
        if (Preview is { } preview)
        {
            // 不論成功或失敗，暫存都已清除，要重新選擇才能再試
            Preview = null;
            Error = await restore(preview);
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        ClearMessages();
        Preview?.Dispose();
        (_path, FileName, NeedsPassword, Password, Preview) = (null, null, false, "", null);
    }

    private async Task LoadAsync(Func<RestorePreview> check)
    {
        RestorePreview? preview = null;
        if (await TryInBackgroundAsync(() => preview = check()))
        {
            (Preview, NeedsPassword, Password) = (preview, false, "");
        }
    }
}
