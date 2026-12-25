using System.Globalization;
using EzAccounting.Core;
using Microsoft.Data.Sqlite;

namespace EzAccounting.Data;

/// <summary>把資料庫完整複製到同一個資料夾的 <c>Backups</c>。</summary>
internal static class DatabaseBackup
{
    public const string DirectoryName = "Backups";

    /// <summary>
    /// 先寫到暫存檔名，通過檢查才改成正式檔名，避免留下看似完整的半成品。
    /// 呼叫端應該已持有寫入鎖但尚未寫入，備份才會等於當下的內容。
    /// </summary>
    /// <param name="label">檔名中說明備份原因的部分，例如 <c>v1</c>。</param>
    /// <returns>備份檔的完整路徑。</returns>
    /// <exception cref="StorageException">無法完成備份；不會留下正式檔名的檔案。</exception>
    public static string Create(string databasePath, string label, TimeProvider timeProvider, TimeSpan lockTimeout)
    {
        var directory = Path.Combine(Path.GetDirectoryName(databasePath)!, DirectoryName);
        var partial = Path.Combine(directory, $"{Ulid.NewUlid()}.partial");
        try
        {
            Directory.CreateDirectory(directory);

            Copy(databasePath, partial, lockTimeout);

            var name = $"ezaccounting-{label}-{timeProvider.GetLocalNow().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}";
            var path = Path.Combine(directory, $"{name}.db");
            for (var i = 2; File.Exists(path); i++)
            {
                path = Path.Combine(directory, $"{name}-{i}.db");
            }

            File.Move(partial, path, overwrite: false);
            return path;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SqliteException or StorageException)
        {
            TryDelete(partial);
            throw new StorageException(StorageError.BackupFailed, exception.Message, exception);
        }
    }

    /// <summary>複製到新的檔案並檢查。呼叫端應該已持有寫入鎖但尚未寫入。</summary>
    public static void Copy(string databasePath, string targetPath, TimeSpan lockTimeout)
    {
        // 必須用另一個連線當來源：SQLite 不能從正在寫入交易中的連線備份
        using var source = DatabaseConnection.Open(databasePath, SqliteOpenMode.ReadOnly, lockTimeout);
        using var target = DatabaseConnection.Open(targetPath, SqliteOpenMode.ReadWriteCreate, lockTimeout);
        source.BackupDatabase(target);
        if (QuickCheck(target) is { } problem)
        {
            throw new StorageException(StorageError.BackupFailed, problem);
        }
    }

    /// <returns>沒有問題時為 null。</returns>
    public static string? QuickCheck(SqliteConnection connection)
    {
        var result = connection.Query("PRAGMA quick_check(1)", reader => reader.GetString(0)).Single();
        return result == "ok" ? null : result;
    }

    private static void TryDelete(string partial)
    {
        try
        {
            File.Delete(partial);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // 清不掉暫存檔不影響資料，保留原本的錯誤原因
        }
    }
}
