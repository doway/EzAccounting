using EzAccounting.Data;
using Microsoft.Data.Sqlite;

namespace EzAccounting.Tests.Rules;

public sealed class SchemaRulesTests : IDisposable
{
    private const string Key = "id BLOB NOT NULL PRIMARY KEY CHECK (length(id) = 16)";

    private readonly TestDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void 升級腳本沒有禁用的語法()
    {
        var scripts = MigrationScript.LoadEmbedded();

        Assert.Equal(RepositoryFiles.Sources("Data", "*.sql").Count, scripts.Count);
        Assert.Empty(scripts.SelectMany(script => SchemaRules.ScriptViolations(script.Name, script.Sql)));
    }

    [Fact]
    public void 實際建立的資料庫符合憲章()
    {
        var ready = new DatabaseInitializer(_directory.Path).Initialize();
        using var connection = DatabaseConnection.Open(ready.DatabasePath, SqliteOpenMode.ReadOnly, TimeSpan.FromSeconds(1));

        Assert.Empty(SchemaRules.SchemaViolations(connection));
    }

    [Theory]
    [InlineData("COMMIT;")]
    [InlineData("rollback;")]
    [InlineData("BEGIN TRANSACTION;")]
    [InlineData("BEGIN IMMEDIATE;")]
    [InlineData("BEGIN;")]
    [InlineData("END TRANSACTION;")]
    [InlineData("SAVEPOINT a;")]
    [InlineData("VACUUM;")]
    [InlineData("ATTACH 'other.db' AS other;")]
    [InlineData("CREATE TABLE a (id INTEGER PRIMARY KEY AUTOINCREMENT);")]
    [InlineData("CREATE TABLE a (id BLOB PRIMARY KEY DEFAULT (randomblob(16)));")]
    public void 抓得到腳本禁用的語法(string sql) => Assert.NotEmpty(SchemaRules.ScriptViolations("sample", sql));

    [Fact]
    public void 腳本的註解與觸發器不會被誤判() =>
        Assert.Empty(SchemaRules.ScriptViolations("sample", """
            -- 這裡不使用 COMMIT 與 AUTOINCREMENT
            /* ROLLBACK
               也只是註解 */
            CREATE TRIGGER no_delete BEFORE DELETE ON a
            BEGIN
                SELECT RAISE(ABORT, '不可刪除');
            END;
            """));

    [Theory]
    [InlineData($"CREATE TABLE a ({Key})", "a 不是 STRICT 資料表")]
    [InlineData($"CREATE TABLE a ({Key}, amount REAL) STRICT", "a.amount 的型別 REAL 不允許")]
    [InlineData($"CREATE TABLE a ({Key}, amount ANY) STRICT", "a.amount 的型別 ANY 不允許")]
    [InlineData("CREATE TABLE a (id BLOB NOT NULL PRIMARY KEY) STRICT", "a.id 主鍵缺少 CHECK (length(id) = 16)")]
    [InlineData("CREATE TABLE a (id TEXT NOT NULL PRIMARY KEY CHECK (length(id) = 16)) STRICT", "a.id 主鍵必須是 BLOB")]
    [InlineData("CREATE TABLE a (id BLOB NOT NULL PRIMARY KEY DEFAULT x'00' CHECK (length(id) = 16)) STRICT", "a.id 主鍵不可有 DEFAULT")]
    [InlineData("CREATE TABLE a (name TEXT) STRICT", "a 的主鍵必須剛好一欄，實際為 0 欄")]
    [InlineData("CREATE TABLE a (x BLOB NOT NULL, y BLOB NOT NULL, PRIMARY KEY (x, y)) STRICT", "a 的主鍵必須剛好一欄，實際為 2 欄")]
    public void 抓得到不符合憲章的資料表(string sql, string expected)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();

        Assert.Equal([expected], SchemaRules.SchemaViolations(connection));
    }
}
