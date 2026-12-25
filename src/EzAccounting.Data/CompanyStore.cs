using EzAccounting.Core;
using Microsoft.Data.Sqlite;

namespace EzAccounting.Data;

/// <param name="BusinessTaxId">統一編號；公司成立前沒有。</param>
/// <param name="TaxRegistrationNumber">稅籍編號；公司成立前沒有。</param>
/// <param name="OpenedOn">帳務開始日，設定後不可修改。</param>
public sealed record CompanyProfile(
    string Name,
    DateOnly OpenedOn,
    string? BusinessTaxId = null,
    string? TaxRegistrationNumber = null,
    string Representative = "",
    string Address = "",
    DateOnly? EstablishedOn = null);

public sealed class CompanyStore
{
    private readonly LedgerDatabase _database;

    internal CompanyStore(LedgerDatabase database) => _database = database;

    /// <returns>尚未設定時為 null。</returns>
    public CompanyProfile? Find() => _database.Read(Find);

    /// <summary>建立公司、預設科目與到今天為止的會計期間；有資本額時一併過帳。全部成功或全部不生效。</summary>
    public void SetUp(CompanyProfile profile, decimal capital) => _database.Write(connection =>
    {
        connection.Execute(
            """
            INSERT INTO company (
                id, singleton, name, business_tax_id, tax_registration_number,
                representative, address, established_on, opened_on, created_at_utc)
            VALUES ($id, 1, $name, $taxId, $registration, $representative, $address, $established, $opened, $now)
            """,
            [("$id", Ulid.NewUlid()), ("$opened", profile.OpenedOn), ("$now", _database.TimeProvider.UtcText()), .. Details(profile)]);

        foreach (var (code, name, type, role) in PresetAccounts.All)
        {
            AccountStore.Insert(connection, new Account(Ulid.NewUlid(), code, name, type, role, IsActive: true));
        }

        var today = TaiwanDate.Today(_database.TimeProvider);
        PeriodStore.EnsureThrough(connection, AccountingMonth.Of(today > profile.OpenedOn ? today : profile.OpenedOn));

        if (capital > 0)
        {
            var lines = SimpleEntry.Transfer(
                capital, from: AccountStore.ByRole(connection, AccountRole.Capital).Id, to: AccountStore.ByRole(connection, AccountRole.Bank).Id);
            var id = VoucherStore.InsertDraft(
                connection, _database.TimeProvider, new VoucherContent(VoucherKind.Opening, profile.OpenedOn, "開業資本額", lines), reversesId: null);
            VoucherStore.Post(connection, _database.TimeProvider, id);
        }
    });

    /// <summary>修改公司資料。帳務開始日不同時會被拒絕。</summary>
    public void Update(CompanyProfile profile) => _database.Write(connection => connection.Execute(
        """
        UPDATE company SET
            name = $name, business_tax_id = $taxId, tax_registration_number = $registration,
            representative = $representative, address = $address, established_on = $established, opened_on = $opened
        """,
        [("$opened", profile.OpenedOn), .. Details(profile)]));

    internal static CompanyProfile? Find(SqliteConnection connection) => connection.Query(
        """
        SELECT name, opened_on, business_tax_id, tax_registration_number, representative, address, established_on
        FROM company
        """,
        reader => new CompanyProfile(
            reader.GetString(0), reader.GetDate(1), reader.GetStringOrNull(2), reader.GetStringOrNull(3),
            reader.GetString(4), reader.GetString(5), reader.GetDateOrNull(6))).SingleOrDefault();

    private static (string, object?)[] Details(CompanyProfile profile) =>
    [
        ("$name", profile.Name),
        ("$taxId", profile.BusinessTaxId),
        ("$registration", profile.TaxRegistrationNumber),
        ("$representative", profile.Representative),
        ("$address", profile.Address),
        ("$established", profile.EstablishedOn),
    ];
}
