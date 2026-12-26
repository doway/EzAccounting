using System.Globalization;
using EzAccounting.Core;
using Microsoft.Data.Sqlite;

namespace EzAccounting.Data;

/// <param name="ImportedAt">同一次匯入的交易都相同。</param>
/// <param name="VoucherId">有效（沒被沖銷）的傳票。</param>
/// <param name="DocumentId">有效的入帳紀錄對應的銷項憑證。</param>
/// <param name="HasHistory">曾經入帳過，包含已取消的；這種交易不能移除。</param>
public sealed record StoredPayPalTransaction(
    Ulid Id, PayPalTransaction Transaction, DateTimeOffset ImportedAt, Ulid? VoucherId, VoucherNumber? VoucherNumber, Ulid? DocumentId, bool HasHistory)
{
    public bool IsPosted => VoucherId is not null;

    /// <summary>還沒入帳，而且需要入帳。</summary>
    public bool IsPending => !IsPosted && Transaction.Kind != PayPalKind.Hold;

    /// <summary>還沒處理的收款，可能是漏報的銷售額。</summary>
    public bool IsPendingIncome => IsPending && Transaction.IsInflow && Transaction.Kind != PayPalKind.Conversion;
}

/// <summary>某個科目與幣別已過帳的餘額。PayPal 的新臺幣科目，原幣就是新臺幣。</summary>
public sealed record ExchangeBalance(Account Account, Currency Currency, ExchangePosition Position);

/// <summary>某一天還沒收款的外幣憑證，金額來自當時的傳票。</summary>
public sealed record OpenReceivable(Ulid DocumentId, DateOnly Date, string Number, string CounterpartName, Currency Currency, ExchangePosition Position);

/// <summary>年底評價需要的資料，都在同一個交易內讀取。</summary>
/// <param name="Balances">PayPal 餘額，包含已經記錄的評價。</param>
/// <param name="Adjusted">應收帳款在這一天已經記錄的評價差額；是 0 的幣別不列出。</param>
/// <param name="IsRevalued">這一天已經有評價傳票。</param>
public sealed record RevaluationSources(
    IReadOnlyList<ExchangeBalance> Balances, IReadOnlyList<OpenReceivable> Receivables, IReadOnlyDictionary<Currency, decimal> Adjusted, bool IsRevalued);

/// <summary>計算分錄需要的資料，都在同一個交易內讀取。</summary>
/// <param name="Transactions">和要求的順序相同。</param>
/// <param name="LastDate">這些幣別最後一張 PayPal 傳票的日期，新的傳票不可以更早。</param>
/// <param name="AccountOf">依角色取得科目，需要時才新增。</param>
/// <param name="PositionOf">某個幣別的 PayPal 餘額。</param>
public sealed record PayPalSources(
    IReadOnlyList<StoredPayPalTransaction> Transactions, StoredDocument? Document, DateOnly? DocumentVoucherDate, DateOnly? LastDate,
    Func<string, Account> AccountOf, Func<Currency, ExchangePosition> PositionOf);

/// <summary>PayPal 交易、入帳與外幣餘額。平均成本一律在過帳的同一個交易內計算。</summary>
public sealed class PayPalStore
{
    private static readonly IReadOnlyDictionary<PayPalKind, string> Kinds = new Dictionary<PayPalKind, string>
    {
        [PayPalKind.Unknown] = "unknown",
        [PayPalKind.Receipt] = "receipt",
        [PayPalKind.Conversion] = "conversion",
        [PayPalKind.Withdrawal] = "withdrawal",
        [PayPalKind.Hold] = "hold",
        [PayPalKind.Other] = "other",
    };

    private readonly LedgerDatabase _database;

    internal PayPalStore(LedgerDatabase database) => _database = database;

    /// <summary>依發生時間由舊到新。</summary>
    public IReadOnlyList<StoredPayPalTransaction> List() => _database.Read(connection => Query(connection, id: null));

    /// <summary>全部寫入，或任何一筆失敗時全部不寫入。</summary>
    public void Import(IReadOnlyList<PayPalTransaction> transactions) => _database.Write(connection =>
    {
        var now = _database.TimeProvider.UtcText();
        foreach (var item in transactions)
        {
            connection.Execute(
                """
                INSERT INTO paypal_transaction (
                    id, transaction_code, reference_code, currency, gross, fee, balance, occurred_at_utc, occurred_on,
                    type_name, event_code, counterpart_name, invoice_number, kind, created_at_utc)
                VALUES (
                    $id, $code, $reference, $currency, $gross, $fee, $balance, $occurredAt, $occurredOn,
                    $type, $event, $counterpart, $invoice, $kind, $now)
                """,
                ("$id", Ulid.NewUlid()), ("$code", item.Code), ("$reference", item.ReferenceCode), ("$currency", item.Currency.Code),
                ("$gross", MinorUnits.FromAmount(item.Gross, item.Currency)), ("$fee", MinorUnits.FromAmount(item.Fee, item.Currency)),
                ("$balance", item.Balance is { } balance ? MinorUnits.FromAmount(balance, item.Currency) : null),
                ("$occurredAt", item.OccurredAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture)),
                ("$occurredOn", item.OccurredOn), ("$type", item.TypeName), ("$event", item.EventCode), ("$counterpart", item.CounterpartName),
                ("$invoice", item.InvoiceNumber), ("$kind", Kinds[item.Kind]), ("$now", now));
        }
    });

    /// <summary>復原整次匯入。其中任何一筆曾經入帳時拒絕，全部不移除。</summary>
    /// <param name="id">這次匯入的任何一筆。</param>
    public void RemoveImport(Ulid id) => _database.Write(connection => connection.Execute(
        "DELETE FROM paypal_transaction WHERE created_at_utc = (SELECT created_at_utc FROM paypal_transaction WHERE id = $id)", ("$id", id)));

    public void SetKind(Ulid id, PayPalKind kind) => _database.Write(connection =>
        connection.Execute("UPDATE paypal_transaction SET kind = $kind WHERE id = $id", ("$id", id), ("$kind", Kinds[kind])));

    /// <summary>計算會產生的傳票，不寫入任何資料。</summary>
    /// <returns>傳票內容，以及分錄用到的科目名稱（包含還沒新增的科目）。</returns>
    public (VoucherContent Voucher, IReadOnlyDictionary<Ulid, Account> Accounts) Preview(
        IReadOnlyList<Ulid> ids, Ulid? documentId, Func<PayPalSources, VoucherContent> prepare) => _database.Read(connection =>
        WithPreviewAccounts(connection, accountOf => prepare(Sources(connection, ids, documentId, accountOf))));

    /// <summary>計算成本、建立傳票、過帳並記錄對應，全部成功或全部不生效。</summary>
    /// <param name="ids">換匯是兩筆，其他是一筆。</param>
    /// <param name="documentId">客戶付款對應的銷項憑證。</param>
    public VoucherNumber Post(IReadOnlyList<Ulid> ids, Ulid? documentId, Func<PayPalSources, VoucherContent> prepare) => _database.Write(connection =>
    {
        var sources = Sources(connection, ids, documentId, role => AccountStore.GetOrAdd(connection, role));
        var content = prepare(sources);
        EnsureMatches(sources, content);
        VoucherStore.EnsureAccountsActive(connection, content.Lines);
        var voucherId = VoucherStore.InsertDraft(connection, _database.TimeProvider, content, reversesId: null);
        foreach (var id in ids)
        {
            connection.Execute(
                """
                INSERT INTO paypal_posting (id, transaction_id, voucher_id, document_id, created_at_utc)
                VALUES ($id, $transaction, $voucher, $document, $now)
                """,
                ("$id", Ulid.NewUlid()), ("$transaction", id), ("$voucher", voucherId), ("$document", documentId), ("$now", _database.TimeProvider.UtcText()));
        }

        return VoucherStore.Post(connection, _database.TimeProvider, voucherId);
    });

    /// <summary>取消這張 PayPal 傳票時，最早可以使用的日期。</summary>
    public DateOnly EarliestReversal(Ulid voucherId) => _database.Read(connection => connection.Query(
        """
        SELECT max(voucher_date) FROM paypal_voucher
        WHERE currency IN (SELECT currency FROM paypal_voucher WHERE voucher_id = $voucher)
        """,
        reader => reader.GetDateOrNull(0), ("$voucher", voucherId)).Single() ?? throw new AccountingException(AccountingError.ReversalTargetInvalid));

    /// <summary>每個 PayPal 科目的餘額。</summary>
    /// <param name="date">只計算到這一天；null 代表全部。</param>
    public IReadOnlyList<ExchangeBalance> Balances(DateOnly? date = null) => _database.Read(connection => Balances(connection, date));

    /// <summary>年底評價與次年 1 月 1 日的迴轉，在同一個交易內過帳。</summary>
    /// <param name="prepare">第二個參數依角色取得科目。沒有差額時傳回 null，不產生傳票。</param>
    /// <returns>評價傳票的號碼。</returns>
    public VoucherNumber? Revalue(
        DateOnly date, string reversalDescription, Func<RevaluationSources, Func<string, Account>, VoucherContent?> prepare) => _database.Write(connection =>
    {
        if (prepare(RevaluationSources(connection, date), role => AccountStore.GetOrAdd(connection, role)) is not { } content)
        {
            return (VoucherNumber?)null;
        }

        var voucherId = VoucherStore.InsertDraft(connection, _database.TimeProvider, content, reversesId: null);
        var number = VoucherStore.Post(connection, _database.TimeProvider, voucherId);
        VoucherStore.Reverse(connection, _database.TimeProvider, voucherId, date.AddDays(1), reversalDescription);
        return number;
    });

    public RevaluationSources RevaluationSources(DateOnly date) => _database.Read(connection => RevaluationSources(connection, date));

    /// <summary>計算會產生的評價傳票，不寫入任何資料。</summary>
    public (VoucherContent? Voucher, IReadOnlyDictionary<Ulid, Account> Accounts) PreviewRevaluation(
        DateOnly date, Func<RevaluationSources, Func<string, Account>, VoucherContent?> prepare) => _database.Read(connection =>
        WithPreviewAccounts(connection, accountOf => prepare(RevaluationSources(connection, date), accountOf)));

    /// <summary>預覽時不新增科目，而是使用將會新增的內容。</summary>
    private static (T Result, IReadOnlyDictionary<Ulid, Account> Accounts) WithPreviewAccounts<T>(SqliteConnection connection, Func<Func<string, Account>, T> prepare)
    {
        var accounts = new Dictionary<string, Account>();
        var result = prepare(role => accounts.TryGetValue(role, out var known)
            ? known : accounts[role] = AccountStore.FindByRole(connection, role) ?? AccountStore.OnDemand(connection, role, accounts.Values.Select(account => account.Code)));
        var names = AccountStore.List(connection).Select(usage => usage.Account).Concat(accounts.Values).DistinctBy(account => account.Id);
        return (result, names.ToDictionary(account => account.Id));
    }

    /// <summary>
    /// 以這一天的帳為準：之後才沖銷或收款的憑證，這一天仍然是應收帳款。
    /// 金額取自傳票而不是憑證，因為憑證可能在之後更正過。
    /// </summary>
    private static RevaluationSources RevaluationSources(SqliteConnection connection, DateOnly date) => new(
        Balances(connection, date),
        connection.Query(
            """
            WITH effective AS (
                SELECT id, voucher_date FROM voucher
                WHERE status = 'posted' AND voucher_date <= $date
                  AND NOT EXISTS (
                      SELECT 1 FROM voucher AS reversal
                      WHERE reversal.reverses_voucher_id = voucher.id AND reversal.status = 'posted' AND reversal.voucher_date <= $date))
            SELECT tax_document.id, voucher_date, number, counterpart_name, line.currency, line.foreign_amount, debit
            FROM effective JOIN document_voucher ON document_voucher.voucher_id = effective.id JOIN tax_document ON tax_document.id = document_voucher.document_id
            JOIN voucher_line AS line ON line.voucher_id = effective.id JOIN account ON account.id = line.account_id
            WHERE account.role = 'accounts_receivable' AND line.currency IS NOT NULL AND debit > 0
              AND NOT EXISTS (
                  SELECT 1 FROM paypal_posting WHERE document_id = tax_document.id AND voucher_id IN (SELECT id FROM effective))
            ORDER BY voucher_date, number
            """,
            reader => new OpenReceivable(
                reader.GetUlid(0), reader.GetDate(1), reader.GetString(2), reader.GetString(3), Currency.FromCode(reader.GetString(4)),
                new ExchangePosition(MinorUnits.ToAmount(reader.GetInt64(5), Currency.FromCode(reader.GetString(4))), reader.GetTwd(6))),
            ("$date", date)),
        connection.Query(
            """
            SELECT currency, sum(debit - credit) FROM voucher_line JOIN voucher ON voucher.id = voucher_id JOIN account ON account.id = account_id
            WHERE voucher.kind = 'exchange_revaluation' AND voucher.status = 'posted' AND voucher_date = $date AND role = 'accounts_receivable'
            GROUP BY currency HAVING sum(debit - credit) <> 0
            """,
            reader => (Currency: Currency.FromCode(reader.GetString(0)), Amount: reader.GetTwd(1)), ("$date", date)).ToDictionary(item => item.Currency, item => item.Amount),
        connection.Query(
            "SELECT EXISTS (SELECT 1 FROM voucher WHERE kind = 'exchange_revaluation' AND status = 'posted' AND voucher_date = $date)",
            reader => reader.GetBoolean(0), ("$date", date)).Single());

    /// <summary>PayPal 科目的變動必須剛好是每一筆交易的淨額，否則和 PayPal 的餘額會對不起來。</summary>
    private static void EnsureMatches(PayPalSources sources, VoucherContent content)
    {
        var expected = sources.Transactions.GroupBy(item => item.Transaction.Currency)
            .ToDictionary(group => sources.AccountOf(AccountRole.PayPal(group.Key)).Id, group => (group.Key, group.Sum(item => item.Transaction.Net)));
        foreach (var (accountId, (currency, net)) in expected)
        {
            var actual = content.Lines.Where(line => line.AccountId == accountId).Sum(line =>
                currency == Currency.Twd ? line.Debit - line.Credit
                : line.Foreign?.Currency != currency ? throw new InvalidOperationException($"PayPal 分錄缺少 {currency.Code} 金額。")
                : line.Debit > 0 ? line.Foreign.Amount : -line.Foreign.Amount);
            if (actual != net)
            {
                throw new InvalidOperationException($"PayPal 分錄的 {currency.Code} 是 {actual}，和交易的淨額 {net} 不同。");
            }
        }
    }

    private static PayPalSources Sources(SqliteConnection connection, IReadOnlyList<Ulid> ids, Ulid? documentId, Func<string, Account> accountOf)
    {
        var transactions = ids.Select(id => Query(connection, id).SingleOrDefault() ?? throw new AccountingException(AccountingError.PayPalPosted)).ToList();
        if (transactions.Any(item => !item.IsPending))
        {
            throw new AccountingException(AccountingError.PayPalPosted);
        }

        var document = documentId is { } id ? DocumentStore.Get(connection, id) : null;
        var balances = Balances(connection, date: null);
        return new PayPalSources(
            transactions, document,
            document?.VoucherId is { } voucherId ? VoucherStore.Get(connection, voucherId).Content.Date : null,
            LastDate(connection, transactions[0].Transaction.Currency, transactions[^1].Transaction.Currency), accountOf,
            currency => balances.SingleOrDefault(balance => balance.Currency == currency && balance.Account.Role == AccountRole.PayPal(currency))?.Position ?? default);
    }

    /// <summary>包含已取消的入帳與它的沖銷傳票。年底評價不影響平均成本，所以不計入。</summary>
    private static DateOnly? LastDate(SqliteConnection connection, Currency first, Currency second) => connection.Query(
        "SELECT max(voucher_date) FROM paypal_voucher WHERE currency IN ($first, $second)",
        reader => reader.GetDateOrNull(0), ("$first", first.Code), ("$second", second.Code)).Single();

    private static IReadOnlyList<ExchangeBalance> Balances(SqliteConnection connection, DateOnly? date) => connection.Query(
        """
        SELECT account.id, code, name, type, role, is_active, coalesce(currency, 'TWD') AS held,
               sum(CASE WHEN debit > 0 THEN foreign_amount ELSE -foreign_amount END), sum(debit - credit)
        FROM voucher_line JOIN voucher ON voucher.id = voucher_id JOIN account ON account.id = account_id
        WHERE voucher.status = 'posted' AND ($date IS NULL OR voucher_date <= $date)
          AND role GLOB 'paypal_*'
        GROUP BY account.id, held ORDER BY code, held
        """,
        reader =>
        {
            var (account, currency, book) = (AccountStore.Read(reader), Currency.FromCode(reader.GetString(6)), reader.GetTwd(8));
            return new ExchangeBalance(account, currency, new ExchangePosition(currency == Currency.Twd ? book : MinorUnits.ToAmount(reader.GetInt64(7), currency), book));
        },
        ("$date", date));

    internal static List<StoredPayPalTransaction> Query(SqliteConnection connection, Ulid? id) => connection.Query(
        """
        SELECT paypal_transaction.id, transaction_code, reference_code, currency, gross, fee, balance, occurred_at_utc,
               type_name, event_code, counterpart_name, invoice_number, paypal_transaction.kind, paypal_transaction.created_at_utc,
               voucher.id, voucher.number_year, voucher.number_seq, link.document_id,
               EXISTS (SELECT 1 FROM paypal_posting WHERE transaction_id = paypal_transaction.id)
        FROM paypal_transaction
        LEFT JOIN (
            SELECT transaction_id, voucher_id, document_id FROM paypal_posting
            WHERE NOT EXISTS (SELECT 1 FROM voucher AS reversal WHERE reversal.reverses_voucher_id = paypal_posting.voucher_id)
        ) AS link ON link.transaction_id = paypal_transaction.id
        LEFT JOIN voucher ON voucher.id = link.voucher_id
        WHERE $id IS NULL OR paypal_transaction.id = $id
        ORDER BY occurred_at_utc, paypal_transaction.id
        """,
        Read, ("$id", id));

    private static StoredPayPalTransaction Read(SqliteDataReader reader)
    {
        var currency = Currency.FromCode(reader.GetString(3));
        return new StoredPayPalTransaction(
            reader.GetUlid(0),
            new PayPalTransaction
            {
                Code = reader.GetString(1),
                ReferenceCode = reader.GetString(2),
                Currency = currency,
                Gross = MinorUnits.ToAmount(reader.GetInt64(4), currency),
                Fee = MinorUnits.ToAmount(reader.GetInt64(5), currency),
                Balance = reader.IsDBNull(6) ? null : MinorUnits.ToAmount(reader.GetInt64(6), currency),
                OccurredAt = DateTimeOffset.Parse(reader.GetString(7), CultureInfo.InvariantCulture),
                TypeName = reader.GetString(8),
                EventCode = reader.GetString(9),
                CounterpartName = reader.GetString(10),
                InvoiceNumber = reader.GetString(11),
                Kind = Kinds.Single(pair => pair.Value == reader.GetString(12)).Key,
            },
            DateTimeOffset.Parse(reader.GetString(13), CultureInfo.InvariantCulture),
            reader.GetUlidOrNull(14),
            reader.IsDBNull(15) ? null : new VoucherNumber(reader.GetInt32(15), reader.GetInt32(16)),
            reader.GetUlidOrNull(17),
            reader.GetBoolean(18));
    }
}
