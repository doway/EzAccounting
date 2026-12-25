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
    DateOnly? EstablishedOn = null,
    TaxFiler? Filer = null);

/// <summary>營業稅申報書必填的縣市與申報人。沒有填的文字是空字串。</summary>
/// <param name="County">縣市別代號，一個英文字母；還沒選時為 null。</param>
/// <param name="Name">空白時使用公司的負責人。</param>
public sealed record TaxFiler(string? County = null, string Name = "", string PhoneArea = "", string Phone = "", string PhoneExtension = "");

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
                representative, address, established_on, opened_on, created_at_utc,
                county, filer_name, filer_phone_area, filer_phone, filer_phone_extension)
            VALUES (
                $id, 1, $name, $taxId, $registration, $representative, $address, $established, $opened, $now,
                $county, $filer, $phoneArea, $phone, $extension)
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
            representative = $representative, address = $address, established_on = $established, opened_on = $opened,
            county = $county, filer_name = $filer, filer_phone_area = $phoneArea, filer_phone = $phone, filer_phone_extension = $extension
        """,
        [("$opened", profile.OpenedOn), .. Details(profile)]));

    internal static CompanyProfile? Find(SqliteConnection connection) => connection.Query(
        """
        SELECT name, opened_on, business_tax_id, tax_registration_number, representative, address, established_on,
               county, filer_name, filer_phone_area, filer_phone, filer_phone_extension
        FROM company
        """,
        reader => new CompanyProfile(
            reader.GetString(0), reader.GetDate(1), reader.GetStringOrNull(2), reader.GetStringOrNull(3),
            reader.GetString(4), reader.GetString(5), reader.GetDateOrNull(6),
            new TaxFiler(
                reader.GetStringOrNull(7), reader.GetString(8), reader.GetString(9), reader.GetString(10), reader.GetString(11)))).SingleOrDefault();

    private static (string, object?)[] Details(CompanyProfile profile) =>
    [
        ("$name", profile.Name),
        ("$taxId", profile.BusinessTaxId),
        ("$registration", profile.TaxRegistrationNumber),
        ("$representative", profile.Representative),
        ("$address", profile.Address),
        ("$established", profile.EstablishedOn),
        ("$county", profile.Filer?.County),
        ("$filer", profile.Filer?.Name ?? ""),
        ("$phoneArea", profile.Filer?.PhoneArea ?? ""),
        ("$phone", profile.Filer?.Phone ?? ""),
        ("$extension", profile.Filer?.PhoneExtension ?? ""),
    ];
}
