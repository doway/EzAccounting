using EzAccounting.Core;
using Microsoft.Data.Sqlite;

namespace EzAccounting.Tests.Data;

public class StorageRoundTripTests
{
    [Fact]
    public void 十萬個主鍵存入後排序等於產生順序()
    {
        using var connection = OpenWithTable("CREATE TABLE sample (id BLOB NOT NULL PRIMARY KEY CHECK (length(id) = 16)) STRICT");
        var ids = Enumerable.Range(0, 100_000).Select(_ => Ulid.NewUlid()).ToList();

        // 打亂寫入順序，確認排序來自主鍵本身而不是寫入先後
        Insert(connection, "INSERT INTO sample (id) VALUES ($value)", ids.OrderBy(id => id.GetHashCode()).Select(id => (object)id.ToByteArray()));

        var stored = Read(connection, "SELECT id FROM sample ORDER BY id", reader => Ulid.FromBytes(reader.GetFieldValue<byte[]>(0)));
        Assert.Equal(ids, stored);
        Assert.All(ids.Zip(ids.Skip(1)), pair => Assert.True(pair.First.CompareTo(pair.Second) < 0));
    }

    [Fact]
    public void 一萬組以上金額存入再讀出完全相同()
    {
        using var connection = OpenWithTable("CREATE TABLE sample (sequence INTEGER NOT NULL PRIMARY KEY, amount INTEGER NOT NULL) STRICT");
        var random = new Random(20261225);
        long[] boundaries = [0, 1, -1, 99, -99, 100, -100, long.MaxValue, long.MinValue, long.MaxValue - 1, long.MinValue + 1];
        var samples = Currency.All
            .SelectMany(currency => boundaries
                .Concat(Enumerable.Range(0, 3_000).Select(i => random.NextInt64(long.MinValue, long.MaxValue) >> (i % 63)))
                .Select(units => (Currency: currency, Amount: new decimal(units) / (currency.DecimalPlaces == 0 ? 1 : 100))))
            .ToList();
        Assert.True(samples.Count >= 10_000);

        Insert(connection, "INSERT INTO sample (amount) VALUES ($value)", samples.Select(sample => (object)MinorUnits.FromAmount(sample.Amount, sample.Currency)));

        var stored = Read(connection, "SELECT amount FROM sample ORDER BY sequence", reader => reader.GetInt64(0));
        Assert.Equal(samples.Select(sample => sample.Amount), stored.Zip(samples, (units, sample) => MinorUnits.ToAmount(units, sample.Currency)));
    }

    private static SqliteConnection OpenWithTable(string sql)
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
        return connection;
    }

    private static void Insert(SqliteConnection connection, string sql, IEnumerable<object> values)
    {
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        var parameter = command.Parameters.Add("$value", values.First() is byte[] ? SqliteType.Blob : SqliteType.Integer);
        foreach (var value in values)
        {
            parameter.Value = value;
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private static List<T> Read<T>(SqliteConnection connection, string sql, Func<SqliteDataReader, T> read)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        var rows = new List<T>();
        while (reader.Read())
        {
            rows.Add(read(reader));
        }

        return rows;
    }
}
