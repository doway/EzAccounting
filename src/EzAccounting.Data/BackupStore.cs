using EzAccounting.Core;
using Microsoft.Data.Sqlite;

namespace EzAccounting.Data;

/// <summary>資料庫在某一個時間點的副本，用完要刪除。內容沒有改變時指紋相同。</summary>
public sealed class DatabaseSnapshot : IDisposable
{
    internal DatabaseSnapshot(string path) => (Path, Sha256) = (path, AttachmentStore.Hash(path));

    public string Sha256 { get; }

    internal string Path { get; }

    public void Dispose() => File.Delete(Path);
}

/// <summary>已經核對並升級到目前版本、可以還原的內容。放在資料資料夾內，用完要刪除。</summary>
public sealed class StagedBackup : IDisposable
{
    internal StagedBackup(string directory) => Directory = directory;

    /// <summary>備份的時間；不含說明的舊版備份是檔案的修改時間。</summary>
    public DateTimeOffset CreatedAt { get; internal set; }

    public LedgerSummary Summary { get; internal set; } = null!;

    /// <summary>備份中沒有、這台電腦也找不到的附件原檔名。</summary>
    public IReadOnlyList<string> MissingAttachments { get; internal set; } = [];

    internal string Directory { get; }

    internal string DatabasePath => Path.Combine(Directory, DatabaseInitializer.FileName);

    internal string AttachmentFolder => Path.Combine(Directory, AttachmentStore.DirectoryName);

    public void Dispose()
    {
        try
        {
            System.IO.Directory.Delete(Directory, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // 清不掉時下次備份或還原會再清一次
        }
    }
}

/// <summary>整份帳務資料的備份與還原。不需要資料庫可以使用，啟動失敗時也能還原。</summary>
/// <param name="directory">資料資料夾。</param>
public sealed class BackupStore(string directory, TimeProvider timeProvider)
{
    private const string StagingPrefix = ".staging-";

    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(10);

    private readonly string _database = Path.Combine(directory, DatabaseInitializer.FileName);
    private readonly string _attachments = Path.Combine(directory, AttachmentStore.DirectoryName);

    /// <summary>取得一致的副本。會等待正在進行的寫入，複製期間其他寫入要等待。</summary>
    public DatabaseSnapshot TakeSnapshot()
    {
        CleanStaging();
        var path = Path.Combine(directory, $"{StagingPrefix}{Ulid.NewUlid()}.db");
        try
        {
            new LedgerDatabase(_database, timeProvider).Write(_ => DatabaseBackup.Copy(_database, path, LockTimeout));
            return new DatabaseSnapshot(path);
        }
        catch (Exception exception)
        {
            DeleteQuietly(path);
            if (exception is IOException or UnauthorizedAccessException)
            {
                throw new StorageException(StorageError.BackupFailed, exception.Message, exception);
            }

            throw;
        }
    }

    /// <summary>寫出備份檔並重新讀取核對。目標不可以已經存在；失敗時不留下檔案。</summary>
    /// <returns>不見或已被改變、所以沒有放進備份的附件。</returns>
    public IReadOnlyList<string> Write(DatabaseSnapshot snapshot, string targetPath, BackupKey? key, string appVersion)
    {
        try
        {
            return BackupArchive.Write(snapshot.Path, snapshot.Sha256, _attachments, targetPath, key, appVersion, timeProvider.GetUtcNow());
        }
        catch (Exception exception)
        {
            DeleteQuietly(targetPath);
            if (exception is IOException or InvalidDataException or UnauthorizedAccessException or StorageException or SqliteException)
            {
                throw new StorageException(StorageError.BackupWriteFailed, exception.Message, exception);
            }

            throw;
        }
    }

    public static bool IsEncrypted(string path) => Guard(StorageError.BackupUnreadable, () => BackupArchive.IsEncrypted(path));

    /// <summary>取出並完整核對備份，舊版會升級。使用中的資料不會改變。</summary>
    /// <param name="path"><c>.ezbackup</c>，或 0.6.0 以前與升級、關帳、還原前自動產生的 <c>.db</c>。</param>
    /// <exception cref="StorageException">不能還原，原因見 <see cref="StorageError"/>。</exception>
    public StagedBackup Stage(string path, string? password)
    {
        CleanStaging();
        var staged = new StagedBackup(Path.Combine(directory, $"{StagingPrefix}{Ulid.NewUlid()}"));
        try
        {
            Guard(StorageError.BackupUnreadable, () =>
            {
                Directory.CreateDirectory(staged.AttachmentFolder);
                var manifest = BackupArchive.ExtractDatabase(path, password, staged.DatabasePath);
                staged.CreatedAt = manifest?.CreatedAt ?? File.GetLastWriteTimeUtc(path);
                staged.Summary = Prepare(staged.DatabasePath);

                var required = BackupArchive.ReadContent(staged.DatabasePath).Attachments;
                var extracted = manifest is null
                    ? new HashSet<string>()
                    : BackupArchive.ExtractAttachments(path, password, required, staged.AttachmentFolder);
                var missing = required.Where(file => !extracted.Contains(file.Name) && !BackupArchive.IsIntact(_attachments, file)).ToList();
                if (manifest is not null && missing.FirstOrDefault(file => manifest.Missing.All(known => known.Name != file.Name)) is { } unexpected)
                {
                    // 備份時沒有說缺少，代表備份檔不完整
                    throw new StorageException(StorageError.BackupDamaged, $"缺少 {unexpected.Name}");
                }

                staged.MissingAttachments = [.. missing.Select(file => file.OriginalName!)];
                return true;
            });
            return staged;
        }
        catch
        {
            staged.Dispose();
            throw;
        }
    }

    /// <summary>目前的帳務；還沒有設定公司，或資料庫不能使用時為 null。</summary>
    public LedgerSummary? Current() => Guard(StorageError.Unexpected, () => DatabaseRestore.Inspect(_database, LockTimeout).Summary);

    /// <summary>取代目前的帳務。失敗時資料庫維持原本的內容。</summary>
    public RestoreResult Restore(StagedBackup staged) => Guard(
        StorageError.RestoreFailed,
        () => DatabaseRestore.Apply(directory, staged.DatabasePath, staged.AttachmentFolder, timeProvider, LockTimeout));

    /// <summary>檢查取出的資料庫並升級到目前版本。</summary>
    private static LedgerSummary Prepare(string path)
    {
        // DatabaseInitializer 會把空白的檔案建立成新的資料庫，必須先確認它真的是本程式的資料庫
        using (var connection = DatabaseConnection.Open(path, SqliteOpenMode.ReadWrite, LockTimeout))
        {
            if (!DatabaseRestore.IsThisApplication(connection))
            {
                throw new StorageException(StorageError.BackupInvalid, "不是 EzAccounting 的資料庫");
            }
        }

        try
        {
            new DatabaseInitializer(Path.GetDirectoryName(path)!).Initialize();
        }
        catch (DatabaseStartupException exception)
        {
            throw new StorageException(
                exception.Error switch
                {
                    DatabaseStartupError.NewerVersion => StorageError.BackupNewer,
                    DatabaseStartupError.Corrupt => StorageError.BackupDamaged,
                    DatabaseStartupError.NotThisApplication or DatabaseStartupError.ScriptChanged => StorageError.BackupInvalid,
                    _ => StorageError.BackupUnreadable,
                },
                exception.Message,
                exception);
        }

        var (isUsable, summary) = DatabaseRestore.Inspect(path, LockTimeout);
        return isUsable
            ? summary ?? throw new StorageException(StorageError.BackupEmpty, "沒有公司資料")
            : throw new StorageException(StorageError.BackupDamaged, "資料庫無法使用");
    }

    /// <summary>清除上次中途結束時留下的暫存。只清一天以前的，避免動到另一份程式正在使用的。</summary>
    private void CleanStaging()
    {
        var limit = timeProvider.GetUtcNow().UtcDateTime.AddDays(-1);
        foreach (var entry in new DirectoryInfo(directory).EnumerateFileSystemInfos($"{StagingPrefix}*").Where(entry => entry.LastWriteTimeUtc < limit).ToList())
        {
            try
            {
                if (entry is DirectoryInfo folder)
                {
                    folder.Delete(recursive: true);
                }
                else
                {
                    entry.Delete();
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // 清不掉不影響這次操作
            }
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
            // 保留原本的錯誤原因；暫存檔名不會被當成備份
        }
    }

    private static T Guard<T>(StorageError otherwise, Func<T> action)
    {
        try
        {
            return action();
        }
        catch (Exception exception) when (exception is InvalidDataException or EndOfStreamException)
        {
            // ZIP 函式庫會延後讀取目錄，任何一次存取都可能發現損毀
            throw new StorageException(StorageError.BackupDamaged, exception.Message, exception);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new StorageException(otherwise, exception.Message, exception);
        }
        catch (SqliteException exception)
        {
            throw new StorageException(
                exception.SqliteErrorCode switch
                {
                    5 or 6 => StorageError.Busy,
                    11 or 26 when otherwise == StorageError.BackupUnreadable => StorageError.BackupDamaged,
                    _ => otherwise,
                },
                exception.Message,
                exception);
        }
    }
}
