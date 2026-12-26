using EzAccounting.Core;
using Microsoft.Data.Sqlite;

namespace EzAccounting.Data;

/// <param name="Amount">借方總額，單位是新臺幣元。</param>
public sealed record VoucherSummary(
    Ulid Id, string Kind, DateOnly Date, string Description, VoucherNumber? Number, bool IsReversed, decimal Amount);

/// <summary>
/// 傳票與分錄。其他功能要在同一個交易內建立傳票時，使用接受連線的靜態方法。
/// </summary>
public sealed class VoucherStore
{
    private readonly LedgerDatabase _database;

    internal VoucherStore(LedgerDatabase database) => _database = database;

    /// <param name="month">只列出這個月；null 代表全部。</param>
    public IReadOnlyList<VoucherSummary> List(AccountingMonth? month = null) => _database.Read(connection => connection.Query(
        """
        SELECT voucher.id, kind, voucher_date, description, number_year, number_seq,
               EXISTS (SELECT 1 FROM voucher AS reversal WHERE reversal.reverses_voucher_id = voucher.id),
               coalesce((SELECT sum(debit) FROM voucher_line WHERE voucher_id = voucher.id), 0)
        FROM voucher
        WHERE $month IS NULL OR voucher_date BETWEEN $month || '-01' AND $month || '-31'
        ORDER BY voucher_date DESC, status, number_seq DESC, id DESC
        """,
        reader => new VoucherSummary(
            reader.GetUlid(0), reader.GetString(1), reader.GetDate(2), reader.GetString(3), ReadNumber(reader, 4),
            reader.GetBoolean(6), reader.GetTwd(7)),
        ("$month", month?.ToString())));

    public Voucher Get(Ulid id) => _database.Read(connection => Get(connection, id));

    public Ulid CreateDraft(VoucherContent content) => _database.Write(connection =>
    {
        EnsureAccountsActive(connection, content.Lines);
        return InsertDraft(connection, _database.TimeProvider, content, reversesId: null);
    });

    /// <summary>以新的內容取代整張草稿。</summary>
    public void UpdateDraft(Ulid id, VoucherContent content) => _database.Write(connection =>
    {
        if (connection.Query("SELECT 1 FROM document_voucher WHERE voucher_id = $id", reader => reader.GetInt32(0), ("$id", id)).Count > 0)
        {
            throw new AccountingException(AccountingError.VoucherFromDocument);
        }

        EnsureAccountsActive(connection, content.Lines);
        JournalRules.EnsureLinesValid(content.Lines);
        PrepareDate(connection, _database.TimeProvider, content.Date);
        EnsureFound(connection.Execute(
            "UPDATE voucher SET kind = $kind, voucher_date = $date, description = $description WHERE id = $id",
            ("$id", id), ("$kind", content.Kind), ("$date", content.Date), ("$description", content.Description)));
        connection.Execute("DELETE FROM voucher_line WHERE voucher_id = $id", ("$id", id));
        InsertLines(connection, id, content.Lines);
    });

    public void DeleteDraft(Ulid id) => _database.Write(connection => DeleteDraft(connection, id));

    internal static void DeleteDraft(SqliteConnection connection, Ulid id)
    {
        connection.Execute("DELETE FROM voucher_line WHERE voucher_id = $id", ("$id", id));
        EnsureFound(connection.Execute("DELETE FROM voucher WHERE id = $id", ("$id", id)));
    }

    /// <summary>科目可能在存成草稿之後才停用，因此過帳時再檢查一次。</summary>
    public VoucherNumber Post(Ulid id) => _database.Write(connection =>
    {
        EnsureAccountsActive(connection, Get(connection, id).Content.Lines);
        return Post(connection, _database.TimeProvider, id);
    });

    /// <summary>新增借貸相反的傳票並過帳，原傳票不會有任何改變。</summary>
    public Ulid Reverse(Ulid id, DateOnly date, string description) =>
        _database.Write(connection => Reverse(connection, _database.TimeProvider, id, date, description));

    internal static Ulid Reverse(SqliteConnection connection, TimeProvider timeProvider, Ulid id, DateOnly date, string description)
    {
        var original = Get(connection, id);
        if (!original.IsPosted || original.ReversesId is not null)
        {
            throw new AccountingException(AccountingError.ReversalTargetInvalid);
        }

        var content = new VoucherContent(
            VoucherKind.Reversal, date, description, [.. original.Content.Lines.Select(line => line.Reversed())]);
        var reversal = InsertDraft(connection, timeProvider, content, reversesId: id);
        Post(connection, timeProvider, reversal);
        return reversal;
    }

    internal static Ulid InsertDraft(SqliteConnection connection, TimeProvider timeProvider, VoucherContent content, Ulid? reversesId)
    {
        JournalRules.EnsureLinesValid(content.Lines);
        PrepareDate(connection, timeProvider, content.Date);
        var id = Ulid.NewUlid();
        connection.Execute(
            """
            INSERT INTO voucher (id, kind, voucher_date, description, status, reverses_voucher_id, created_at_utc)
            VALUES ($id, $kind, $date, $description, 'draft', $reverses, $now)
            """,
            ("$id", id), ("$kind", content.Kind), ("$date", content.Date), ("$description", content.Description),
            ("$reverses", reversesId), ("$now", timeProvider.UtcText()));
        InsertLines(connection, id, content.Lines);
        return id;
    }

    /// <summary>
    /// 過帳並配給號碼。號碼與過帳在同一個交易內，失敗時一起復原，因此不會跳號。
    /// 不檢查停用的科目，因為沖銷必須照原分錄反向；其他用途要先呼叫 <see cref="EnsureAccountsActive"/>。
    /// </summary>
    internal static VoucherNumber Post(SqliteConnection connection, TimeProvider timeProvider, Ulid id)
    {
        var voucher = Get(connection, id);
        if (voucher.IsPosted)
        {
            throw new AccountingException(AccountingError.VoucherPosted);
        }

        JournalRules.EnsureCanPost(voucher.Content.Lines);
        var year = voucher.Content.Date.Year;
        var last = connection.Query(
            "SELECT coalesce(max(number_seq), 0) FROM voucher WHERE number_year = $year", reader => reader.GetInt32(0), ("$year", year)).Single();
        connection.Execute(
            "UPDATE voucher SET status = 'posted', number_year = $year, number_seq = $seq, posted_at_utc = $now WHERE id = $id",
            ("$id", id), ("$year", year), ("$seq", last + 1), ("$now", timeProvider.UtcText()));
        return new VoucherNumber(year, last + 1);
    }

    internal static Voucher Get(SqliteConnection connection, Ulid id)
    {
        var lines = connection.Query(
            """
            SELECT account_id, debit, credit, memo, currency, foreign_amount, exchange_rate_e8
            FROM voucher_line WHERE voucher_id = $id ORDER BY line_no
            """,
            reader => new JournalLine(reader.GetUlid(0), reader.GetTwd(1), reader.GetTwd(2), reader.GetString(3), ReadForeign(reader, 4)),
            ("$id", id));
        return connection.Query(
            """
            SELECT kind, voucher_date, description, number_year, number_seq, reverses_voucher_id,
                   (SELECT id FROM voucher AS reversal WHERE reversal.reverses_voucher_id = voucher.id)
            FROM voucher WHERE id = $id
            """,
            reader => new Voucher(
                id, new VoucherContent(reader.GetString(0), reader.GetDate(1), reader.GetString(2), lines),
                ReadNumber(reader, 3), reader.GetUlidOrNull(5), reader.GetUlidOrNull(6)),
            ("$id", id)).SingleOrDefault() ?? throw new AccountingException(AccountingError.VoucherMissing);
    }

    /// <summary>檢查日期，並補齊到該月為止的期間。早於帳務開始日或已關帳由觸發器拒絕。</summary>
    private static void PrepareDate(SqliteConnection connection, TimeProvider timeProvider, DateOnly date)
    {
        if (date > TaiwanDate.Today(timeProvider))
        {
            throw new AccountingException(AccountingError.VoucherInFuture);
        }

        PeriodStore.EnsureThrough(connection, AccountingMonth.Of(date));
    }

    private static void InsertLines(SqliteConnection connection, Ulid voucherId, IReadOnlyList<JournalLine> lines)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            connection.Execute(
                """
                INSERT INTO voucher_line (
                    id, voucher_id, line_no, account_id, debit, credit, memo, currency, foreign_amount, exchange_rate_e8)
                VALUES ($id, $voucher, $lineNo, $account, $debit, $credit, $memo, $currency, $foreign, $rate)
                """,
                ("$id", Ulid.NewUlid()), ("$voucher", voucherId), ("$lineNo", i + 1), ("$account", line.AccountId),
                ("$debit", MinorUnits.FromAmount(line.Debit, Currency.Twd)), ("$credit", MinorUnits.FromAmount(line.Credit, Currency.Twd)),
                ("$memo", line.Memo), ("$currency", line.Foreign?.Currency.Code),
                ("$foreign", line.Foreign is { } foreign ? MinorUnits.FromAmount(foreign.Amount, foreign.Currency) : null),
                ("$rate", line.Foreign is { } rated ? ExchangeRate.ToStored(rated.Rate) : null));
        }
    }

    /// <summary>新傳票不可使用已停用的科目；沖銷必須照原分錄反向，不受限制。</summary>
    internal static void EnsureAccountsActive(SqliteConnection connection, IReadOnlyList<JournalLine> lines)
    {
        foreach (var id in lines.Select(line => line.AccountId).Distinct())
        {
            var inactive = connection.Query(
                "SELECT name FROM account WHERE id = $id AND is_active = 0", reader => reader.GetString(0), ("$id", id));
            if (inactive.Count > 0)
            {
                throw new AccountingException(AccountingError.AccountInactive, inactive[0]);
            }
        }
    }

    private static VoucherNumber? ReadNumber(SqliteDataReader reader, int column) =>
        reader.IsDBNull(column) ? null : new VoucherNumber(reader.GetInt32(column), reader.GetInt32(column + 1));

    /// <summary>依幣別、原幣金額、匯率的順序讀取 3 欄。</summary>
    internal static ForeignAmount? ReadForeign(SqliteDataReader reader, int column)
    {
        if (reader.IsDBNull(column))
        {
            return null;
        }

        var currency = Currency.FromCode(reader.GetString(column));
        return new ForeignAmount(
            currency, MinorUnits.ToAmount(reader.GetInt64(column + 1), currency), ExchangeRate.FromStored(reader.GetInt64(column + 2)));
    }

    private static void EnsureFound(int affected)
    {
        if (affected == 0)
        {
            throw new AccountingException(AccountingError.VoucherMissing);
        }
    }
}
