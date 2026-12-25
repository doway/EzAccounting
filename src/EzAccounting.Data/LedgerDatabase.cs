using System.Text.RegularExpressions;
using EzAccounting.Core;
using Microsoft.Data.Sqlite;

namespace EzAccounting.Data;

/// <summary>讀寫帳務資料的共用入口：每次操作各開一個連線，寫入一律在單一交易內完成。</summary>
internal sealed partial class LedgerDatabase(string path, TimeProvider timeProvider)
{
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(10);

    public string Path { get; } = path;

    public TimeProvider TimeProvider { get; } = timeProvider;

    /// <summary>多個查詢會看到同一個時間點的內容。</summary>
    public T Read<T>(Func<SqliteConnection, T> action) => Run(action, SqliteOpenMode.ReadOnly);

    /// <summary>開始時就取得寫入鎖，先讀後寫也不會被另一份程式插隊；失敗時全部復原。</summary>
    public T Write<T>(Func<SqliteConnection, T> action) => Run(action, SqliteOpenMode.ReadWrite);

    public void Write(Action<SqliteConnection> action) => Write(connection =>
    {
        action(connection);
        return true;
    });

    private T Run<T>(Func<SqliteConnection, T> action, SqliteOpenMode mode)
    {
        try
        {
            using var connection = DatabaseConnection.Open(Path, mode, LockTimeout);
            using var transaction = connection.BeginTransaction(deferred: mode == SqliteOpenMode.ReadOnly);
            var result = action(connection);
            transaction.Commit();
            return result;
        }
        catch (SqliteException exception)
        {
            throw Translate(exception);
        }
    }

    /// <summary>觸發器以 RAISE(ABORT, 'voucher_posted') 拒絕，代碼和 <see cref="AccountingError"/> 的名稱對應。</summary>
    private static Exception Translate(SqliteException exception)
    {
        var code = TriggerCode().Match(exception.Message).Groups[1].Value.Replace("_", "", StringComparison.Ordinal);
        if (Enum.TryParse<AccountingError>(code, ignoreCase: true, out var error))
        {
            return new AccountingException(error, inner: exception);
        }

        return new StorageException(
            exception.SqliteErrorCode switch
            {
                5 or 6 => StorageError.Busy,
                8 or 10 or 14 => StorageError.AccessDenied,
                11 or 26 => StorageError.Corrupt,
                13 => StorageError.DiskFull,
                _ => StorageError.Unexpected,
            },
            exception.Message,
            exception);
    }

    [GeneratedRegex("'([a-z_]+)'")]
    private static partial Regex TriggerCode();
}
