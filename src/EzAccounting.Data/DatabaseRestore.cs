using System.Globalization;
using EzAccounting.Core;
using Microsoft.Data.Sqlite;

namespace EzAccounting.Data;

/// <summary>一份帳務資料的概況，還原前用來比較。</summary>
/// <param name="LastChangedAt">最後一次新增或過帳的時間。</param>
public sealed record LedgerSummary(
    string CompanyName, string? BusinessTaxId, int VoucherCount, int DocumentCount, int AttachmentCount, DateTimeOffset LastChangedAt);

/// <param name="PreviousPath">還原前的資料庫，可以用來復原；原本沒有帳務或已損毀時為 null。</param>
/// <param name="DamagedPath">原本的資料庫已損毀時，另外保留的位置。</param>
public sealed record RestoreResult(string? PreviousPath, string? DamagedPath);

/// <summary>檢查並取代使用中的資料庫。</summary>
internal static class DatabaseRestore
{
    /// <returns>無法使用時 <c>IsUsable</c> 為 false；還沒有設定公司時 <c>Summary</c> 為 null。</returns>
    public static (bool IsUsable, LedgerSummary? Summary) Inspect(string path, TimeSpan lockTimeout)
    {
        if (!File.Exists(path))
        {
            return (false, null);
        }

        try
        {
            // 可以寫入才能復原上次中斷時留下的交易
            using var connection = DatabaseConnection.Open(path, SqliteOpenMode.ReadWrite, lockTimeout);
            return IsThisApplication(connection) && DatabaseBackup.QuickCheck(connection) is null ? (true, Summarize(connection)) : (false, null);
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode is 1 or 11 or 26)
        {
            // 缺少資料表、內容損毀或不是 SQLite 檔案
            return (false, null);
        }
    }

    public static bool IsThisApplication(SqliteConnection connection) =>
        connection.Query("PRAGMA application_id", reader => reader.GetInt64(0)).Single() == DatabaseInitializer.ApplicationId;

    /// <summary>
    /// 先補上附件，再取代資料庫。取代是 SQLite 的一個交易，中途失敗或當機都會維持原本的內容。
    /// </summary>
    public static RestoreResult Apply(string directory, string stagedDatabase, string stagedAttachments, TimeProvider timeProvider, TimeSpan lockTimeout)
    {
        var database = Path.Combine(directory, DatabaseInitializer.FileName);
        var (isUsable, current) = Inspect(database, lockTimeout);
        var previous = current is null ? null : DatabaseBackup.Create(database, "before-restore", timeProvider, lockTimeout);

        var attachments = Path.Combine(directory, AttachmentStore.DirectoryName);
        Directory.CreateDirectory(attachments);
        foreach (var file in Directory.GetFiles(stagedAttachments))
        {
            AttachmentStore.Place(file, Path.Combine(attachments, Path.GetFileName(file)), Path.GetFileNameWithoutExtension(file));
        }

        if (isUsable)
        {
            Overwrite(stagedDatabase, database, lockTimeout);
            return new RestoreResult(previous, DamagedPath: null);
        }

        return new RestoreResult(PreviousPath: null, ReplaceFile(directory, stagedDatabase, database, timeProvider));
    }

    private static void Overwrite(string source, string target, TimeSpan lockTimeout)
    {
        var started = TimeProvider.System.GetTimestamp();
        while (true)
        {
            try
            {
                using var from = DatabaseConnection.Open(source, SqliteOpenMode.ReadOnly, lockTimeout);
                using var to = DatabaseConnection.Open(target, SqliteOpenMode.ReadWrite, lockTimeout);
                from.BackupDatabase(to);
                return;
            }
            catch (SqliteException exception) when (exception.SqliteErrorCode is 5 or 6 && TimeProvider.System.GetElapsedTime(started) < lockTimeout)
            {
                // 線上備份遇到鎖定時不會自己等待
                Thread.Sleep(100);
            }
        }
    }

    /// <summary>無法在損毀的檔案上建立交易，因此另外保留它，再用新的檔案取代。</summary>
    /// <returns>損毀的檔案保留在哪裡；原本沒有檔案時為 null。</returns>
    private static string? ReplaceFile(string directory, string stagedDatabase, string database, TimeProvider timeProvider)
    {
        string? kept = null;
        if (File.Exists(database))
        {
            var folder = Path.Combine(directory, DatabaseBackup.DirectoryName);
            Directory.CreateDirectory(folder);
            var name = $"damaged-{timeProvider.GetLocalNow().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}-{Ulid.NewUlid()}.db";
            kept = Path.Combine(folder, name);
            File.Copy(database, kept);
            foreach (var suffix in SideFiles.Where(suffix => File.Exists(database + suffix)))
            {
                File.Copy(database + suffix, kept + suffix);
            }
        }

        var partial = Path.Combine(directory, $"{Ulid.NewUlid()}.partial");
        try
        {
            File.Copy(stagedDatabase, partial);

            // 一定要先移走舊的日誌：留著時 SQLite 會把它回寫到新的資料庫，造成損毀
            foreach (var suffix in SideFiles)
            {
                File.Delete(database + suffix);
            }

            File.Move(partial, database, overwrite: true);
            return kept;
        }
        finally
        {
            File.Delete(partial);
        }
    }

    private static readonly string[] SideFiles = ["-journal", "-wal", "-shm"];

    private static LedgerSummary? Summarize(SqliteConnection connection)
    {
        if (CompanyStore.Find(connection) is not { } company)
        {
            return null;
        }

        return connection.Query(
            """
            SELECT (SELECT count(*) FROM voucher),
                   (SELECT count(*) FROM tax_document WHERE removed_at_utc IS NULL),
                   (SELECT count(*) FROM attachment WHERE removed_at_utc IS NULL),
                   (SELECT max(changed_at) FROM (
                        SELECT max(created_at_utc) AS changed_at FROM company
                        UNION ALL SELECT max(created_at_utc) FROM voucher
                        UNION ALL SELECT max(posted_at_utc) FROM voucher
                        UNION ALL SELECT max(closed_at_utc) FROM accounting_period
                        UNION ALL SELECT max(created_at_utc) FROM tax_document
                        UNION ALL SELECT max(removed_at_utc) FROM tax_document
                        UNION ALL SELECT max(added_at_utc) FROM attachment
                        UNION ALL SELECT max(generated_at_utc) FROM vat_return
                        UNION ALL SELECT max(filed_at_utc) FROM vat_return
                        UNION ALL SELECT max(cancelled_at_utc) FROM vat_return
                        UNION ALL SELECT max(completed_at_utc) FROM task_step))
            """,
            reader => new LedgerSummary(
                company.Name, company.BusinessTaxId, reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2),
                DateTimeOffset.Parse(reader.GetString(3), CultureInfo.InvariantCulture))).Single();
    }
}
