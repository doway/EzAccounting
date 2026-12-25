using System.Globalization;
using EzAccounting.Core;
using Microsoft.Data.Sqlite;

namespace EzAccounting.Data;

public sealed record PeriodStatus(AccountingMonth Month, bool IsClosed, int DraftCount, int PostedCount);

public sealed class PeriodStore
{
    private readonly LedgerDatabase _database;

    internal PeriodStore(LedgerDatabase database) => _database = database;

    /// <summary>補齊到今天為止的期間，並由舊到新列出。</summary>
    public IReadOnlyList<PeriodStatus> List()
    {
        var today = AccountingMonth.Of(TaiwanDate.Today(_database.TimeProvider));
        var periods = _database.Read(List);
        if (periods.Count == 0 || periods[^1].Month >= today)
        {
            return periods;
        }

        return _database.Write(connection =>
        {
            EnsureThrough(connection, today);
            return List(connection);
        });
    }

    /// <summary>備份後關帳。關帳後無法重新開放。</summary>
    /// <returns>關帳前的備份檔。</returns>
    /// <exception cref="StorageException">備份失敗時不會關帳。</exception>
    public string Close(AccountingMonth month) => _database.Write(connection =>
    {
        if (month.LastDay >= TaiwanDate.Today(_database.TimeProvider))
        {
            throw new AccountingException(AccountingError.PeriodNotEnded);
        }

        var periods = List(connection);
        var target = periods.FirstOrDefault(period => period.Month == month) ?? throw new AccountingException(AccountingError.PeriodNotOpen);
        if (target.IsClosed)
        {
            throw new AccountingException(AccountingError.PeriodLocked);
        }

        if (periods.First(period => !period.IsClosed).Month is var earliest && earliest != month)
        {
            throw new AccountingException(AccountingError.PeriodEarlierOpen, earliest.ToString());
        }

        if (target.DraftCount > 0)
        {
            throw new AccountingException(AccountingError.PeriodHasDrafts, target.DraftCount.ToString(CultureInfo.InvariantCulture));
        }

        // 已持有寫入鎖但尚未寫入，備份必定等於關帳前的內容
        var backup = DatabaseBackup.Create(_database.Path, $"before-close-{month}", _database.TimeProvider, TimeSpan.FromSeconds(10));
        connection.Execute(
            "UPDATE accounting_period SET status = 'closed', closed_at_utc = $now WHERE period = $period",
            ("$period", month), ("$now", _database.TimeProvider.UtcText()));
        return backup;
    });

    /// <summary>從帳務開始日的月份起連續建立期間，直到指定的月份。</summary>
    internal static void EnsureThrough(SqliteConnection connection, AccountingMonth month)
    {
        var last = connection.Query("SELECT max(period) FROM accounting_period", reader => reader.GetStringOrNull(0)).Single();
        var next = last is null
            ? AccountingMonth.Of((CompanyStore.Find(connection) ?? throw new InvalidOperationException("尚未設定公司。")).OpenedOn)
            : AccountingMonth.Parse(last).Next();
        for (; next <= month; next = next.Next())
        {
            connection.Execute(
                "INSERT INTO accounting_period (id, period, status) VALUES ($id, $period, 'open')",
                ("$id", Ulid.NewUlid()), ("$period", next));
        }
    }

    private static List<PeriodStatus> List(SqliteConnection connection) => connection.Query(
        """
        SELECT period, accounting_period.status,
               count(*) FILTER (WHERE voucher.status = 'draft'),
               count(*) FILTER (WHERE voucher.status = 'posted')
        FROM accounting_period
        LEFT JOIN voucher ON voucher_date BETWEEN period || '-01' AND period || '-31'
        GROUP BY period ORDER BY period
        """,
        reader => new PeriodStatus(
            AccountingMonth.Parse(reader.GetString(0)), reader.GetString(1) == "closed", reader.GetInt32(2), reader.GetInt32(3)));
}
