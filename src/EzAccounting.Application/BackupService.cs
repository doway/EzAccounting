using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using EzAccounting.Core;
using EzAccounting.Data;

namespace EzAccounting.Application;

/// <param name="Folder">還沒選擇時為 null。</param>
/// <param name="LastBackup">上次備份的說明；還沒備份過時為 null。</param>
/// <param name="Warning">備份失敗、太久沒有備份，或有附件沒有備份到；正常時為 null。</param>
/// <param name="RestoredAt">可以復原到還原前時，上次還原的時間；否則為 null。</param>
public sealed record BackupStatus(string? Folder, bool IsEncrypted, string? LastBackup, string? Warning, string? RestoredAt);

/// <param name="Name">項目名稱。</param>
/// <param name="Current">目前的資料；沒有時為空字串。</param>
public sealed record ComparisonRow(string Name, string Backup, string Current);

/// <summary>已經核對、等待使用者確認的還原。不還原時要 <see cref="Dispose"/> 清除暫存。</summary>
public sealed class RestorePreview : IDisposable
{
    internal RestorePreview(StagedBackup staged, IReadOnlyList<ComparisonRow> rows, IReadOnlyList<string> warnings, bool hasCurrent) =>
        (Staged, Rows, Warnings, HasCurrent) = (staged, rows, warnings, hasCurrent);

    public IReadOnlyList<ComparisonRow> Rows { get; }

    public IReadOnlyList<string> Warnings { get; }

    /// <summary>目前有帳務，會被取代。</summary>
    public bool HasCurrent { get; }

    internal StagedBackup Staged { get; }

    public void Dispose() => Staged.Dispose();
}

/// <summary>備份與還原。不需要資料庫可以使用，啟動失敗時也能還原。可以從任何執行緒呼叫；備份、檢查與還原一次只會進行一件，修改設定則不必等待。</summary>
public sealed partial class BackupService
{
    public const string Extension = "ezbackup";

    public const int ReminderDays = 14;

    private const string SettingsName = "backup.json";
    private const string TimeFormat = "yyyyMMdd-HHmmss";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly string _directory;
    private readonly TimeProvider _timeProvider;
    private readonly BackupStore _store;
    private readonly string _cloudDrive;
    private readonly Lock _gate = new();
    private readonly Lock _settingsGate = new();

    internal BackupService(DataLocation location, TimeProvider timeProvider, HostSystem host = HostSystem.Mac)
    {
        _cloudDrive = host == HostSystem.Windows ? "OneDrive" : "iCloud Drive";
        _directory = location.Directory;
        _timeProvider = timeProvider;
        _store = new BackupStore(location.Directory, timeProvider);
    }

    /// <summary>設定或上次備份的結果有改變。可能在背景執行緒發生。</summary>
    public event Action? Changed;

    /// <summary>可以選擇的檔案，包含舊版與升級、關帳、還原前自動產生的資料庫備份。</summary>
    public static IReadOnlyList<string> Patterns { get; } = [$"*.{Extension}", "*.db", "*.zip"];

    public string FolderHint =>
        $"請選擇外接硬碟或 {_cloudDrive} 裡的資料夾。放在同一顆硬碟時，硬碟損壞會連備份一起遺失。每份備份都包含全部帳務與附件，程式每天與關閉時會自動備份。";

    public BackupStatus Status()
    {
        var settings = Load();
        return new BackupStatus(
            settings.Folder, settings.Key is not null,
            settings.LastBackupAt is { } at ? $"{Local(at)}，{Path.GetFileName(settings.LastBackupPath)}" : null,
            Warning(settings),
            settings is { UndoPath: { } undo, RestoredAt: { } restored } && File.Exists(undo) ? Local(restored) : null);
    }

    /// <summary>待辦頁要顯示的提醒；備份正常時為 null。</summary>
    public string? Warning() => Warning(Load());

    private string? Warning(Settings settings)
    {
        if (settings.Folder is null)
        {
            return "還沒有選擇備份位置。資料只存在這台電腦，硬碟損壞時會全部遺失。";
        }

        var days = settings.UpToDateAt is { } at ? (_timeProvider.GetUtcNow() - at).Days : (int?)null;
        return settings.LastError is { } error ? $"自動備份失敗：{error}"
            : days is null ? "還沒有備份過。"
            : days > ReminderDays ? $"已經 {days} 天沒有備份。"
            : settings.Missing is { Count: > 0 } missing ? $"{MissingText(missing)}不見或已被改變，沒有備份到。請重新附上原始檔案。"
            : null;
    }

    /// <summary>選擇備份位置。之前的備份留在原來的位置。</summary>
    public void ChooseFolder(string folder)
    {
        if (!Directory.Exists(folder))
        {
            throw new UserErrorException("找不到這個資料夾，請重新選擇。");
        }

        if (Contains(_directory, folder))
        {
            throw new UserErrorException($"備份不能放在程式的資料資料夾內，否則會和資料一起遺失。請選擇外接硬碟或 {_cloudDrive}。");
        }

        Change(settings => settings with { Folder = Path.GetFullPath(folder), LastError = null, LastSha256 = null, UpToDateAt = null });
    }

    public static void ValidatePassword(string password, string repeated)
    {
        if (password.Length < 8)
        {
            throw new UserErrorException("密碼至少要 8 個字。");
        }

        if (password != repeated)
        {
            throw new UserErrorException("兩次輸入的密碼不同，請重新輸入。");
        }
    }

    /// <summary>之後的備份都用這個密碼加密。只保存由密碼算出的金鑰。</summary>
    public void SetPassword(string password, string repeated)
    {
        ValidatePassword(password, repeated);
        var key = BackupKey.Create(password);
        Change(settings => settings with { Key = key, LastSha256 = null });
    }

    public void RemovePassword() => Change(settings => settings with { Key = null, LastSha256 = null });

    /// <summary>立即備份，不論資料有沒有異動。</summary>
    /// <returns>備份檔的位置，以及沒有備份到的附件。</returns>
    public string BackUp()
    {
        var message = "";
        Exclusively(() =>
        {
            using var snapshot = UserErrorException.Translate(_store.TakeSnapshot);
            var (path, missing) = Write(snapshot, isAutomatic: false);
            message = missing.Count == 0 ? $"已備份：{path}" : $"已備份：{path}\n{MissingText(missing)}沒有備份到，請重新附上原始檔案。";
        });
        return message;
    }

    /// <summary>需要時自動備份。失敗時不拋出錯誤，而是記下來顯示在待辦頁。</summary>
    /// <param name="isClosing">正在關閉程式：今天已經備份過也要再檢查一次。</param>
    public void BackUpIfNeeded(bool isClosing) => Exclusively(() =>
    {
        var settings = Load();
        if (settings.Folder is null || (!isClosing && settings is { LastError: null, UpToDateAt: { } at } && Today(at) == Today(_timeProvider.GetUtcNow())))
        {
            return;
        }

        try
        {
            using var snapshot = UserErrorException.Translate(_store.TakeSnapshot);

            // 上次有附件沒有備份到時，檔案可能已經放回來，資料庫不會有異動
            if (snapshot.Sha256 == settings.LastSha256 && settings.Missing is not { Count: > 0 } && File.Exists(settings.LastBackupPath))
            {
                Change(latest => latest with { UpToDateAt = _timeProvider.GetUtcNow(), LastError = null });
                return;
            }

            Write(snapshot, isAutomatic: true);
            CleanUp();
        }
        catch (UserErrorException exception)
        {
            Remember(exception.Message);
        }
        catch (Exception exception)
        {
            // 在背景執行，沒有其他地方會顯示；關閉程式時也不可因此中斷
            Remember($"發生未預期的錯誤（{exception.GetType().Name}）。請按「立即備份」再試一次。");
        }
    });

    /// <summary>連設定都無法儲存時，超過天數後仍會提醒；不可因此無法關閉程式。</summary>
    private void Remember(string error) => TryChange(latest => latest with { LastError = error });

    private bool TryChange(Func<Settings, Settings> change)
    {
        try
        {
            Change(change);
            return true;
        }
        catch (UserErrorException)
        {
            return false;
        }
    }

    public static bool IsEncrypted(string path) => UserErrorException.Translate(() => BackupStore.IsEncrypted(path));

    /// <summary>核對備份並和目前的資料比較。現有資料不會改變。</summary>
    /// <param name="password">沒有加密時不使用。</param>
    public RestorePreview Check(string path, string? password)
    {
        RestorePreview? preview = null;
        Exclusively(() => UserErrorException.Translate(() =>
        {
            var staged = _store.Stage(path, password);
            try
            {
                preview = Compare(staged, _store.Current());
            }
            catch
            {
                staged.Dispose();
                throw;
            }
        }));
        return preview!;
    }

    /// <summary>核對還原前的資料，準備復原。復原也是一次還原，所以可以再復原。</summary>
    public RestorePreview CheckUndo() =>
        Load().UndoPath is { } path ? Check(path, password: null) : throw new UserErrorException("沒有可以復原的資料。");

    /// <summary>用備份取代目前的帳務。完成後必須重新啟動資料庫。</summary>
    /// <returns>結果的說明。</returns>
    public string Restore(RestorePreview preview)
    {
        var message = "";
        Exclusively(() =>
        {
            using (preview)
            {
                var result = UserErrorException.Translate(() => _store.Restore(preview.Staged));

                // 沒有可以回去的狀態時，也要清掉更早的紀錄，否則會復原到不相干的資料
                var isRemembered = TryChange(latest => latest with { UndoPath = result.PreviousPath, RestoredAt = _timeProvider.GetUtcNow() });
                message = (result.PreviousPath, result.DamagedPath) switch
                {
                    // 資料庫已經取代，這時不能當成失敗
                    ({ } previous, _) when !isRemembered => $"已還原，但無法儲存設定。要復原時，請用「從備份還原」選擇：{previous}",
                    ({ }, _) => "已還原。如果還原錯了，可以在「備份」頁復原到還原前。",
                    (_, { } damaged) => $"已還原。原本損毀的檔案保留在：{damaged}",
                    _ => "已還原。",
                };
            }
        });
        return message;
    }

    /// <summary>要保留的自動備份。</summary>
    internal static IReadOnlySet<string> Keep(IEnumerable<string> names, DateTime now, DateTime? restoredAt)
    {
        var files = names.Select(name => (Name: name, Time: TimeOf(name))).OrderByDescending(file => file.Time).ThenByDescending(file => file.Name, StringComparer.Ordinal).ToList();
        var oldest = new DateTime(now.Year, now.Month, 1).AddMonths(-11);
        return files.DistinctBy(file => file.Time.Date).Take(7)
            .Concat(files.DistinctBy(file => (file.Time.Year, file.Time.Month)).Where(file => file.Time >= oldest))
            .Concat(files.Where(file => file.Time <= restoredAt).Take(1))
            .Select(file => file.Name).ToHashSet();
    }

    private static DateTime TimeOf(string name) =>
        DateTime.ParseExact(AutomaticName().Match(name).Groups[2].Value, TimeFormat, CultureInfo.InvariantCulture);

    private (string Path, IReadOnlyList<string> Missing) Write(DatabaseSnapshot snapshot, bool isAutomatic)
    {
        var settings = Load();
        var folder = settings.Folder ?? throw new UserErrorException("請先選擇備份位置。");
        return UserErrorException.Translate(() =>
        {
            if (!Directory.Exists(folder))
            {
                // 不可自動建立：外接硬碟沒接上時會寫到別的地方，卻顯示備份成功
                throw new StorageException(StorageError.BackupFolderMissing, folder);
            }

            DeleteLeftovers(folder, settings.Id);
            var partial = Path.Combine(folder, $".EzAccounting-{settings.Id}-{Ulid.NewUlid()}.partial");
            var missing = _store.Write(snapshot, partial, settings.Key, typeof(BackupService).Assembly.GetName().Version!.ToString());
            var time = _timeProvider.GetLocalNow().ToString(TimeFormat, CultureInfo.InvariantCulture);
            var path = MoveToFinalName(partial, folder, isAutomatic ? $"EzAccounting-自動-{settings.Id}-{time}" : $"EzAccounting-{time}");
            var now = _timeProvider.GetUtcNow();

            // 備份期間位置或密碼可能已改變，這時不能算是最新的備份
            Change(latest => latest.Folder == folder && IsSameKey(latest.Key, settings.Key)
                ? latest with { LastBackupAt = now, LastBackupPath = path, LastSha256 = snapshot.Sha256, UpToDateAt = now, LastError = null, Missing = missing }
                : latest with { LastBackupAt = now, LastBackupPath = path });
            return (path, missing);
        });
    }

    /// <summary>清除上次中斷時留下的暫存檔。</summary>
    private static void DeleteLeftovers(string folder, string id)
    {
        try
        {
            foreach (var leftover in Directory.GetFiles(folder, $".EzAccounting-{id}-*.partial"))
            {
                DeleteQuietly(leftover);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // 系統不允許讀取這個資料夾，或外接硬碟剛被拔掉
            throw new StorageException(StorageError.BackupWriteFailed, exception.Message, exception);
        }
    }

    private static string MoveToFinalName(string partial, string folder, string name)
    {
        try
        {
            for (var i = 1; ; i++)
            {
                var path = Path.Combine(folder, i == 1 ? $"{name}.{Extension}" : $"{name}-{i}.{Extension}");
                if (!File.Exists(path))
                {
                    File.Move(partial, path);
                    return path;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            DeleteQuietly(partial);
            throw new StorageException(StorageError.BackupWriteFailed, exception.Message, exception);
        }
    }

    /// <summary>刪除過期的自動備份，只處理檔名帶有這台電腦識別碼的檔案。</summary>
    private void CleanUp()
    {
        var settings = Load();
        try
        {
            var names = Directory.GetFiles(settings.Folder!).Select(path => Path.GetFileName(path))
                .Where(name => AutomaticName().Match(name) is { Success: true } match && match.Groups[1].Value == settings.Id).ToList();
            var keep = Keep(names, _timeProvider.GetLocalNow().DateTime, settings.RestoredAt is { } at ? ToLocal(at).DateTime : null);
            foreach (var name in names.Where(name => !keep.Contains(name)))
            {
                DeleteQuietly(Path.Combine(settings.Folder!, name));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // 清理失敗不影響剛完成的備份
        }
    }

    private RestorePreview Compare(StagedBackup staged, LedgerSummary? current)
    {
        var backup = staged.Summary;
        List<string> warnings = [];
        if (current is not null && !IsSameCompany(backup, current))
        {
            warnings.Add($"備份的公司是「{backup.CompanyName}」，和目前的「{current.CompanyName}」不同，請確認沒有選錯檔案。");
        }

        if (current is not null && current.LastChangedAt > backup.LastChangedAt)
        {
            warnings.Add($"目前的資料比較新。還原後，{Local(backup.LastChangedAt)} 之後輸入的內容不會出現在帳上。");
        }

        if (staged.MissingAttachments.Count > 0)
        {
            warnings.Add($"{MissingText(staged.MissingAttachments)}不在備份中，還原後無法開啟。");
        }

        return new RestorePreview(
            staged,
            [
                new("公司", backup.CompanyName, current?.CompanyName ?? ""),
                new("統一編號", backup.BusinessTaxId ?? "還沒有", current is null ? "" : current.BusinessTaxId ?? "還沒有"),
                new("最後輸入", Local(backup.LastChangedAt), current is null ? "" : Local(current.LastChangedAt)),
                new("傳票", $"{backup.VoucherCount} 張", current is null ? "" : $"{current.VoucherCount} 張"),
                new("憑證", $"{backup.DocumentCount} 張", current is null ? "" : $"{current.DocumentCount} 張"),
                new("附件", $"{backup.AttachmentCount} 個", current is null ? "" : $"{current.AttachmentCount} 個"),
                new("備份時間", Local(staged.CreatedAt), ""),
            ],
            warnings,
            current is not null);
    }

    private static bool IsSameCompany(LedgerSummary left, LedgerSummary right) =>
        left.BusinessTaxId is { } a && right.BusinessTaxId is { } b ? a == b : left.CompanyName == right.CompanyName;

    private static string MissingText(IReadOnlyList<string> names) =>
        $"{names.Count} 個附件（{string.Join("、", names.Take(3))}{(names.Count > 3 ? " 等" : "")}）";

    private DateTimeOffset ToLocal(DateTimeOffset time) => TimeZoneInfo.ConvertTime(time, _timeProvider.LocalTimeZone);

    private DateOnly Today(DateTimeOffset time) => DateOnly.FromDateTime(ToLocal(time).DateTime);

    private string Local(DateTimeOffset time) => ToLocal(time).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    /// <summary>macOS 與 Windows 的檔名預設都不分大小寫。</summary>
    private static bool Contains(string parent, string child) =>
        WithSeparator(child).StartsWith(WithSeparator(parent), StringComparison.OrdinalIgnoreCase);

    private static string WithSeparator(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)) + Path.DirectorySeparatorChar;

    private void Exclusively(Action action)
    {
        lock (_gate)
        {
            action();
        }
    }

    private void Change(Func<Settings, Settings> change)
    {
        lock (_settingsGate)
        {
            Save(change(Load()));
        }

        Changed?.Invoke();
    }

    private static bool IsSameKey(BackupKey? left, BackupKey? right) => (left?.Salt ?? []).AsSpan().SequenceEqual(right?.Salt ?? []);

    /// <summary>讀不出來時當成還沒設定：待辦頁會提醒重新選擇位置，比無法開啟程式好。</summary>
    private Settings Load()
    {
        try
        {
            if (JsonSerializer.Deserialize<Settings>(File.ReadAllBytes(Path.Combine(_directory, SettingsName)), Json) is { Id: { } id } settings
                && SettingsId().IsMatch(id))
            {
                return settings;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            // 第一次使用時沒有這個檔案
        }

        return new Settings(Ulid.NewUlid().ToString()[^10..]);
    }

    private void Save(Settings settings)
    {
        try
        {
            OutputFile.Replace(Path.Combine(_directory, SettingsName), JsonSerializer.SerializeToUtf8Bytes(settings, Json));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new UserErrorException("無法儲存備份設定。請確認磁碟空間足夠、資料夾可以寫入。", exception);
        }
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // 下次備份時會再清一次
        }
    }

    [GeneratedRegex(@"^EzAccounting-自動-([0-9A-Z]{10})-(\d{8}-\d{6})(?:-\d+)?\.ezbackup$")]
    private static partial Regex AutomaticName();

    [GeneratedRegex("^[0-9A-Z]{10}$")]
    private static partial Regex SettingsId();

    /// <summary>這台電腦的備份設定，存在資料資料夾，不放進備份。</summary>
    /// <param name="Id">這台電腦的識別碼，用在自動備份的檔名。</param>
    /// <param name="UpToDateAt">最近一次確認備份是最新的時間。</param>
    /// <param name="Missing">上次沒有備份到的附件原檔名。</param>
    private sealed record Settings(
        string Id, string? Folder = null, BackupKey? Key = null,
        DateTimeOffset? LastBackupAt = null, string? LastBackupPath = null, string? LastSha256 = null, DateTimeOffset? UpToDateAt = null, string? LastError = null,
        IReadOnlyList<string>? Missing = null, string? UndoPath = null, DateTimeOffset? RestoredAt = null);
}
