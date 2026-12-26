using EzAccounting.Core;

namespace EzAccounting.Data;

/// <param name="Description">傳票的說明。</param>
public sealed record LedgerEntry(
    Ulid VoucherId, DateOnly Date, VoucherNumber Number, string Description, Account Account, decimal Debit, decimal Credit, string Memo);

/// <summary>PayPal 外幣科目或兌換損益科目的一筆分錄。</summary>
/// <param name="Currency">兌換損益科目為 null。</param>
/// <param name="Foreign">原幣增減，減少是負數。</param>
/// <param name="Amount">新臺幣的借方減貸方。</param>
public sealed record ExchangeEntry(
    Ulid VoucherId, DateOnly Date, VoucherNumber Number, string Description, Account Account, Currency? Currency, decimal Foreign, decimal Amount);

/// <summary>報表需要的加總與明細。只計入已過帳的傳票，而且只讀取資料。</summary>
public sealed class ReportStore
{
    private readonly LedgerDatabase _database;

    internal ReportStore(LedgerDatabase database) => _database = database;

    /// <summary>每個科目的期初與期間變動，依編號排列，包含沒有分錄的科目。</summary>
    public IReadOnlyList<AccountMovement> Movements(DateOnly from, DateOnly to) => FinancialStatements.CloseEarlierYears(_database.Read(connection =>
        connection.Query(
            """
            SELECT account.id, code, name, type, role, is_active,
                   coalesce(sum(CASE WHEN voucher_date < $from AND voucher_date < $year THEN debit - credit END), 0),
                   coalesce(sum(CASE WHEN voucher_date < $from AND voucher_date >= $year THEN debit - credit END), 0),
                   coalesce(sum(CASE WHEN voucher_date >= $from THEN debit END), 0),
                   coalesce(sum(CASE WHEN voucher_date >= $from THEN credit END), 0)
            FROM account LEFT JOIN (
                SELECT account_id, voucher_date, debit, credit FROM voucher_line JOIN voucher ON voucher.id = voucher_id
                WHERE status = 'posted' AND voucher_date <= $to) ON account_id = account.id
            GROUP BY account.id ORDER BY code
            """,
            reader => new RawMovement(AccountStore.Read(reader), reader.GetTwd(6), reader.GetTwd(7), reader.GetTwd(8), reader.GetTwd(9)),
            ("$from", from), ("$to", to), ("$year", new DateOnly(to.Year, 1, 1)))));

    /// <summary>期間內的分錄，順序固定：記帳日期、傳票號碼、分錄順序。</summary>
    /// <param name="accountId">只列出這個科目；null 代表全部。</param>
    public IReadOnlyList<LedgerEntry> Entries(DateOnly from, DateOnly to, Ulid? accountId = null) => _database.Read(connection => connection.Query(
        """
        SELECT account.id, code, name, type, role, is_active,
               voucher.id, voucher_date, number_year, number_seq, description, debit, credit, memo
        FROM voucher JOIN voucher_line ON voucher_id = voucher.id JOIN account ON account.id = account_id
        WHERE status = 'posted' AND voucher_date BETWEEN $from AND $to AND ($account IS NULL OR account_id = $account)
        ORDER BY voucher_date, number_year, number_seq, line_no
        """,
        reader => new LedgerEntry(
            reader.GetUlid(6), reader.GetDate(7), new VoucherNumber(reader.GetInt32(8), reader.GetInt32(9)), reader.GetString(10),
            AccountStore.Read(reader), reader.GetTwd(11), reader.GetTwd(12), reader.GetString(13)),
        ("$from", from), ("$to", to), ("$account", accountId)));

    /// <summary>
    /// 到這一天為止，兌換損益計算表需要的分錄，順序和入帳的順序相同。
    /// 年底評價只調整新臺幣（原幣是 0），不影響平均成本，所以不列出 PayPal 科目的部分。
    /// </summary>
    public IReadOnlyList<ExchangeEntry> ExchangeEntries(DateOnly to) => _database.Read(connection => connection.Query(
        """
        SELECT account.id, code, name, type, role, is_active,
               voucher.id, voucher_date, number_year, number_seq, description, currency,
               CASE WHEN debit > 0 THEN foreign_amount ELSE -foreign_amount END, debit - credit
        FROM voucher JOIN voucher_line ON voucher_id = voucher.id JOIN account ON account.id = account_id
        WHERE status = 'posted' AND voucher_date <= $to
          AND ((role GLOB 'paypal_*' AND foreign_amount <> 0)
            OR role IN ('exchange_gain', 'exchange_loss', 'unrealized_exchange_gain', 'unrealized_exchange_loss'))
        ORDER BY voucher_date, number_year, number_seq, line_no
        """,
        reader =>
        {
            var account = AccountStore.Read(reader);
            var currency = AccountRole.IsPayPal(account.Role) ? Currency.FromCode(reader.GetString(11)) : null;
            return new ExchangeEntry(
                reader.GetUlid(6), reader.GetDate(7), new VoucherNumber(reader.GetInt32(8), reader.GetInt32(9)), reader.GetString(10),
                account, currency, currency is null ? 0 : MinorUnits.ToAmount(reader.GetInt64(12), currency), reader.GetTwd(13));
        },
        ("$to", to)));

    public int DraftCount(DateOnly from, DateOnly to) => _database.Read(connection => connection.Query(
        "SELECT count(*) FROM voucher WHERE status = 'draft' AND voucher_date BETWEEN $from AND $to",
        reader => reader.GetInt32(0), ("$from", from), ("$to", to)).Single());
}
