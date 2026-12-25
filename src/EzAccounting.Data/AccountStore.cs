using EzAccounting.Core;
using Microsoft.Data.Sqlite;

namespace EzAccounting.Data;

/// <param name="IsUsed">已有分錄使用，不可刪除，也不可改編號與類別。</param>
public sealed record AccountUsage(Account Account, bool IsUsed);

public sealed class AccountStore
{
    private static readonly IReadOnlyDictionary<AccountType, string> TypeCodes = new Dictionary<AccountType, string>
    {
        [AccountType.Asset] = "asset",
        [AccountType.Liability] = "liability",
        [AccountType.Equity] = "equity",
        [AccountType.Revenue] = "revenue",
        [AccountType.Cost] = "cost",
        [AccountType.Expense] = "expense",
        [AccountType.NonOperatingIncome] = "non_operating_income",
        [AccountType.NonOperatingExpense] = "non_operating_expense",
        [AccountType.IncomeTax] = "income_tax",
    };

    private static readonly IReadOnlyDictionary<string, AccountType> Types = TypeCodes.ToDictionary(pair => pair.Value, pair => pair.Key);

    private readonly LedgerDatabase _database;

    internal AccountStore(LedgerDatabase database) => _database = database;

    public IReadOnlyList<AccountUsage> List() => _database.Read(connection => connection.Query(
        """
        SELECT id, code, name, type, role, is_active,
               EXISTS (SELECT 1 FROM voucher_line WHERE account_id = account.id)
               OR EXISTS (SELECT 1 FROM tax_document WHERE account_id = account.id OR settlement_account_id = account.id)
        FROM account ORDER BY code
        """,
        reader => new AccountUsage(Read(reader), reader.GetBoolean(6))));

    public Account ByRole(string role) => _database.Read(connection => ByRole(connection, role));

    public Ulid Add(string code, string name, AccountType type) => _database.Write(connection =>
    {
        var id = Ulid.NewUlid();
        Insert(connection, new Account(id, code, name, type, Role: null, IsActive: true));
        return id;
    });

    public void Update(Ulid id, string code, string name, AccountType type, bool isActive) => _database.Write(connection =>
        EnsureFound(connection.Execute(
            "UPDATE account SET code = $code, name = $name, type = $type, is_active = $active WHERE id = $id",
            ("$id", id), ("$code", code), ("$name", name), ("$type", TypeCodes[type]), ("$active", isActive))));

    public void Delete(Ulid id) => _database.Write(connection =>
        EnsureFound(connection.Execute("DELETE FROM account WHERE id = $id", ("$id", id))));

    internal static Account ByRole(SqliteConnection connection, string role) =>
        FindByRole(connection, role) ?? throw new InvalidOperationException($"缺少科目 {role}。");

    internal static Account? FindByRole(SqliteConnection connection, string role) => connection.Query(
        "SELECT id, code, name, type, role, is_active FROM account WHERE role = $role", Read, ("$role", role)).SingleOrDefault();

    /// <summary>已過帳的借方減貸方。</summary>
    internal static decimal PostedBalance(SqliteConnection connection, string role) => connection.Query(
        """
        SELECT coalesce(sum(debit - credit), 0) FROM voucher_line
        JOIN voucher ON voucher.id = voucher_id JOIN account ON account.id = account_id
        WHERE voucher.status = 'posted' AND account.role = $role
        """,
        reader => reader.GetTwd(0), ("$role", role)).Single();

    internal static void Insert(SqliteConnection connection, Account account) => connection.Execute(
        "INSERT INTO account (id, code, name, type, role, is_active) VALUES ($id, $code, $name, $type, $role, $active)",
        ("$id", account.Id), ("$code", account.Code), ("$name", account.Name), ("$type", TypeCodes[account.Type]),
        ("$role", account.Role), ("$active", account.IsActive));

    /// <summary>依 id、code、name、type、role、is_active 的順序讀取前 6 欄。</summary>
    internal static Account Read(SqliteDataReader reader) => new(
        reader.GetUlid(0), reader.GetString(1), reader.GetString(2), Types[reader.GetString(3)], reader.GetStringOrNull(4), reader.GetBoolean(5));

    private static void EnsureFound(int affected)
    {
        if (affected == 0)
        {
            throw new AccountingException(AccountingError.AccountMissing);
        }
    }
}
