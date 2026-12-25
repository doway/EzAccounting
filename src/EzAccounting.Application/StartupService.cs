using EzAccounting.Data;

namespace EzAccounting.Application;

public abstract record StartupResult
{
    private StartupResult()
    {
    }

    public sealed record Ready(int DatabaseVersion, string? BackupPath, Workspace Workspace) : StartupResult;

    /// <param name="Detail">給協助排除問題的人看的原始訊息，可能是英文。</param>
    public sealed record Failed(string Title, string Description, string Detail) : StartupResult;
}

/// <summary>啟動時讓資料庫就緒，並把每一種失敗原因轉成使用者看得懂的說明。</summary>
public sealed class StartupService
{
    private readonly Func<string, DatabaseReady> _initialize;
    private readonly TimeProvider _timeProvider;

    public StartupService(DataLocation location)
        : this(location, directory => new DatabaseInitializer(directory).Initialize())
    {
    }

    internal StartupService(DataLocation location, Func<string, DatabaseReady> initialize, TimeProvider? timeProvider = null)
    {
        Location = location;
        _initialize = initialize;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public DataLocation Location { get; }

    /// <summary>可以重複呼叫；失敗時不會刪除或覆蓋既有的資料庫。</summary>
    public StartupResult Start()
    {
        if (!Path.IsPathFullyQualified(Location.Directory))
        {
            return new StartupResult.Failed(
                "資料位置的設定不正確",
                $"環境變數 {DataLocation.EnvironmentVariable} 必須是完整路徑。請修正後重新開啟程式。",
                Location.Directory);
        }

        try
        {
            var ready = _initialize(Location.Directory);
            return new StartupResult.Ready(ready.Version, ready.BackupPath, new Workspace(ready.DatabasePath, _timeProvider));
        }
        catch (DatabaseStartupException exception)
        {
            var (title, description) = Describe(exception.Error);
            return new StartupResult.Failed(title, description, exception.Message);
        }
        catch (Exception exception)
        {
            // 啟動的最外層：任何未預期的錯誤都要讓使用者看到，而不是直接關閉
            return new StartupResult.Failed(
                "發生未預期的錯誤", "程式無法讓資料庫就緒。請按「重試」；若仍然失敗，請保留下方的技術細節。", exception.ToString());
        }
    }

    internal static (string Title, string Description) Describe(DatabaseStartupError error) => error switch
    {
        DatabaseStartupError.AccessDenied => (
            "無法使用資料位置",
            "請確認這個資料夾與其中的檔案可以寫入、磁碟空間足夠，再按「重試」。"),
        DatabaseStartupError.DiskFull => (
            "磁碟空間不足",
            "資料庫維持原本的內容。請清出磁碟空間，再按「重試」。"),
        DatabaseStartupError.Corrupt => (
            "資料庫檔案已損毀",
            "程式沒有修改這個檔案。請先另外保存一份，再換回備份的檔案，然後按「重試」。"),
        DatabaseStartupError.NotThisApplication => (
            "這不是 EzAccounting 的資料庫",
            "程式沒有修改這個檔案。請把它移到別處，或換回正確的檔案，再按「重試」。"),
        DatabaseStartupError.NewerVersion => (
            "請更新 EzAccounting",
            "資料庫由較新的版本建立，目前的版本無法開啟。程式沒有修改任何資料。"),
        DatabaseStartupError.ScriptChanged => (
            "資料庫結構與程式不一致",
            "資料庫曾以不同的升級內容建立，為避免資料錯亂，程式已停止且沒有修改任何資料。請改用正式發佈的版本。"),
        DatabaseStartupError.Busy => (
            "資料庫正在使用中",
            "可能有另一個 EzAccounting 正在升級資料。請稍候再按「重試」。"),
        DatabaseStartupError.BackupFailed => (
            "無法建立升級前的備份",
            "為了保護資料，升級沒有進行，資料庫維持原本的內容。請確認資料夾可以寫入、磁碟空間足夠，再按「重試」。"),
        DatabaseStartupError.MigrationFailed => (
            "資料庫升級失敗",
            "所有變更都已復原，資料庫維持升級前的內容。請保留下方的技術細節。"),
        _ => throw new ArgumentOutOfRangeException(nameof(error), error, null),
    };
}
