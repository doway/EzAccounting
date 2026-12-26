using System.Globalization;
using EzAccounting.Core;
using EzAccounting.Data;
using Microsoft.Data.Sqlite;

namespace EzAccounting.Tests.Data;

/// <summary>可以調整的時鐘，以台灣時間設定。</summary>
public sealed class TestClock(string taiwanTime) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = DateTimeOffset.Parse($"{taiwanTime}+08:00", CultureInfo.InvariantCulture);

    public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();

    public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.CreateCustomTimeZone("Taiwan", TimeSpan.FromHours(8), null, null);
}

/// <summary>已建立資料庫的測試帳本。預設今天是 2026-03-10，帳務從 2026-01-15 開始。</summary>
public sealed class TestLedger : IDisposable
{
    private readonly TestDirectory _directory = new();
    private readonly Lazy<Dictionary<string, Ulid>> _accounts;

    public TestLedger(bool setUp = true, decimal capital = 0)
    {
        DatabasePath = new DatabaseInitializer(_directory.Path).Initialize().DatabasePath;
        Ledger = new Ledger(DatabasePath, Clock);
        _accounts = new(() => Ledger.Accounts.List().ToDictionary(usage => usage.Account.Code, usage => usage.Account.Id));
        if (setUp)
        {
            Ledger.Company.SetUp(new CompanyProfile("測試有限公司", new DateOnly(2026, 1, 15)), capital);
        }
    }

    public TestClock Clock { get; } = new("2026-03-10 09:00");

    public Ledger Ledger { get; }

    public string DatabasePath { get; }

    public string BackupDirectory => _directory.File(DatabaseInitializer.BackupDirectoryName);

    public Ulid Account(string code) => _accounts.Value[code];

    /// <summary>借銀行存款、貸勞務收入。</summary>
    public VoucherContent Income(string date, decimal amount) =>
        new(VoucherKind.Income, DateOnly.Parse(date, CultureInfo.InvariantCulture), "收入",
            SimpleEntry.Income(amount, Account("1113"), Account("4121")));

    public Ulid Post(string date, decimal amount)
    {
        var id = Ledger.Vouchers.CreateDraft(Income(date, amount));
        Ledger.Vouchers.Post(id);
        return id;
    }

    /// <summary>不經過程式，像外部工具一樣直接開啟資料庫，並關閉外鍵檢查。</summary>
    public SqliteConnection OpenRaw()
    {
        var connection = new SqliteConnection($"Data Source={DatabasePath};Pooling=False;Foreign Keys=False");
        connection.Open();
        return connection;
    }

    /// <summary>整個帳本的內容，用來確認沒有任何改變。</summary>
    public string Dump()
    {
        using var connection = OpenRaw();
        return string.Join('\n', new[]
        {
            "company", "account", "accounting_period", "voucher", "voucher_line", "tax_document", "document_voucher", "attachment",
            "vat_return", "vat_return_document", "task_step", "paypal_transaction", "paypal_posting",
        }.SelectMany(table =>
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT * FROM {table} ORDER BY id";
            using var reader = command.ExecuteReader();
            var rows = new List<string>();
            while (reader.Read())
            {
                rows.Add(string.Join('|', Enumerable.Range(0, reader.FieldCount)
                    .Select(i => reader.GetValue(i) is byte[] bytes ? Convert.ToHexString(bytes) : $"{reader.GetValue(i)}")));
            }

            return rows;
        }));
    }

    public void Dispose() => _directory.Dispose();
}
