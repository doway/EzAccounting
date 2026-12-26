using EzAccounting.Core;
using EzAccounting.Data;
using EzAccounting.Tests.Tax;
using Microsoft.Data.Sqlite;

namespace EzAccounting.Tests.Data;

/// <summary>規格 FR-017、SC-004：已申報的期別，繞過程式直接下 SQL 也不能竄改。今天是 2026-03-10，已申報 2026 年 1–2 月。</summary>
public sealed class VatReturnStoreTests : IDisposable
{
    private static readonly AccountingMonth Period = new(2026, 2);

    private readonly TestLedger _book = new();
    private readonly Ulid _document;
    private readonly Ulid _next;
    private readonly Ulid _receipt;

    public VatReturnStoreTests()
    {
        _document = Add(Purchase("AB00000001"));
        _receipt = Add(Purchase("") with { Type = DocumentType.Receipt, Tax = 0 });
        _book.Ledger.Documents.PostDrafts([_document, _receipt]);
        Generate(Period);
        File(Period);
        _next = Add(Purchase("AB00000002") with { FilingPeriod = new AccountingMonth(2026, 4) });
    }

    private VatReturnStore Store => _book.Ledger.Returns;

    public void Dispose() => _book.Dispose();

    [Fact]
    public void 保存完整的檔案內容()
    {
        var stored = Assert.Single(Store.List());

        Assert.Equal((Period, VatReturnStatus.Filed, Documents.Company), (stored.Period, stored.Status, stored.BusinessTaxId));
        Assert.Empty(stored.MediaFile);
        Assert.Equal([1, 2, 3], stored.ReturnFile);
        Assert.Equal((new DateOnly(2026, 3, 9), "2026-0003"), (stored.FiledOn!.Value, stored.Settlement.ToString()));
        Assert.Equal([Period], Store.FiledPeriods());
        Assert.Equal([_document, _receipt], Store.Sources(Period).Documents.Select(document => document.Id));
        Assert.True(_book.Ledger.Documents.Get(_document).IsFiled);
        Assert.False(_book.Ledger.Documents.Get(_next).IsFiled);
    }

    [Fact]
    public void 內容相同時不重複保存()
    {
        var period = new AccountingMonth(2026, 4);
        Generate(period, 1);
        Generate(period, 1);
        Generate(period, 2);
        Generate(period, 1);

        Assert.Equal([1, 2, 1], Store.List().Where(item => item.Period == period).Select(item => (int)item.ReturnFile[0]));
    }

    [Theory]
    // 申報紀錄
    [InlineData("DELETE FROM vat_return", "return_locked")]
    [InlineData("UPDATE vat_return SET return_file = x'09'", "return_locked")]
    [InlineData("UPDATE vat_return SET media_file = x'09'", "return_locked")]
    [InlineData("UPDATE vat_return SET filed_on = '2026-03-08'", "return_locked")]
    [InlineData("UPDATE vat_return SET status = 'generated', filed_on = NULL, filed_at_utc = NULL, settlement_voucher_id = NULL", "return_locked")]
    [InlineData("UPDATE vat_return SET settlement_voucher_id = NULL", "return_locked")]
    [InlineData("UPDATE vat_return SET status = 'cancelled', cancelled_at_utc = 'x', return_file = x'09'", "return_locked")]
    [InlineData("INSERT OR REPLACE INTO vat_return (id, period, status, business_tax_id, media_file, return_file, generated_at_utc) SELECT id, '2026-04', 'generated', business_tax_id, x'09', x'09', '' FROM vat_return", "return_locked")]
    [InlineData("INSERT INTO vat_return (id, period, status, business_tax_id, media_file, return_file, generated_at_utc) VALUES ($new, '2026-02', 'generated', '12345675', x'09', x'09', '')", "return_filed")]
    [InlineData("INSERT INTO vat_return (id, period, status, business_tax_id, media_file, return_file, generated_at_utc, filed_on, filed_at_utc) VALUES ($new, '2026-04', 'filed', '12345675', x'09', x'09', '', '2026-05-01', '')", "return_locked")]
    [InlineData("DELETE FROM vat_return_document", "return_locked")]
    [InlineData("UPDATE vat_return_document SET document_id = $next WHERE document_id = $document", "return_locked")]
    [InlineData("INSERT INTO vat_return_document SELECT $new, return_id, $next FROM vat_return_document LIMIT 1", "return_locked")]
    [InlineData("INSERT OR REPLACE INTO vat_return_document SELECT id, return_id, $next FROM vat_return_document WHERE document_id = $document", "return_locked")]
    // 憑證
    [InlineData("UPDATE tax_document SET amount = 200000, account_id = NULL, settlement_account_id = NULL WHERE id = $document", "document_posted|return_filed")]
    [InlineData("UPDATE tax_document SET filing_period = '2026-04' WHERE id = $document", "return_filed")]
    [InlineData("UPDATE tax_document SET is_fixed_asset = 1 WHERE id = $document", "document_posted|return_filed")]
    [InlineData("UPDATE tax_document SET removed_at_utc = 'x' WHERE id = $document", "document_posted|return_filed")]
    [InlineData("UPDATE tax_document SET removed_at_utc = 'x' WHERE id = $receipt", "document_posted|return_filed")]
    [InlineData("UPDATE tax_document SET filing_period = '2026-02' WHERE id = $next", "return_filed")]
    [InlineData("INSERT INTO tax_document SELECT $new, type, 'AB00000009', number_end, document_month, issued_on, '2026-02', counterpart_tax_id, counterpart_name, amount, tax, treatment, customs, is_fixed_asset, non_deductible_reason, description, NULL, NULL, source, created_at_utc, NULL, NULL, NULL, NULL, NULL FROM tax_document WHERE id = $next", "return_filed")]
    // 傳票
    [InlineData("INSERT INTO voucher (id, kind, voucher_date, description, status, reverses_voucher_id, created_at_utc) SELECT $new, 'reversal', '2026-03-01', '', 'draft', voucher_id, '' FROM document_voucher WHERE document_id = $document", "return_filed")]
    [InlineData("INSERT INTO voucher (id, kind, voucher_date, description, status, reverses_voucher_id, created_at_utc) SELECT $new, 'reversal', '2026-03-01', '', 'draft', voucher_id, '' FROM document_voucher WHERE document_id = $receipt", "return_filed")]
    [InlineData("INSERT INTO voucher (id, kind, voucher_date, description, status, reverses_voucher_id, created_at_utc) SELECT $new, 'reversal', '2026-03-01', '', 'draft', settlement_voucher_id, '' FROM vat_return", "return_filed")]
    public void 直接下SQL竄改已申報的內容會被資料庫拒絕(string sql, string codes)
    {
        var before = Dump();

        var exception = Assert.Throws<SqliteException>(() => Execute(sql));

        Assert.True(exception.SqliteErrorCode == 19, exception.Message);
        Assert.Contains(codes.Split('|'), code => exception.Message.Contains(code, StringComparison.Ordinal));
        Assert.Equal(before, Dump());
    }

    [Fact]
    public void 申報後仍可修改名稱與說明()
    {
        Execute("UPDATE tax_document SET counterpart_name = '新名稱', description = '新說明' WHERE id = $document");

        Assert.Equal("新名稱", _book.Ledger.Documents.Get(_document).Document.CounterpartName);
    }

    [Fact]
    public void 必須依期別順序申報()
    {
        _book.Clock.Now = _book.Clock.Now.AddMonths(6);
        var later = new AccountingMonth(2026, 6);
        Generate(later);
        Generate(new AccountingMonth(2026, 4));

        AssertRejected(AccountingError.ReturnNotNext, () => File(later));

        _book.Ledger.Documents.PostDrafts([_next]);
        File(new AccountingMonth(2026, 4));
        File(later);
        Assert.Equal(3, Store.FiledPeriods().Count);
        AssertRejected(AccountingError.ReturnNotLatest, () => Cancel(Period));
        AssertRejected(AccountingError.ReturnNotLatest, () => Cancel(new AccountingMonth(2026, 4)));
    }

    [Fact]
    public void 重新計算的內容不同時不能標示已申報()
    {
        _book.Clock.Now = _book.Clock.Now.AddMonths(2);
        var period = new AccountingMonth(2026, 4);
        AssertRejected(AccountingError.ReturnMissing, () => File(period));
        Generate(period, 1);
        var before = Dump();

        AssertRejected(AccountingError.ReturnOutdated, () => File(period, 2));
        AssertRejected(AccountingError.ReturnFiled, () => File(Period));

        Assert.Equal(before, Dump());
    }

    [Fact]
    public void 取消後沖銷結轉傳票並解除鎖定()
    {
        Cancel(Period);

        Assert.Equal(VatReturnStatus.Cancelled, Assert.Single(Store.List()).Status);
        Assert.Empty(Store.FiledPeriods());
        Assert.False(_book.Ledger.Documents.Get(_document).IsFiled);
        Assert.Equal(["2026-0004", "2026-0003"], _book.Ledger.Vouchers.List().Where(voucher => voucher.Number?.Sequence > 2).Select(voucher => voucher.Number.ToString()));
        Assert.True(_book.Ledger.Vouchers.List().Single(voucher => voucher.Number?.Sequence == 3).IsReversed);
        AssertRejected(AccountingError.ReturnMissing, () => Cancel(Period));

        _book.Ledger.Documents.Reopen(_document, new DateOnly(2026, 3, 10), "更正", null);
        _book.Ledger.Documents.Remove(_document);
        Generate(Period, 7);
        File(Period, 7);
        Assert.Equal([_receipt], Store.Sources(Period).Documents.Select(document => document.Id));
        Assert.Equal(2, Store.List().Count);
    }

    [Fact]
    public void 申報後補登的收據不列入當時的內容()
    {
        var late = Add(Purchase("") with { Type = DocumentType.Receipt, Tax = 0 });

        Assert.Equal([_document, _receipt], Store.Sources(Period).Documents.Select(document => document.Id));
        Assert.False(_book.Ledger.Documents.Get(late).IsFiled);
        _book.Ledger.Documents.Remove(late);
    }

    [Fact]
    public void 沒有收錄全部憑證時資料庫不接受申報()
    {
        Cancel(Period);
        Generate(Period);

        var exception = Assert.Throws<SqliteException>(() => Execute(
            "UPDATE vat_return SET status = 'filed', filed_on = '2026-03-09', filed_at_utc = 'x' WHERE status = 'generated'"));

        Assert.Contains("return_outdated", exception.Message);
    }

    private void Generate(AccountingMonth period, byte content = 1) => Store.SaveGenerated(period, Documents.Company, [], [content, 2, 3]);

    private void File(AccountingMonth period, byte content = 1) => Store.MarkFiled(period, new DateOnly(2026, 3, 9) > period.LastDay ? new(2026, 3, 9) : period.LastDay.AddDays(1), (_, _) =>
        new ReturnFiling([], [content, 2, 3], new VoucherContent(VoucherKind.VatSettlement, period.LastDay, "結轉", SimpleEntry.Transfer(10, _book.Account("1113"), _book.Account("1111")))));

    private void Cancel(AccountingMonth period) => Store.Cancel(period, voucher => (voucher.Content.Date, "沖銷"));

    private Ulid Add(TaxDocument document) => _book.Ledger.Documents.Add(new DocumentEntry(
        document with { AccountId = _book.Account("1111"), SettlementAccountId = _book.Account("1113") },
        new VoucherContent(VoucherKind.Document, new DateOnly(2026, 2, 10), "憑證", SimpleEntry.Transfer(document.Total, _book.Account("1113"), _book.Account("1111")))));

    private static TaxDocument Purchase(string number) => Documents.Of(DocumentType.PurchaseElectronic, number: number) with
    {
        Month = new AccountingMonth(2026, 2), IssuedOn = new DateOnly(2026, 2, 10), FilingPeriod = Period,
    };

    private void Execute(string sql)
    {
        using var connection = _book.OpenRaw();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, id) in new[] { ("$document", _document), ("$next", _next), ("$receipt", _receipt), ("$new", Ulid.NewUlid()) })
        {
            if (sql.Contains(name, StringComparison.Ordinal))
            {
                command.Parameters.AddWithValue(name, id.ToByteArray());
            }
        }

        command.ExecuteNonQuery();
    }

    private string Dump() => _book.Dump();

    private static void AssertRejected(AccountingError error, Action action) =>
        Assert.Equal(error, Assert.Throws<AccountingException>(action).Error);
}
