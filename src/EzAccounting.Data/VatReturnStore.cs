using System.Globalization;
using EzAccounting.Core;
using Microsoft.Data.Sqlite;

namespace EzAccounting.Data;

public enum VatReturnStatus
{
    Generated,
    Filed,
    Cancelled,
}

/// <param name="Period">期別的最後一個月。</param>
/// <param name="MediaFile">產生時的 .TXT 完整內容。</param>
/// <param name="ReturnFile">產生時的 .TET_U 完整內容。</param>
/// <param name="FiledOn">使用者填寫的申報日期（台灣日期）。</param>
/// <param name="Settlement">結轉傳票的號碼；沒有申報，或沒有金額可以結轉時為 null。</param>
public sealed record StoredReturn(
    Ulid Id, AccountingMonth Period, VatReturnStatus Status, string BusinessTaxId, byte[] MediaFile, byte[] ReturnFile,
    DateTimeOffset GeneratedAt, DateOnly? FiledOn, VoucherNumber? Settlement);

/// <summary>計算一期申報內容需要的資料，全部取自同一個時間點。</summary>
/// <param name="Documents">列入這一期的憑證，依登錄順序；已申報時是申報當時的憑證。</param>
/// <param name="Current">這一期最後一次產生的紀錄；已申報時是申報的那一筆。</param>
/// <param name="LastFiled">全部期別中，最近一次申報的紀錄。</param>
/// <param name="CarriedForwardBalance">帳上的留抵稅額。</param>
/// <param name="EarliestPeriod">有憑證的最早一期；沒有憑證時為 null。</param>
public sealed record ReturnSources(
    CompanyProfile Company, IReadOnlyList<StoredDocument> Documents, StoredReturn? Current, StoredReturn? LastFiled, decimal CarriedForwardBalance,
    AccountingMonth? EarliestPeriod);

/// <param name="Voucher">結轉傳票；沒有金額可以結轉時為 null。</param>
public sealed record ReturnFiling(byte[] MediaFile, byte[] ReturnFile, VoucherContent? Voucher);

/// <summary>營業稅申報紀錄。內容由稅務模組計算，這裡只負責保存、鎖定與結轉。</summary>
public sealed class VatReturnStore
{
    // 商業會計項目表只有所得稅的退稅項目，所以自訂；同一類的編號使用到 1213
    private const string RefundAccountName = "應收營業稅退稅款";
    private const int FirstRefundAccountCode = 1216;

    private static readonly IReadOnlyDictionary<string, VatReturnStatus> Statuses = new Dictionary<string, VatReturnStatus>
    {
        ["generated"] = VatReturnStatus.Generated,
        ["filed"] = VatReturnStatus.Filed,
        ["cancelled"] = VatReturnStatus.Cancelled,
    };

    private readonly LedgerDatabase _database;

    internal VatReturnStore(LedgerDatabase database) => _database = database;

    /// <summary>全部的紀錄，依產生順序，包含已取消的。</summary>
    public IReadOnlyList<StoredReturn> List() => _database.Read(connection => Query(connection, period: null));

    /// <summary>已申報的期別，由早到晚。</summary>
    public IReadOnlyList<AccountingMonth> FiledPeriods() => _database.Read(connection => connection.Query(
        "SELECT period FROM vat_return WHERE status = 'filed' ORDER BY period", reader => AccountingMonth.Parse(reader.GetString(0))));

    public ReturnSources Sources(AccountingMonth period) => _database.Read(connection => Sources(connection, period));

    /// <summary>保存產生的檔案。和最後一次產生的內容相同時，不會重複保存。</summary>
    public void SaveGenerated(AccountingMonth period, string businessTaxId, byte[] mediaFile, byte[] returnFile) => _database.Write(connection =>
    {
        if (Current(connection, period) is { Status: VatReturnStatus.Generated } current
            && current.BusinessTaxId == businessTaxId && IsSame(current, mediaFile, returnFile))
        {
            return;
        }

        connection.Execute(
            """
            INSERT INTO vat_return (id, period, status, business_tax_id, media_file, return_file, generated_at_utc)
            VALUES ($id, $period, 'generated', $taxId, $media, $return, $now)
            """,
            ("$id", Ulid.NewUlid()), ("$period", period), ("$taxId", businessTaxId), ("$media", mediaFile), ("$return", returnFile),
            ("$now", _database.TimeProvider.UtcText()));
    });

    /// <summary>標示已申報：鎖住這一期的憑證，並過帳結轉傳票。全部成功或全部不生效。</summary>
    /// <param name="prepare">以目前的資料重新計算；第二個參數依角色取得科目，需要時才新增退稅款科目。</param>
    /// <exception cref="AccountingException">重新計算的內容和最後一次產生的檔案不同。</exception>
    public void MarkFiled(AccountingMonth period, DateOnly filedOn, Func<ReturnSources, Func<string, Ulid>, ReturnFiling> prepare) =>
        _database.Write(connection =>
        {
            var sources = Sources(connection, period);
            if (sources.Current is not { Status: not VatReturnStatus.Cancelled } current)
            {
                throw new AccountingException(AccountingError.ReturnMissing);
            }

            if (current.Status == VatReturnStatus.Filed)
            {
                throw new AccountingException(AccountingError.ReturnFiled);
            }

            var filing = prepare(sources, role => AccountOf(connection, role));
            if (!IsSame(current, filing.MediaFile, filing.ReturnFile))
            {
                throw new AccountingException(AccountingError.ReturnOutdated);
            }

            Ulid? voucherId = null;
            if (filing.Voucher is { } voucher)
            {
                VoucherStore.EnsureAccountsActive(connection, voucher.Lines);
                voucherId = VoucherStore.InsertDraft(connection, _database.TimeProvider, voucher, reversesId: null);
                VoucherStore.Post(connection, _database.TimeProvider, voucherId.Value);
            }

            foreach (var document in sources.Documents)
            {
                connection.Execute(
                    "INSERT INTO vat_return_document (id, return_id, document_id) VALUES ($id, $return, $document)",
                    ("$id", Ulid.NewUlid()), ("$return", current.Id), ("$document", document.Id));
            }

            connection.Execute(
                """
                UPDATE vat_return SET status = 'filed', filed_on = $filedOn, filed_at_utc = $now, settlement_voucher_id = $voucher
                WHERE id = $id
                """,
                ("$id", current.Id), ("$filedOn", filedOn), ("$now", _database.TimeProvider.UtcText()), ("$voucher", voucherId));
        });

    /// <summary>取消最近一期的申報紀錄：解除憑證的鎖定，並沖銷結轉傳票。紀錄仍保留。</summary>
    /// <param name="reversal">由結轉傳票決定沖銷的日期與說明。</param>
    public void Cancel(AccountingMonth period, Func<Voucher, (DateOnly Date, string Description)> reversal) => _database.Write(connection =>
    {
        if (Current(connection, period) is not { Status: VatReturnStatus.Filed } current)
        {
            throw new AccountingException(AccountingError.ReturnMissing);
        }

        var voucherId = connection.Query(
            "SELECT settlement_voucher_id FROM vat_return WHERE id = $id", reader => reader.GetUlidOrNull(0), ("$id", current.Id)).Single();

        // 觸發器不准沖銷已申報的結轉傳票，所以要先取消
        connection.Execute(
            "UPDATE vat_return SET status = 'cancelled', cancelled_at_utc = $now WHERE id = $id",
            ("$id", current.Id), ("$now", _database.TimeProvider.UtcText()));
        if (voucherId is { } id)
        {
            var (date, description) = reversal(VoucherStore.Get(connection, id));
            VoucherStore.Reverse(connection, _database.TimeProvider, id, date, description);
        }
    });

    private static ReturnSources Sources(SqliteConnection connection, AccountingMonth period)
    {
        var current = Current(connection, period);
        var filed = connection.Query(
            "SELECT document_id FROM vat_return_document WHERE return_id = $id", reader => reader.GetUlid(0),
            ("$id", current is { Status: VatReturnStatus.Filed } ? current.Id : null)).ToHashSet();

        // 申報後才補登的收據不在當時的申報內容裡
        var documents = DocumentStore.ListActive(connection, period)
            .Where(document => current is not { Status: VatReturnStatus.Filed } || filed.Contains(document.Id)).ToList();
        return new ReturnSources(
            CompanyStore.Find(connection) ?? throw new InvalidOperationException("尚未設定公司。"), documents, current,
            Query(connection, period: null).Where(item => item.Status == VatReturnStatus.Filed).MaxBy(item => item.Period),
            AccountStore.PostedBalance(connection, AccountRole.VatCarriedForward),
            connection.Query(
                "SELECT min(filing_period) FROM tax_document WHERE removed_at_utc IS NULL",
                reader => reader.IsDBNull(0) ? (AccountingMonth?)null : AccountingMonth.Parse(reader.GetString(0))).Single());
    }

    private static StoredReturn? Current(SqliteConnection connection, AccountingMonth period)
    {
        var returns = Query(connection, period);
        return returns.Find(item => item.Status == VatReturnStatus.Filed) ?? returns.LastOrDefault();
    }

    private static List<StoredReturn> Query(SqliteConnection connection, AccountingMonth? period) => connection.Query(
        """
        SELECT vat_return.id, period, vat_return.status, business_tax_id, media_file, return_file, generated_at_utc, filed_on,
               voucher.number_year, voucher.number_seq
        FROM vat_return LEFT JOIN voucher ON voucher.id = settlement_voucher_id
        WHERE $period IS NULL OR period = $period
        ORDER BY vat_return.id
        """,
        reader => new StoredReturn(
            reader.GetUlid(0), AccountingMonth.Parse(reader.GetString(1)), Statuses[reader.GetString(2)], reader.GetString(3),
            reader.GetFieldValue<byte[]>(4), reader.GetFieldValue<byte[]>(5),
            DateTimeOffset.Parse(reader.GetString(6), CultureInfo.InvariantCulture), reader.GetDateOrNull(7),
            reader.IsDBNull(8) ? null : new VoucherNumber(reader.GetInt32(8), reader.GetInt32(9))),
        ("$period", period?.ToString()));

    private static bool IsSame(StoredReturn stored, byte[] mediaFile, byte[] returnFile) =>
        stored.MediaFile.AsSpan().SequenceEqual(mediaFile) && stored.ReturnFile.AsSpan().SequenceEqual(returnFile);

    private static Ulid AccountOf(SqliteConnection connection, string role)
    {
        if (AccountStore.FindByRole(connection, role) is { } account)
        {
            return account.Id;
        }

        if (role != AccountRole.VatRefund)
        {
            throw new InvalidOperationException($"缺少科目 {role}。");
        }

        // 第一次退稅時才新增，新公司與舊資料庫走同一條路
        var used = connection.Query("SELECT code FROM account", reader => reader.GetString(0)).ToHashSet();
        var code = FirstRefundAccountCode;
        while (used.Contains(code.ToString(CultureInfo.InvariantCulture)))
        {
            code++;
        }

        var added = new Account(
            Ulid.NewUlid(), code.ToString(CultureInfo.InvariantCulture), RefundAccountName, AccountType.Asset, AccountRole.VatRefund, IsActive: true);
        AccountStore.Insert(connection, added);
        return added.Id;
    }
}
