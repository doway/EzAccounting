using EzAccounting.Core;
using Microsoft.Data.Sqlite;

namespace EzAccounting.Data;

/// <param name="BackupPath">這次啟動有升級既有資料庫時，升級前的備份檔。</param>
public sealed record DatabaseReady(string DatabasePath, int Version, string? BackupPath);

/// <summary>
/// 啟動時建立、檢查並升級資料庫。所有待執行的腳本在同一個交易內完成，
/// 失敗時資料庫維持原本的內容。流程見 specs/001-app-skeleton/data-model.md。
/// </summary>
public sealed class DatabaseInitializer
{
    public const string FileName = "ezaccounting.db";
    public const string BackupDirectoryName = DatabaseBackup.DirectoryName;

    internal const int ApplicationId = 0x455A4143;

    private readonly string _directory;
    private readonly string _path;
    private readonly IReadOnlyList<MigrationScript> _scripts;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _lockTimeout;

    public DatabaseInitializer(string directory)
        : this(directory, MigrationScript.LoadEmbedded())
    {
    }

    internal DatabaseInitializer(
        string directory,
        IReadOnlyList<MigrationScript> scripts,
        TimeProvider? timeProvider = null,
        TimeSpan? lockTimeout = null)
    {
        _directory = directory;
        _path = Path.Combine(directory, FileName);
        _scripts = scripts;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _lockTimeout = lockTimeout ?? TimeSpan.FromSeconds(10);
    }

    /// <exception cref="DatabaseStartupException">資料庫無法就緒；此時既有的資料庫沒有被修改。</exception>
    public DatabaseReady Initialize()
    {
        EnsureWritable();
        try
        {
            using var connection = DatabaseConnection.Open(_path, SqliteOpenMode.ReadWriteCreate, _lockTimeout);
            int version;

            // 檢查由多個查詢組成，必須在同一個讀取交易內，否則另一份程式可能剛好在中間完成建立或升級
            using (connection.BeginTransaction(deferred: true))
            {
                version = ReadVersion(connection);
            }

            return version == _scripts.Count ? new DatabaseReady(_path, version, BackupPath: null) : Upgrade(connection);
        }
        catch (SqliteException exception)
        {
            throw Translate(exception, DatabaseStartupError.Corrupt);
        }
    }

    private void EnsureWritable()
    {
        try
        {
            Directory.CreateDirectory(_directory);

            // 用另一個檔案測試能否寫入。不可直接開啟資料庫檔：關閉時會連帶釋放 SQLite 的檔案鎖
            var probe = Path.Combine(_directory, $".write-test-{Ulid.NewUlid()}");
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
            }

            if (File.Exists(_path) && new FileInfo(_path).IsReadOnly)
            {
                throw new DatabaseStartupException(DatabaseStartupError.AccessDenied, $"檔案是唯讀的：{_path}");
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new DatabaseStartupException(DatabaseStartupError.AccessDenied, exception.Message, exception);
        }
    }

    /// <summary>確認是本程式的資料庫、沒有損毀、版本與指紋相符，並回傳目前版本。全新的檔案為 0。</summary>
    private int ReadVersion(SqliteConnection connection)
    {
        var applicationId = Scalar<long>(connection, "PRAGMA application_id");
        if (applicationId != ApplicationId)
        {
            return applicationId == 0 && Scalar<long>(connection, "SELECT count(*) FROM sqlite_schema") == 0
                ? 0
                : throw new DatabaseStartupException(DatabaseStartupError.NotThisApplication, $"application_id = {applicationId}");
        }

        EnsureNotCorrupt(connection);

        var applied = new List<(long Version, string Checksum)>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT version, checksum FROM schema_migration ORDER BY version";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                applied.Add((reader.GetInt64(0), reader.GetString(1)));
            }
        }

        if (applied.Count > _scripts.Count)
        {
            throw new DatabaseStartupException(
                DatabaseStartupError.NewerVersion, $"資料庫版本 {applied[^1].Version}，程式支援到 {_scripts.Count}");
        }

        for (var i = 0; i < applied.Count; i++)
        {
            if (applied[i] != (_scripts[i].Version, _scripts[i].Checksum))
            {
                throw new DatabaseStartupException(
                    DatabaseStartupError.ScriptChanged, $"升級腳本 {_scripts[i].Version:0000}_{_scripts[i].Name} 的指紋不符");
            }
        }

        return applied.Count;
    }

    private DatabaseReady Upgrade(SqliteConnection connection)
    {
        // 重建資料表的腳本需要暫時關閉外鍵檢查；這個設定在交易內無效，必須先執行
        connection.Execute("PRAGMA foreign_keys = OFF");

        // 立即取得寫入鎖，再重讀版本：另一份程式可能剛完成升級
        using var transaction = connection.BeginTransaction(deferred: false);
        var version = ReadVersion(connection);
        if (version == _scripts.Count)
        {
            return new DatabaseReady(_path, version, BackupPath: null);
        }

        // 持有寫入鎖但尚未寫入，此時的備份必定等於升級前的內容
        var backupPath = version > 0 ? Backup(version) : null;
        try
        {
            foreach (var script in _scripts.Skip(version))
            {
                ExecuteScript(connection, script.Sql);
                Record(connection, script);
            }

            using (var check = connection.CreateCommand())
            {
                check.CommandText = "PRAGMA foreign_key_check";
                using var violations = check.ExecuteReader();
                if (violations.Read())
                {
                    throw new DatabaseStartupException(
                        DatabaseStartupError.MigrationFailed, $"升級後資料表 {violations.GetString(0)} 有對應不到的資料");
                }
            }

            transaction.Commit();
        }
        catch (SqliteException exception)
        {
            throw Translate(exception, DatabaseStartupError.MigrationFailed);
        }

        return new DatabaseReady(_path, _scripts.Count, backupPath);
    }

    private void Record(SqliteConnection connection, MigrationScript script)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO schema_migration (id, version, name, checksum, applied_at_utc)
            VALUES ($id, $version, $name, $checksum, $appliedAt)
            """;
        command.Parameters.AddWithValue("$id", Ulid.NewUlid().ToByteArray());
        command.Parameters.AddWithValue("$version", script.Version);
        command.Parameters.AddWithValue("$name", script.Name);
        command.Parameters.AddWithValue("$checksum", script.Checksum);
        command.Parameters.AddWithValue("$appliedAt", _timeProvider.UtcText());
        command.ExecuteNonQuery();
    }

    private string Backup(int version)
    {
        try
        {
            return DatabaseBackup.Create(_path, $"v{version}", _timeProvider, _lockTimeout);
        }
        catch (StorageException exception)
        {
            throw new DatabaseStartupException(DatabaseStartupError.BackupFailed, exception.Message, exception);
        }
    }

    private static void EnsureNotCorrupt(SqliteConnection connection)
    {
        if (DatabaseBackup.QuickCheck(connection) is { } problem)
        {
            throw new DatabaseStartupException(DatabaseStartupError.Corrupt, problem);
        }
    }

    private static T Scalar<T>(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (T)command.ExecuteScalar()!;
    }

    /// <summary>
    /// 執行整支腳本，逐一讀完每個結果。不可改用 ExecuteNonQuery：
    /// 腳本中只要有語句回傳資料列，它就會默默忽略後面語句的錯誤。
    /// </summary>
    private static void ExecuteScript(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        do
        {
            while (reader.Read())
            {
            }
        }
        while (reader.NextResult());
    }

    /// <summary>錯誤代碼見 https://www.sqlite.org/rescode.html</summary>
    private static DatabaseStartupException Translate(SqliteException exception, DatabaseStartupError otherwise) =>
        new(
            exception.SqliteErrorCode switch
            {
                5 or 6 => DatabaseStartupError.Busy,
                8 or 10 or 14 => DatabaseStartupError.AccessDenied,
                11 or 26 => DatabaseStartupError.Corrupt,
                13 => DatabaseStartupError.DiskFull,
                _ => otherwise,
            },
            exception.Message,
            exception);
}
