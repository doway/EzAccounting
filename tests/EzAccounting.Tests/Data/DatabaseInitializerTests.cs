using System.Runtime.Versioning;
using EzAccounting.Data;
using Microsoft.Data.Sqlite;

namespace EzAccounting.Tests.Data;

public sealed class DatabaseInitializerTests : IDisposable
{
    private static readonly MigrationScript First = MigrationScript.LoadEmbedded()[0];
    private static readonly MigrationScript Second = new(2, "note", "CREATE TABLE note (id BLOB NOT NULL PRIMARY KEY, body TEXT NOT NULL) STRICT;");
    private static readonly MigrationScript Third = new(3, "note_tag", "ALTER TABLE note ADD COLUMN tag TEXT;");

    private readonly TestDirectory _directory = new();

    private string DatabasePath => _directory.File(DatabaseInitializer.FileName);

    private string BackupDirectory => _directory.File(DatabaseInitializer.BackupDirectoryName);

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void 第一次啟動時自動建立資料庫且不產生備份()
    {
        var ready = new DatabaseInitializer(_directory.File("還沒有 的資料夾")).Initialize();

        Assert.Equal(MigrationScript.LoadEmbedded().Count, ready.Version);
        Assert.True(File.Exists(ready.DatabasePath));
        Assert.Null(ready.BackupPath);
        Assert.False(Directory.Exists(_directory.File("還沒有 的資料夾/Backups")));
    }

    [Fact]
    public void 記錄每支腳本的版本名稱指紋與時間()
    {
        Initialize(First, Second);

        var rows = Query("SELECT version, name, checksum, applied_at_utc, length(id) FROM schema_migration ORDER BY id");

        Assert.Equal(["1", "schema_migration", First.Checksum], rows[0].Take(3));
        Assert.Equal(["2", "note", Second.Checksum], rows[1].Take(3));
        Assert.All(rows, row => Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$", row[3]));
        Assert.All(rows, row => Assert.Equal("16", row[4]));
    }

    [Fact]
    public void 已是最新版時不變更檔案也不產生備份()
    {
        Initialize(First, Second);
        var before = File.ReadAllBytes(DatabasePath);

        var ready = Initialize(First, Second);

        Assert.Equal(2, ready.Version);
        Assert.Null(ready.BackupPath);
        Assert.Equal(before, File.ReadAllBytes(DatabasePath));
        Assert.Equal([DatabasePath], Directory.GetFileSystemEntries(_directory.Path));
    }

    [Fact]
    public void 升級時保留原有資料並備份升級前的內容()
    {
        CreateVersion2WithNote();
        var before = Query("SELECT hex(id), body FROM note");

        var ready = Initialize(First, Second, Third);

        Assert.Equal(3, ready.Version);
        Assert.Equal(before, Query("SELECT hex(id), body FROM note"));
        Assert.Equal(["id", "body", "tag"], Query("SELECT name FROM pragma_table_info('note')").Select(row => row[0]));

        Assert.Equal(ready.BackupPath, Assert.Single(Directory.GetFiles(BackupDirectory)));
        Assert.Matches(@"^ezaccounting-v2-\d{8}-\d{6}\.db$", Path.GetFileName(ready.BackupPath));
        Assert.Equal(before, Query("SELECT hex(id), body FROM note", ready.BackupPath));
        Assert.Equal([["2"]], Query("SELECT max(version) FROM schema_migration", ready.BackupPath));
    }

    [Fact]
    public void 同一秒內的備份不會互相覆蓋()
    {
        var clock = new FixedClock();
        CreateVersion2WithNote();
        var original = File.ReadAllBytes(DatabasePath);

        var first = Initialize(clock, First, Second, Third).BackupPath!;
        File.WriteAllBytes(DatabasePath, original);
        var second = Initialize(clock, First, Second, Third).BackupPath!;

        Assert.EndsWith("-2.db", second);
        Assert.Equal(new[] { first, second }.Order(), Directory.GetFiles(BackupDirectory).Order());
    }

    [Fact]
    public void 升級途中失敗時完全復原()
    {
        CreateVersion2WithNote();
        var before = File.ReadAllBytes(DatabasePath);
        var broken = new MigrationScript(4, "broken", "DELETE FROM note; CREATE TABLE extra (id BLOB) STRICT; SELECT * FROM missing;");

        var exception = Fails(DatabaseStartupError.MigrationFailed, First, Second, Third, broken);

        Assert.Contains("missing", exception.Message);
        Assert.Equal(before, File.ReadAllBytes(DatabasePath));
        Assert.Equal([["2"]], Query("SELECT max(version) FROM schema_migration"));

        // 修好腳本後可以直接重試
        Assert.Equal(3, Initialize(First, Second, Third).Version);
    }

    [Fact]
    public void 腳本中間有查詢時後面的錯誤也會被發現()
    {
        CreateVersion2WithNote();
        var before = File.ReadAllBytes(DatabasePath);
        var broken = new MigrationScript(3, "broken", "DELETE FROM note; SELECT 1; INSERT INTO note (id, body) VALUES (x'01', NULL);");

        Fails(DatabaseStartupError.MigrationFailed, First, Second, broken);

        Assert.Equal(before, File.ReadAllBytes(DatabasePath));
    }

    [Fact]
    public void 第一次建立失敗後可以重試()
    {
        var broken = new MigrationScript(2, "broken", "SELECT * FROM missing;");
        Fails(DatabaseStartupError.MigrationFailed, First, broken);

        Assert.Equal(2, Initialize(First, Second).Version);
    }

    [Fact]
    public void 升級後外鍵對應不到資料時復原()
    {
        CreateVersion2WithNote();
        var before = File.ReadAllBytes(DatabasePath);
        var orphan = new MigrationScript(3, "orphan", """
            CREATE TABLE child (id BLOB NOT NULL PRIMARY KEY, note_id BLOB NOT NULL REFERENCES note (id)) STRICT;
            INSERT INTO child VALUES (x'01', x'02');
            """);

        Fails(DatabaseStartupError.MigrationFailed, First, Second, orphan);

        Assert.Equal(before, File.ReadAllBytes(DatabasePath));
    }

    [Fact]
    public void 磁碟空間不足時復原()
    {
        CreateVersion2WithNote();
        var before = File.ReadAllBytes(DatabasePath);

        // 限制檔案頁數，SQLite 會回報與磁碟已滿相同的錯誤
        var tooLarge = new MigrationScript(3, "too_large", """
            PRAGMA max_page_count = 10;
            CREATE TABLE filler (body BLOB NOT NULL) STRICT;
            INSERT INTO filler VALUES (zeroblob(1000000));
            """);

        Fails(DatabaseStartupError.DiskFull, First, Second, tooLarge);

        Assert.Equal(before, File.ReadAllBytes(DatabasePath));
    }

    [Fact]
    public void 腳本內容被改過時拒絕開啟()
    {
        CreateVersion2WithNote();
        var before = File.ReadAllBytes(DatabasePath);

        Fails(DatabaseStartupError.ScriptChanged, First, Second with { Sql = Second.Sql + " -- 改過" }, Third);

        Assert.Equal(before, File.ReadAllBytes(DatabasePath));
        Assert.False(Directory.Exists(BackupDirectory));
    }

    [Fact]
    public void 腳本只有換行格式不同時指紋相同() =>
        Assert.Equal(First.Checksum, (First with { Sql = First.Sql.ReplaceLineEndings("\r\n") }).Checksum);

    [Fact]
    public void 資料庫比程式新時拒絕開啟且不變更()
    {
        Initialize(First, Second, Third);
        var before = File.ReadAllBytes(DatabasePath);

        Fails(DatabaseStartupError.NewerVersion, First, Second);

        Assert.Equal(before, File.ReadAllBytes(DatabasePath));
    }

    [Fact]
    public void 不是資料庫的檔案會拒絕且不覆蓋()
    {
        File.WriteAllText(DatabasePath, string.Concat(Enumerable.Repeat("這是一個文字檔。", 200)));
        var before = File.ReadAllBytes(DatabasePath);

        Fails(DatabaseStartupError.Corrupt, First);

        Assert.Equal(before, File.ReadAllBytes(DatabasePath));
    }

    [Fact]
    public void 內容損毀的資料庫會拒絕且不變更()
    {
        CreateVersion2WithNote();
        var bytes = File.ReadAllBytes(DatabasePath);
        Array.Fill(bytes, (byte)0xFF, 4096, bytes.Length - 4096);
        File.WriteAllBytes(DatabasePath, bytes);

        Fails(DatabaseStartupError.Corrupt, First, Second, Third);

        Assert.Equal(bytes, File.ReadAllBytes(DatabasePath));
    }

    [Fact]
    public void 其他程式的資料庫會拒絕且不變更()
    {
        using (var connection = Open(DatabasePath, SqliteOpenMode.ReadWriteCreate))
        {
            Execute(connection, "CREATE TABLE other (name TEXT)");
        }

        var before = File.ReadAllBytes(DatabasePath);

        Fails(DatabaseStartupError.NotThisApplication, First);

        Assert.Equal(before, File.ReadAllBytes(DatabasePath));
    }

    [Fact]
    public void 無法備份時不升級()
    {
        CreateVersion2WithNote();
        var before = File.ReadAllBytes(DatabasePath);
        File.WriteAllText(BackupDirectory, "同名的檔案，讓備份資料夾無法建立");

        Fails(DatabaseStartupError.BackupFailed, First, Second, Third);

        Assert.Equal(before, File.ReadAllBytes(DatabasePath));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void 資料夾無法寫入時拒絕()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var readOnly = _directory.File("唯讀");
        Directory.CreateDirectory(readOnly);
        File.SetUnixFileMode(readOnly, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            var exception = Assert.Throws<DatabaseStartupException>(() => new DatabaseInitializer(readOnly).Initialize());
            Assert.Equal(DatabaseStartupError.AccessDenied, exception.Error);
        }
        finally
        {
            File.SetUnixFileMode(readOnly, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void 資料庫檔案唯讀時拒絕()
    {
        Initialize(First);
        File.SetAttributes(DatabasePath, FileAttributes.ReadOnly);
        try
        {
            Fails(DatabaseStartupError.AccessDenied, First);
        }
        finally
        {
            File.SetAttributes(DatabasePath, FileAttributes.Normal);
        }
    }

    [Fact]
    public async Task 同時啟動多份程式時只升級一次()
    {
        CreateVersion2WithNote();

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => Initialize(First, Second, Third))));

        Assert.All(results, ready => Assert.Equal(3, ready.Version));
        Assert.Single(results, ready => ready.BackupPath is not null);
        Assert.Equal([["1"], ["2"], ["3"]], Query("SELECT version FROM schema_migration ORDER BY version"));
        Assert.Single(Directory.GetFiles(BackupDirectory));
    }

    [Fact]
    public async Task 同時第一次啟動時不會誤判成別的資料庫()
    {
        // 時機很短，重複多次才會碰到「另一份剛好建立完成」的瞬間；等待鎖的時間多半閒置，因此分批平行執行
        foreach (var batch in Enumerable.Range(0, 200).Chunk(20))
        {
            var results = await Task.WhenAll(batch.SelectMany(i => Enumerable.Repeat(_directory.File($"第 {i} 次"), 3)).Select(directory =>
                Task.Factory.StartNew(
                    () => new DatabaseInitializer(directory, [First, Second]).Initialize(),
                    TestContext.Current.CancellationToken,
                    TaskCreationOptions.LongRunning,
                    TaskScheduler.Default)));

            Assert.All(results, ready => Assert.Equal((2, null), (ready.Version, ready.BackupPath)));
        }
    }

    [Fact]
    public void 另一份程式一直占用時逾時並可重試()
    {
        CreateVersion2WithNote();
        using (var other = Open(DatabasePath, SqliteOpenMode.ReadWrite))
        using (other.BeginTransaction(deferred: false))
        {
            Fails(DatabaseStartupError.Busy, First, Second, Third);
        }

        Assert.Equal(3, Initialize(First, Second, Third).Version);
    }

    [Fact]
    public void 每個連線都啟用外鍵檢查()
    {
        using var connection = DatabaseConnection.Open(DatabasePath, SqliteOpenMode.ReadWriteCreate, TimeSpan.FromSeconds(1));
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA foreign_keys";

        Assert.Equal(1L, command.ExecuteScalar());
    }

    [Theory]
    [InlineData("Migrations/1_name.sql")]
    [InlineData("Migrations/0001_Name.sql")]
    [InlineData("Migrations/0001.sql")]
    public void 拒絕不合規定的腳本檔名(string path) =>
        Assert.Throws<InvalidOperationException>(() => MigrationScript.Parse(path, ""));

    [Fact]
    public void 拒絕不連續的腳本編號()
    {
        Assert.Throws<InvalidOperationException>(() => MigrationScript.InOrder([First, Third]));
        Assert.Throws<InvalidOperationException>(() => MigrationScript.InOrder([First, Second, Second with { Name = "duplicate" }]));
    }

    private DatabaseReady Initialize(params MigrationScript[] scripts) => Initialize(TimeProvider.System, scripts);

    private DatabaseReady Initialize(TimeProvider clock, params MigrationScript[] scripts) =>
        new DatabaseInitializer(_directory.Path, scripts, clock, TimeSpan.FromSeconds(10)).Initialize();

    private DatabaseStartupException Fails(DatabaseStartupError expected, params MigrationScript[] scripts)
    {
        var exception = Assert.Throws<DatabaseStartupException>(
            () => new DatabaseInitializer(_directory.Path, scripts, lockTimeout: TimeSpan.FromSeconds(1)).Initialize());
        Assert.Equal(expected, exception.Error);
        return exception;
    }

    private void CreateVersion2WithNote()
    {
        Initialize(First, Second);
        using var connection = Open(DatabasePath, SqliteOpenMode.ReadWrite);
        Execute(connection, "INSERT INTO note (id, body) VALUES (x'00112233445566778899AABBCCDDEEFF', '重要資料')");
    }

    private List<string[]> Query(string sql, string? path = null)
    {
        using var connection = Open(path ?? DatabasePath, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        var rows = new List<string[]>();
        while (reader.Read())
        {
            rows.Add([.. Enumerable.Range(0, reader.FieldCount).Select(reader.GetString)]);
        }

        return rows;
    }

    private static SqliteConnection Open(string path, SqliteOpenMode mode) =>
        DatabaseConnection.Open(path, mode, TimeSpan.FromSeconds(5));

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 25, 8, 0, 0, TimeSpan.Zero);
    }
}
