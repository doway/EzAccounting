using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using EzAccounting.Data;
using EzAccounting.Desktop;
using EzAccounting.Tests.Rules;
using EzAccounting.Tests.Tax;
using Microsoft.Data.Sqlite;

namespace EzAccounting.Tests.Desktop;

/// <summary>
/// 用過去版本實際建立的資料庫升級。測試檔的內容是假資料：資本 100,000、4 張已過帳的支出（其中 1 張已沖銷）、1 張草稿，2026-01 已關帳。
/// </summary>
public sealed class UpgradeTests() : WindowTest("2026-03-20 09:00")
{
    private static readonly string[] OldTables = ["company", "account", "accounting_period", "voucher", "voucher_line"];

    [AvaloniaTheory]
    [InlineData("0.2.0")]
    public async Task 舊版資料庫升級後內容不變而且可以繼續使用(string version)
    {
        var database = Path.Combine(DataDirectory, "ezaccounting.db");
        File.Copy(Path.Combine(RepositoryFiles.Root, "tests/EzAccounting.Tests/Data", $"ezaccounting-{version}.db"), database);
        var before = Dump(database);

        var window = await OpenAsync(setUp: false);

        Assert.True(Find<SelectableTextBlock>(window, "BackupText").IsVisible);
        Assert.Equal(before, Dump(database));
        Assert.Equal(before, Dump(Shell(window).Data.BackupPath!));
        var vouchers = Page<VouchersViewModel>(window);
        Assert.Equal(7, vouchers.Items.Count);
        vouchers.Selected = vouchers.Items.Single(row => row.Item.Number == "2026-0005");
        Settle(window);
        Assert.Equal("已被 2026-0006 沖銷", vouchers.DetailLinks);

        var shell = Shell(window);
        var documents = shell.Pages.OfType<DocumentsViewModel>().Single();
        shell.SelectedPage = documents;
        Settle(window);
        Click(window, "NewDocumentButton");
        documents.Editor!.Date = new DateTime(2026, 2, 10);
        Type(window, "NumberBox", "AB12345678");
        Type(window, "CounterpartTaxIdBox", Documents.Other);
        Type(window, "DocumentAmountBox", "1000");
        Choose(window, "PurposeBox", "6113 文具用品");
        Choose(window, "SettlementBox", "1113 銀行存款");
        Click(window, "SaveDocumentButton");
        Click(window, "PostDocumentButton");
        Assert.Equal("傳票 2026-0007", Find<TextBlock>(window, "DocumentVoucher").Text);
    }

    private static string Dump(string path)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        connection.Open();
        return string.Join('\n', OldTables.SelectMany(table =>
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT * FROM {table} ORDER BY id";
            using var reader = command.ExecuteReader();
            var rows = new List<string>();
            while (reader.Read())
            {
                rows.Add(string.Join('|', Enumerable.Range(0, reader.FieldCount)
                    .Select(i => reader.GetValue(i) is byte[] bytes ? Convert.ToHexString(bytes) : $"{reader.GetValue(i)}")));
            }

            return rows;
        }));
    }
}
