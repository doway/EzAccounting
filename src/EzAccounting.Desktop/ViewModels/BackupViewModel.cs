using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

/// <summary>備份位置、立即備份、密碼與還原。</summary>
public sealed partial class BackupViewModel : PageViewModel
{
    private readonly BackupService _backups;

    public BackupViewModel(BackupService backups, RestoreViewModel restore)
    {
        (_backups, Restore) = (backups, restore);
        Status = backups.Status();
    }

    public override string Title => "備份";

    public RestoreViewModel Restore { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFolder), nameof(FolderText), nameof(LastBackupText), nameof(ErrorText), nameof(PasswordText), nameof(UndoText))]
    public partial BackupStatus Status { get; private set; }

    [ObservableProperty]
    public partial string Password { get; set; } = "";

    [ObservableProperty]
    public partial string RepeatedPassword { get; set; } = "";

    public string FolderHint => _backups.FolderHint;

    public bool HasFolder => Status.Folder is not null;

    public string FolderText => Status.Folder ?? "還沒選擇";

    public string LastBackupText => Status.LastBackup ?? "還沒有備份過";

    /// <summary>還沒選擇位置時，上方已經說明。</summary>
    public string? ErrorText => HasFolder ? Status.Warning : null;

    public string PasswordText => Status.IsEncrypted
        ? "已設定密碼，之後的備份都會加密。更換或取消密碼後，以前的備份仍然要用當時的密碼。"
        : "目前沒有加密。備份放在雲端時，建議設定密碼。";

    public string? UndoText => Status.RestoredAt is { } at ? $"{at} 曾經從備份還原，還原前的資料仍然保留。" : null;

    public override void Refresh() => RefreshStatus();

    public void RefreshStatus() => Status = _backups.Status();

    public void ShowRestored(string message) => Notice = message;

    /// <summary>選好位置後立刻備份一次，確認這個位置可以使用。</summary>
    public async Task ChooseFolderAsync(string folder)
    {
        if (await TryInBackgroundAsync(() => _backups.ChooseFolder(folder)))
        {
            await BackUpAsync();
        }
    }

    [RelayCommand]
    private async Task BackUpAsync()
    {
        var message = "";
        if (await TryInBackgroundAsync(() => message = _backups.BackUp()))
        {
            Notice = message;
        }
    }

    [RelayCommand]
    private void SetPassword()
    {
        var (password, repeated) = (Password, RepeatedPassword);
        if (Try(() => BackupService.ValidatePassword(password, repeated)))
        {
            Ask(
                "忘記密碼時，加密的備份就無法還原，任何人都沒辦法救回來。請先把密碼記在安全的地方。確定要設定嗎？", "設定密碼",
                () =>
                {
                    _backups.SetPassword(password, repeated);
                    (Password, RepeatedPassword) = ("", "");
                    Notice = "已設定密碼。之後的備份都會加密，以前的備份不會改變。";
                });
        }
    }

    [RelayCommand]
    private void RemovePassword() => Ask(
        "取消後，之後的備份都不會加密，任何拿到檔案的人都能看到內容。確定要取消嗎？", "取消密碼",
        () =>
        {
            _backups.RemovePassword();
            Notice = "已取消密碼。以前加密的備份仍然要用當時的密碼。";
        });

    [RelayCommand]
    private Task UndoAsync()
    {
        ClearMessages();
        return Restore.SelectUndoAsync();
    }
}
