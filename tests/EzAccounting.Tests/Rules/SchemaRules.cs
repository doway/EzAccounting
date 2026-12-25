using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace EzAccounting.Tests.Rules;

/// <summary>檢查升級腳本與實際建立的資料庫結構，規則見 specs/001-app-skeleton/contracts/storage.md。</summary>
internal static partial class SchemaRules
{
    /// <summary>檢查腳本文字，不含註解。</summary>
    public static IReadOnlyList<string> ScriptViolations(string name, string sql)
    {
        var code = Comment().Replace(sql, " ");
        return [.. ForbiddenInScript().Matches(code)
            .Select(match => $"{name} 不可使用 {Whitespace().Replace(match.Value, " ").ToUpperInvariant()}")
            .Distinct()];
    }

    public static IReadOnlyList<string> SchemaViolations(SqliteConnection connection)
    {
        var tables = Read(
            connection,
            "SELECT name, strict FROM pragma_table_list WHERE schema = 'main' AND type = 'table' AND name NOT LIKE 'sqlite~_%' ESCAPE '~'",
            reader => (Name: reader.GetString(0), Strict: reader.GetInt64(1) == 1));
        return [.. tables.SelectMany(table => TableViolations(connection, table.Name, table.Strict))];
    }

    private static IEnumerable<string> TableViolations(SqliteConnection connection, string table, bool strict)
    {
        if (!strict)
        {
            yield return $"{table} 不是 STRICT 資料表";
        }

        var columns = Read(
            connection,
            "SELECT name, type, dflt_value IS NOT NULL, pk FROM pragma_table_xinfo($table)",
            reader => (Name: reader.GetString(0), Type: reader.GetString(1), HasDefault: reader.GetBoolean(2), Key: reader.GetInt64(3) > 0),
            table);

        foreach (var column in columns.Where(column => column.Type is not ("BLOB" or "INTEGER" or "INT" or "TEXT")))
        {
            yield return $"{table}.{column.Name} 的型別 {column.Type} 不允許";
        }

        var keys = columns.Where(column => column.Key).ToList();
        if (keys.Count != 1)
        {
            yield return $"{table} 的主鍵必須剛好一欄，實際為 {keys.Count} 欄";
            yield break;
        }

        var key = keys[0];
        // STRICT 資料表的主鍵一定不可為 NULL，不必另外檢查
        if (key.Type != "BLOB")
        {
            yield return $"{table}.{key.Name} 主鍵必須是 BLOB";
        }

        if (key.HasDefault)
        {
            yield return $"{table}.{key.Name} 主鍵不可有 DEFAULT";
        }

        var definition = Read(connection, "SELECT sql FROM sqlite_schema WHERE type = 'table' AND name = $table", reader => reader.GetString(0), table).Single();
        if (!Whitespace().Replace(definition, "").Contains($"CHECK(length({key.Name})=16)", StringComparison.OrdinalIgnoreCase))
        {
            yield return $"{table}.{key.Name} 主鍵缺少 CHECK (length({key.Name}) = 16)";
        }
    }

    private static List<T> Read<T>(SqliteConnection connection, string sql, Func<SqliteDataReader, T> read, string? table = null)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        if (table is not null)
        {
            command.Parameters.AddWithValue("$table", table);
        }

        using var reader = command.ExecuteReader();
        var rows = new List<T>();
        while (reader.Read())
        {
            rows.Add(read(reader));
        }

        return rows;
    }

    [GeneratedRegex(@"--[^\n]*|/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comment();

    // 觸發器的 BEGIN … END 可以使用，因此只擋下會開始或結束交易的寫法
    [GeneratedRegex(
        @"\b(COMMIT|ROLLBACK|END\s+TRANSACTION|SAVEPOINT|BEGIN\s+(TRANSACTION|DEFERRED|IMMEDIATE|EXCLUSIVE)|VACUUM|ATTACH|DETACH|AUTOINCREMENT|randomblob)\b|\bBEGIN\s*;",
        RegexOptions.IgnoreCase)]
    private static partial Regex ForbiddenInScript();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
