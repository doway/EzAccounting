using Microsoft.Data.Sqlite;

namespace EzAccounting.Data;

/// <summary>開啟資料庫連線的唯一入口，確保每個連線都使用相同設定。</summary>
internal static class DatabaseConnection
{
    public static SqliteConnection Open(string path, SqliteOpenMode mode, TimeSpan lockTimeout)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
            ForeignKeys = true,
            DefaultTimeout = (int)Math.Ceiling(lockTimeout.TotalSeconds),
            // 連線集區會留住舊檔案的控制代碼，使用者換回正確的檔案後重試會讀到舊檔
            Pooling = false,
        }.ToString());
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }
}
