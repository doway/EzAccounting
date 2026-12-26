using EzAccounting.Core;
using Microsoft.Data.Sqlite;

namespace EzAccounting.Data;

/// <param name="VoucherId">有效（沒被沖銷）的傳票。</param>
/// <param name="VoucherNumber">傳票還是草稿時為 null。</param>
/// <param name="IsFiled">已列入申報完成的期別，影響申報的內容不能再變動。</param>
/// <param name="IsPaid">已對應 PayPal 收款，要先取消收款才能沖銷。</param>
public sealed record StoredDocument(
    Ulid Id, TaxDocument Document, bool IsRemoved, Ulid? VoucherId, VoucherNumber? VoucherNumber, int AttachmentCount, bool IsFiled, bool IsPaid)
{
    public bool IsPosted => VoucherNumber is not null;
}

/// <param name="Voucher">待分類，或不需要傳票時為 null。</param>
public sealed record DocumentEntry(TaxDocument Document, VoucherContent? Voucher);

/// <summary>進銷項憑證。憑證與它的傳票草稿在同一個交易內儲存。</summary>
public sealed class DocumentStore
{
    private static readonly IReadOnlyDictionary<TaxTreatment, string> Treatments = new Dictionary<TaxTreatment, string>
    {
        [TaxTreatment.Taxable] = "taxable",
        [TaxTreatment.ZeroRated] = "zero_rated",
        [TaxTreatment.Exempt] = "exempt",
        [TaxTreatment.Void] = "void",
        [TaxTreatment.Unused] = "unused",
    };

    private static readonly IReadOnlyDictionary<NonDeductibleReason, string> Reasons = new Dictionary<NonDeductibleReason, string>
    {
        [NonDeductibleReason.MissingDocument] = "missing_document",
        [NonDeductibleReason.NotBusiness] = "not_business",
        [NonDeductibleReason.Entertainment] = "entertainment",
        [NonDeductibleReason.Employee] = "employee",
        [NonDeductibleReason.PassengerCar] = "passenger_car",
        [NonDeductibleReason.NoInputTax] = "no_input_tax",
        [NonDeductibleReason.Other] = "other",
        [NonDeductibleReason.Unspecified] = "unspecified",
    };

    private readonly LedgerDatabase _database;

    internal DocumentStore(LedgerDatabase database) => _database = database;

    /// <summary>依憑證月份由新到舊，包含已移除的。</summary>
    /// <param name="filingPeriod">只列出這個申報期別；null 代表全部。</param>
    public IReadOnlyList<StoredDocument> List(AccountingMonth? filingPeriod = null) =>
        _database.Read(connection => Query(connection, id: null, filingPeriod));

    public StoredDocument Get(Ulid id) => _database.Read(connection => Get(connection, id));

    /// <summary>找出產生這張傳票的憑證；沖銷傳票則找原傳票的憑證。</summary>
    public Ulid? FindByVoucher(Ulid voucherId) => _database.Read(connection => connection.Query(
        """
        SELECT document_id FROM document_voucher
        WHERE voucher_id = $id OR voucher_id = (SELECT reverses_voucher_id FROM voucher WHERE id = $id)
        """,
        reader => (Ulid?)reader.GetUlid(0), ("$id", voucherId)).SingleOrDefault());

    public Ulid Add(DocumentEntry entry) => _database.Write(connection => Insert(connection, entry, "manual"));

    /// <summary>全部寫入，或任何一筆失敗時全部不寫入。</summary>
    public void Import(IReadOnlyList<DocumentEntry> entries) => _database.Write(connection =>
    {
        foreach (var entry in entries)
        {
            Insert(connection, entry, "media_file");
        }
    });

    /// <summary>更新憑證並重建傳票草稿。傳票已過帳時，影響分錄的內容會被拒絕。</summary>
    public void Update(Ulid id, DocumentEntry entry) => UpdateAll([(id, entry)]);

    /// <summary>更新多張憑證，任何一張失敗時全部不生效。</summary>
    public void UpdateAll(IReadOnlyList<(Ulid Id, DocumentEntry Entry)> changes) => _database.Write(connection =>
    {
        foreach (var (id, entry) in changes)
        {
            Update(connection, id, entry);
        }
    });

    private void Update(SqliteConnection connection, Ulid id, DocumentEntry entry)
    {
        var current = Get(connection, id);
        if (!current.IsPosted)
        {
            DeleteDraft(connection, current);
        }

        connection.Execute(
            """
            UPDATE tax_document SET
                type = $type, number = $number, number_end = $numberEnd, document_month = $month, issued_on = $issued,
                filing_period = $period, counterpart_tax_id = $taxId, counterpart_name = $name, amount = $amount, tax = $tax,
                treatment = $treatment, customs = $customs, is_fixed_asset = $asset, non_deductible_reason = $reason,
                description = $description, account_id = $account, settlement_account_id = $settlement,
                currency = $currency, foreign_amount = $foreign, exchange_rate_e8 = $rate, exchange_rate_source = $rateSource
            WHERE id = $id
            """,
            [("$id", id), .. Values(entry.Document)]);
        if (!current.IsPosted)
        {
            AddDraft(connection, id, entry.Voucher);
        }
    }

    /// <summary>移除登錄，並刪除還沒過帳的傳票草稿。資料仍保留，但不能再修改。</summary>
    public void Remove(Ulid id) => _database.Write(connection =>
    {
        var current = Get(connection, id);
        if (!current.IsPosted)
        {
            DeleteDraft(connection, current);
        }

        connection.Execute(
            "UPDATE tax_document SET removed_at_utc = $now WHERE id = $id", ("$id", id), ("$now", _database.TimeProvider.UtcText()));
    });

    /// <summary>沖銷已過帳的傳票，讓憑證可以修改，並先建立同樣內容的草稿。</summary>
    public void Reopen(Ulid id, DateOnly date, string reversalDescription, VoucherContent? voucher) => _database.Write(connection =>
    {
        var current = Get(connection, id);
        if (current is not { IsPosted: true, VoucherId: { } voucherId })
        {
            throw new AccountingException(AccountingError.ReversalTargetInvalid);
        }

        VoucherStore.Reverse(connection, _database.TimeProvider, voucherId, date, reversalDescription);
        AddDraft(connection, id, voucher);
    });

    /// <summary>依日期過帳，任何一張失敗時全部不過帳。</summary>
    /// <returns>過帳的張數。</returns>
    public int PostDrafts(IReadOnlyCollection<Ulid> documentIds) => _database.Write(connection =>
    {
        var vouchers = documentIds.Select(id => Get(connection, id))
            .Where(document => document is { VoucherId: not null, IsPosted: false })
            .Select(document => (Id: document.VoucherId!.Value, VoucherStore.Get(connection, document.VoucherId.Value).Content))
            .OrderBy(voucher => voucher.Content.Date).ThenBy(voucher => voucher.Id).ToList();
        foreach (var (id, content) in vouchers)
        {
            VoucherStore.EnsureAccountsActive(connection, content.Lines);
            VoucherStore.Post(connection, _database.TimeProvider, id);
        }

        return vouchers.Count;
    });

    private Ulid Insert(SqliteConnection connection, DocumentEntry entry, string source)
    {
        var id = Ulid.NewUlid();
        connection.Execute(
            """
            INSERT INTO tax_document (
                id, type, number, number_end, document_month, issued_on, filing_period, counterpart_tax_id, counterpart_name,
                amount, tax, treatment, customs, is_fixed_asset, non_deductible_reason, description,
                account_id, settlement_account_id, currency, foreign_amount, exchange_rate_e8, exchange_rate_source, source, created_at_utc)
            VALUES (
                $id, $type, $number, $numberEnd, $month, $issued, $period, $taxId, $name,
                $amount, $tax, $treatment, $customs, $asset, $reason, $description,
                $account, $settlement, $currency, $foreign, $rate, $rateSource, $source, $now)
            """,
            [("$id", id), ("$source", source), ("$now", _database.TimeProvider.UtcText()), .. Values(entry.Document)]);
        AddDraft(connection, id, entry.Voucher);
        return id;
    }

    private void AddDraft(SqliteConnection connection, Ulid documentId, VoucherContent? voucher)
    {
        if (voucher is null)
        {
            return;
        }

        VoucherStore.EnsureAccountsActive(connection, voucher.Lines);
        var voucherId = VoucherStore.InsertDraft(connection, _database.TimeProvider, voucher, reversesId: null);
        connection.Execute(
            "INSERT INTO document_voucher (id, document_id, voucher_id, created_at_utc) VALUES ($id, $document, $voucher, $now)",
            ("$id", Ulid.NewUlid()), ("$document", documentId), ("$voucher", voucherId), ("$now", _database.TimeProvider.UtcText()));
    }

    private static void DeleteDraft(SqliteConnection connection, StoredDocument document)
    {
        if (document.VoucherId is { } voucherId)
        {
            connection.Execute("DELETE FROM document_voucher WHERE voucher_id = $id", ("$id", voucherId));
            VoucherStore.DeleteDraft(connection, voucherId);
        }
    }

    /// <summary>沒有移除的憑證，依登錄順序。</summary>
    internal static IReadOnlyList<StoredDocument> ListActive(SqliteConnection connection, AccountingMonth filingPeriod) =>
        [.. Query(connection, id: null, filingPeriod).Where(document => !document.IsRemoved).OrderBy(document => document.Id)];

    internal static StoredDocument Get(SqliteConnection connection, Ulid id) =>
        Query(connection, id, filingPeriod: null).SingleOrDefault() ?? throw new AccountingException(AccountingError.DocumentMissing);

    private static List<StoredDocument> Query(SqliteConnection connection, Ulid? id, AccountingMonth? filingPeriod) => connection.Query(
        """
        SELECT tax_document.id, type, tax_document.number, number_end, document_month, issued_on, filing_period,
               counterpart_tax_id, counterpart_name, amount, tax, treatment, customs, is_fixed_asset, non_deductible_reason,
               tax_document.description, account_id, settlement_account_id, removed_at_utc IS NOT NULL,
               voucher.id, voucher.number_year, voucher.number_seq,
               (SELECT count(*) FROM attachment WHERE document_id = tax_document.id AND removed_at_utc IS NULL),
               EXISTS (
                   SELECT 1 FROM vat_return_document JOIN vat_return ON vat_return.id = return_id
                   WHERE document_id = tax_document.id AND vat_return.status = 'filed'),
               currency, foreign_amount, exchange_rate_e8, exchange_rate_source,
               EXISTS (
                   SELECT 1 FROM paypal_posting WHERE document_id = tax_document.id
                   AND NOT EXISTS (SELECT 1 FROM voucher AS reversal WHERE reversal.reverses_voucher_id = paypal_posting.voucher_id))
        FROM tax_document
        LEFT JOIN (
            SELECT document_id, voucher_id FROM document_voucher
            WHERE NOT EXISTS (SELECT 1 FROM voucher AS reversal WHERE reversal.reverses_voucher_id = document_voucher.voucher_id)
        ) AS link ON link.document_id = tax_document.id
        LEFT JOIN voucher ON voucher.id = link.voucher_id
        WHERE ($id IS NULL OR tax_document.id = $id) AND ($period IS NULL OR filing_period = $period)
        ORDER BY document_month DESC, issued_on DESC, tax_document.id DESC
        """,
        Read, ("$id", id), ("$period", filingPeriod));

    private static StoredDocument Read(SqliteDataReader reader) => new(
        reader.GetUlid(0),
        new TaxDocument
        {
            Type = DocumentType.FromCode(reader.GetString(1)),
            Number = reader.GetString(2),
            NumberEnd = reader.GetStringOrNull(3),
            Month = AccountingMonth.Parse(reader.GetString(4)),
            IssuedOn = reader.GetDateOrNull(5),
            FilingPeriod = AccountingMonth.Parse(reader.GetString(6)),
            CounterpartTaxId = reader.GetStringOrNull(7),
            CounterpartName = reader.GetString(8),
            Amount = reader.GetTwd(9),
            Tax = reader.GetTwd(10),
            Treatment = Treatments.Single(pair => pair.Value == reader.GetString(11)).Key,
            Customs = reader.GetStringOrNull(12),
            IsFixedAsset = reader.GetBoolean(13),
            NonDeductible = reader.IsDBNull(14) ? null : Reasons.Single(pair => pair.Value == reader.GetString(14)).Key,
            Description = reader.GetString(15),
            AccountId = reader.GetUlidOrNull(16),
            SettlementAccountId = reader.GetUlidOrNull(17),
            Foreign = VoucherStore.ReadForeign(reader, 24),
            RateSource = reader.GetStringOrNull(27) ?? "",
        },
        reader.GetBoolean(18),
        reader.GetUlidOrNull(19),
        reader.IsDBNull(20) ? null : new VoucherNumber(reader.GetInt32(20), reader.GetInt32(21)),
        reader.GetInt32(22),
        reader.GetBoolean(23),
        reader.GetBoolean(28));

    private static (string, object?)[] Values(TaxDocument document) =>
    [
        ("$type", document.Type.Code),
        ("$number", document.Number),
        ("$numberEnd", document.NumberEnd),
        ("$month", document.Month),
        ("$issued", document.IssuedOn),
        ("$period", document.FilingPeriod),
        ("$taxId", document.CounterpartTaxId),
        ("$name", document.CounterpartName),
        ("$amount", MinorUnits.FromAmount(document.Amount, Currency.Twd)),
        ("$tax", MinorUnits.FromAmount(document.Tax, Currency.Twd)),
        ("$treatment", Treatments[document.Treatment]),
        ("$customs", document.Customs),
        ("$asset", document.IsFixedAsset),
        ("$reason", document.NonDeductible is { } reason ? Reasons[reason] : null),
        ("$description", document.Description),
        ("$account", document.AccountId),
        ("$settlement", document.SettlementAccountId),
        ("$currency", document.Foreign?.Currency.Code),
        ("$foreign", document.Foreign is { } foreign ? MinorUnits.FromAmount(foreign.Amount, foreign.Currency) : null),
        ("$rate", document.Foreign is { } rated ? ExchangeRate.ToStored(rated.Rate) : null),
        ("$rateSource", document.Foreign is null ? null : document.RateSource),
    ];
}
