using System.Globalization;
using EzAccounting.Core;
using Microsoft.Data.Sqlite;

namespace EzAccounting.Data;

/// <summary>執行固定 SQL 加參數的共用寫法，以及欄位與程式型別的換算。</summary>
internal static class SqliteExtensions
{
    public static int Execute(this SqliteConnection connection, string sql, params (string Name, object? Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        Bind(command, parameters);
        return command.ExecuteNonQuery();
    }

    public static List<T> Query<T>(
        this SqliteConnection connection, string sql, Func<SqliteDataReader, T> read, params (string Name, object? Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        Bind(command, parameters);
        using var reader = command.ExecuteReader();
        var rows = new List<T>();
        while (reader.Read())
        {
            rows.Add(read(reader));
        }

        return rows;
    }

    public static Ulid GetUlid(this SqliteDataReader reader, int column) => Ulid.FromBytes(reader.GetFieldValue<byte[]>(column));

    public static Ulid? GetUlidOrNull(this SqliteDataReader reader, int column) => reader.IsDBNull(column) ? null : reader.GetUlid(column);

    public static string? GetStringOrNull(this SqliteDataReader reader, int column) => reader.IsDBNull(column) ? null : reader.GetString(column);

    public static DateOnly GetDate(this SqliteDataReader reader, int column) =>
        DateOnly.ParseExact(reader.GetString(column), "yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static DateOnly? GetDateOrNull(this SqliteDataReader reader, int column) => reader.IsDBNull(column) ? null : reader.GetDate(column);

    public static decimal GetTwd(this SqliteDataReader reader, int column) => MinorUnits.ToAmount(reader.GetInt64(column), Currency.Twd);

    /// <summary>系統時間的存放格式，一律是 UTC。</summary>
    public static string UtcText(this TimeProvider timeProvider) =>
        timeProvider.GetUtcNow().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private static void Bind(SqliteCommand command, (string Name, object? Value)[] parameters)
    {
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value switch
            {
                null => DBNull.Value,
                Ulid id => id.ToByteArray(),
                DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                AccountingMonth month => month.ToString(),
                decimal => throw new ArgumentException($"{name} 是金額，必須先用 MinorUnits 換算。", nameof(parameters)),
                _ => value,
            });
        }
    }
}
