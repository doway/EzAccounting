using EzAccounting.Core;
using EzAccounting.Data;
using EzAccounting.Tests.Tax;
using Microsoft.Data.Sqlite;

namespace EzAccounting.Tests.Data;

public sealed class DocumentStoreTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 3, 10);

    private readonly TestLedger _book = new();
    private readonly TestDirectory _files = new();

    private DocumentStore Store => _book.Ledger.Documents;

    private AttachmentStore Attachments => _book.Ledger.Attachments;

    public void Dispose()
    {
        _files.Dispose();
        _book.Dispose();
    }

    [Fact]
    public void 所有欄位存取後相同()
    {
        var sale = Documents.Of(DocumentType.SalesElectronic, counterpart: null) with
        {
            Amount = 0, Tax = 0, NumberEnd = "12345700", Treatment = TaxTreatment.Unused, IssuedOn = null,
        };
        var purchase = Purchase("AB00000001") with
        {
            CounterpartName = "某公司", IsFixedAsset = true, NonDeductible = NonDeductibleReason.Entertainment, Description = "說明",
        };
        var zeroRated = Documents.Of(DocumentType.SalesElectronic) with { Treatment = TaxTreatment.ZeroRated, Tax = 0, Customs = "1", Number = "AB00000002" };

        foreach (var document in new[] { sale, purchase, zeroRated })
        {
            Assert.Equal(document, Store.Get(Store.Add(new DocumentEntry(document, null))).Document);
        }

        Assert.All(DocumentType.All, type => Assert.Equal(type, DocumentType.FromCode(type.Code)));
        foreach (var reason in Enum.GetValues<NonDeductibleReason>())
        {
            var document = Purchase($"AC0000000{(int)reason}") with { NonDeductible = reason };
            Assert.Equal(reason, Store.Get(Store.Add(new DocumentEntry(document, null))).Document.NonDeductible);
        }
    }

    [Fact]
    public void 外幣金額存取後相同而且過帳後不能改()
    {
        var foreign = Foreign("AB00000001");
        var id = Add(foreign);
        Assert.Equal((foreign.Foreign, foreign.RateSource), (Store.Get(id).Document.Foreign, Store.Get(id).Document.RateSource));

        // 草稿可以改成新臺幣，再改回來
        Store.Update(id, Entry(foreign with { Foreign = null, RateSource = "" }));
        Assert.Null(Store.Get(id).Document.Foreign);
        Store.Update(id, Entry(foreign));
        Store.PostDrafts([id]);

        var rate = foreign.Foreign!;
        Assert.All(
            [foreign with { RateSource = "其他" }, foreign with { Foreign = rate with { Rate = 31.50001m } }, foreign with { Foreign = rate with { Amount = 999 } },
                foreign with { Foreign = rate with { Currency = Currency.Eur } }, foreign with { Foreign = null, RateSource = "" }],
            changed => AssertRejected(AccountingError.DocumentPosted, () => Store.Update(id, Entry(changed))));
        Store.Update(id, Entry(foreign with { Description = "補充" }));
    }

    [Theory]
    [InlineData("currency = 'USD'")]
    [InlineData("currency = 'USD', foreign_amount = 100, exchange_rate_e8 = 1")]
    [InlineData("currency = 'USD', foreign_amount = 0, exchange_rate_e8 = 1, exchange_rate_source = 'x'")]
    [InlineData("currency = 'USD', foreign_amount = 1, exchange_rate_e8 = 1, exchange_rate_source = ''")]
    [InlineData("exchange_rate_source = 'x'")]
    public void 外幣的四個欄位必須同時填寫(string set)
    {
        Add(Purchase("AB00000001"));
        using var connection = _book.OpenRaw();
        using var command = connection.CreateCommand();
        command.CommandText = $"UPDATE tax_document SET {set}";

        Assert.Equal(19, Assert.Throws<SqliteException>(() => command.ExecuteNonQuery()).SqliteErrorCode);
    }

    [Fact]
    public void 已收款的憑證不能重複收款也不能沖銷()
    {
        var (first, second) = (Add(Foreign("AB00000001")), Add(Foreign("AB00000002")));
        Store.PostDrafts([first, second]);
        var paypal = _book.Ledger.PayPal;
        paypal.Import([.. new[] { "T1", "T2" }.Select(code => new PayPalTransaction
        {
            Code = code, Currency = Currency.Usd, Gross = 1_000, Fee = -30, OccurredAt = new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero), Kind = PayPalKind.Receipt,
        })]);
        var transactions = paypal.List();
        Receive(transactions[0], first);

        Assert.Equal((true, false), (Store.Get(first).IsPaid, Store.Get(second).IsPaid));
        Assert.Equal(first, paypal.List()[0].DocumentId);
        AssertRejected(AccountingError.DocumentPaid, () => Receive(transactions[1], first));
        AssertRejected(AccountingError.DocumentPaid, () => _book.Ledger.Vouchers.Reverse(Store.Get(first).VoucherId!.Value, Today, "沖銷"));
        AssertRejected(AccountingError.DocumentPaid, () => Store.Reopen(first, Today, "沖銷", null));

        // 取消收款後才能更正
        _book.Ledger.Vouchers.Reverse(paypal.List()[0].VoucherId!.Value, Today, "取消收款");
        Assert.False(Store.Get(first).IsPaid);
        Store.Reopen(first, Today, "沖銷", null);
        Receive(transactions[1], second);
        Assert.True(Store.Get(second).IsPaid);

        void Receive(StoredPayPalTransaction item, Ulid document) => paypal.Post([item.Id], document, sources => new VoucherContent(
            VoucherKind.PayPal, Today, "收款",
            ExchangePosting.Receipt(
                item.Transaction, _book.Account("1113"), sources.Document!.Document.Total, sources.Document.Document.Foreign, new RateInput(32, "x"),
                new ExchangeAccounts(
                    sources.AccountOf(AccountRole.PayPal(Currency.Usd)).Id, sources.AccountOf(AccountRole.FeeExpense).Id,
                    sources.AccountOf(AccountRole.ExchangeGain).Id, sources.AccountOf(AccountRole.ExchangeLoss).Id))));
    }

    [Fact]
    public void 依申報期別列出()
    {
        Add(Purchase("AB00000001"));
        Add(Purchase("AB00000002") with { FilingPeriod = new AccountingMonth(2026, 4) });

        Assert.Equal(2, Store.List().Count);
        Assert.Equal("AB00000002", Assert.Single(Store.List(new AccountingMonth(2026, 4))).Document.Number);
    }

    [Fact]
    public void 修改憑證會重建傳票草稿()
    {
        var id = Add(Purchase("AB00000001"));
        var first = Store.Get(id).VoucherId!.Value;

        Store.Update(id, Entry(Purchase("AB00000001") with { Amount = 2_000, Tax = 100 }));

        var stored = Store.Get(id);
        Assert.NotEqual(first, stored.VoucherId);
        Assert.Equal(2_100, _book.Ledger.Vouchers.Get(stored.VoucherId!.Value).Content.Lines.Sum(line => line.Debit));
        Assert.Single(_book.Ledger.Vouchers.List());
    }

    [Fact]
    public void 憑證的傳票不能從傳票修改或刪除()
    {
        var id = Add(Purchase("AB00000001"));
        var voucher = Store.Get(id).VoucherId!.Value;

        AssertRejected(AccountingError.VoucherFromDocument, () => _book.Ledger.Vouchers.DeleteDraft(voucher));
        AssertRejected(AccountingError.VoucherFromDocument, () => _book.Ledger.Vouchers.UpdateDraft(voucher, _book.Income("2026-02-20", 1)));
        Assert.Equal(id, Store.FindByVoucher(voucher));
    }

    [Fact]
    public void 已過帳的憑證只能改不影響分錄的內容()
    {
        var document = Purchase("AB00000001");
        var id = Add(document);
        Assert.Equal(1, Store.PostDrafts([id]));

        TaxDocument[] rejected =
        [
            document with { Amount = 999 }, document with { Tax = 49 }, document with { Number = "AB00000009" },
            document with { Type = DocumentType.PurchaseTriplicate }, document with { CounterpartTaxId = "10000004" },
            document with { NonDeductible = NonDeductibleReason.Other }, document with { IsFixedAsset = true },
            document with { IssuedOn = new DateOnly(2026, 2, 1) }, document with { AccountId = _book.Account("4121") },
        ];
        Assert.All(rejected, changed => AssertRejected(AccountingError.DocumentPosted, () => Store.Update(id, Entry(changed))));
        AssertRejected(AccountingError.DocumentPosted, () => Store.Remove(id));

        var allowed = document with { CounterpartName = "新名稱", Description = "補充", FilingPeriod = new AccountingMonth(2026, 4) };
        Store.Update(id, Entry(allowed));
        Assert.Equal(allowed, Store.Get(id).Document with { AccountId = null, SettlementAccountId = null });
        Assert.True(Store.Get(id).IsPosted);
    }

    [Fact]
    public void 沖銷後更正()
    {
        var document = Purchase("AB00000001");
        var id = Add(document);
        Store.PostDrafts([id]);
        var original = Store.Get(id).VoucherId!.Value;

        Store.Reopen(id, Today, "沖銷", Entry(document).Voucher);
        var reopened = Store.Get(id);
        Assert.False(reopened.IsPosted);
        Assert.NotEqual(original, reopened.VoucherId);

        Store.Update(id, Entry(document with { Amount = 2_000, Tax = 100 }));
        Store.PostDrafts([id]);

        Assert.Equal("2026-0003", Store.Get(id).VoucherNumber.ToString());
        Assert.NotNull(_book.Ledger.Vouchers.Get(original).ReversedById);

        // 原傳票、沖銷傳票與新傳票都找得到憑證
        Assert.All(_book.Ledger.Vouchers.List(), voucher => Assert.Equal(id, Store.FindByVoucher(voucher.Id)));
        AssertRejected(AccountingError.ReversalTargetInvalid, () => Store.Reopen(Add(Purchase("AB00000002")), Today, "", null));
    }

    [Fact]
    public void 從傳票沖銷後憑證沒有有效的傳票而且可以重新產生()
    {
        var id = Add(Purchase("AB00000001"));
        Store.PostDrafts([id]);

        _book.Ledger.Vouchers.Reverse(Store.Get(id).VoucherId!.Value, Today, "沖銷");
        Assert.Null(Store.Get(id).VoucherId);
        Assert.False(Store.Get(id).IsPosted);

        Store.Update(id, Entry(Purchase("AB00000001")));
        Assert.NotNull(Store.Get(id).VoucherId);
    }

    [Fact]
    public void 移除登錄後保留資料但不能再改()
    {
        var id = Add(Purchase("AB00000001"));

        Store.Remove(id);

        Assert.True(Store.Get(id).IsRemoved);
        Assert.Empty(_book.Ledger.Vouchers.List());
        AssertRejected(AccountingError.DocumentLocked, () => Store.Update(id, Entry(Purchase("AB00000001"))));
        AssertRejected(AccountingError.DocumentLocked, () => Store.Remove(id));

        // 移除後可以用同一個號碼重新登錄
        Add(Purchase("AB00000001"));
    }

    [Theory]
    [InlineData("25", "AB00000001", "2026-02", false)]
    [InlineData("21", "AB00000001", "2026-01", false)]
    [InlineData("22", "AB00000001", "2026-02", false)] // 二聯式收銀機發票也是發票
    [InlineData("25", "AB00000001", "2025-12", true)]  // 字軌每年重複使用
    [InlineData("25", "AB00000002", "2026-02", true)]
    [InlineData("35", "AB00000001", "2026-02", true)]  // 銷項是另一個方向
    [InlineData("23", "AB00000001", "2026-02", true)]  // 折讓單填原發票號碼
    public void 同年度同方向的發票不能重複(string type, string number, string month, bool allowed)
    {
        Store.Add(new DocumentEntry(Purchase("AB00000001"), null));
        var other = Documents.Of(DocumentType.FromCode(type), number: number) with { Month = AccountingMonth.Parse(month), IssuedOn = null };

        if (allowed)
        {
            Store.Add(new DocumentEntry(other, null));
            return;
        }

        AssertRejected(AccountingError.DocumentExists, () => Store.Add(new DocumentEntry(other, null)));

        // 改成重複的號碼也不行
        var id = Store.Add(new DocumentEntry(other with { Number = "AB00000009" }, null));
        AssertRejected(AccountingError.DocumentExists, () => Store.Update(id, new DocumentEntry(other, null)));
    }

    [Theory]
    [InlineData("AB00000035", null, false)]
    [InlineData("AB00000050", "00000060", false)]
    [InlineData("AB00000020", "00000030", false)]
    [InlineData("AB00000020", "00000060", false)]
    [InlineData("AB00000029", null, true)]
    [InlineData("AB00000051", "00000060", true)]
    [InlineData("AC00000035", null, true)]
    public void 連續發票的範圍不能重疊(string number, string? end, bool allowed)
    {
        TaxDocument Unused(string start, string? last) => Documents.Of(DocumentType.SalesElectronic, amount: 0, counterpart: null, number: start) with
        {
            NumberEnd = last, Treatment = TaxTreatment.Unused,
        };
        Store.Add(new DocumentEntry(Unused("AB00000030", "00000050"), null));
        var id = Store.Add(new DocumentEntry(Unused("ZZ00000001", null), null));

        if (allowed)
        {
            Store.Update(id, new DocumentEntry(Unused(number, end), null));
            Store.Remove(id);
            Store.Add(new DocumentEntry(Unused(number, end), null));
        }
        else
        {
            AssertRejected(AccountingError.DocumentExists, () => Store.Update(id, new DocumentEntry(Unused(number, end), null)));
            AssertRejected(AccountingError.DocumentExists, () => Store.Add(new DocumentEntry(Unused(number, end), null)));
        }
    }

    [Fact]
    public void 匯入時任何一筆失敗就全部不寫入()
    {
        var before = _book.Dump();

        AssertRejected(AccountingError.DocumentExists, () =>
            Store.Import([Entry(Purchase("AB00000001")), Entry(Purchase("AB00000002")), Entry(Purchase("AB00000001"))]));

        Assert.Equal(before, _book.Dump());
    }

    [Fact]
    public void 一次過帳依日期給號碼而且失敗時全部不過帳()
    {
        var later = Add(Purchase("AB00000001") with { IssuedOn = new DateOnly(2026, 2, 20) }, "2026-02-20");
        var earlier = Add(Purchase("AB00000002") with { IssuedOn = new DateOnly(2026, 2, 10) }, "2026-02-10");
        var unclassified = Store.Add(new DocumentEntry(Purchase("AB00000003"), null));

        var account = _book.Ledger.Accounts.List().Single(usage => usage.Account.Id == _book.Account("1113")).Account;
        _book.Ledger.Accounts.Update(account.Id, account.Code, account.Name, account.Type, isActive: false);
        AssertRejected(AccountingError.AccountInactive, () => Store.PostDrafts([later, earlier]));
        Assert.All(Store.List(), document => Assert.False(document.IsPosted));

        _book.Ledger.Accounts.Update(account.Id, account.Code, account.Name, account.Type, isActive: true);
        Assert.Equal(2, Store.PostDrafts([later, earlier, unclassified]));
        Assert.Equal("2026-0001", Store.Get(earlier).VoucherNumber.ToString());
        Assert.Equal("2026-0002", Store.Get(later).VoucherNumber.ToString());
        Assert.Equal(0, Store.PostDrafts([later]));
    }

    [Fact]
    public void 憑證使用的科目不能刪除()
    {
        var document = Purchase("AB00000001") with { AccountId = _book.Account("1111"), SettlementAccountId = _book.Account("1113") };
        var id = _book.Ledger.Accounts.Add("6999", "自訂", AccountType.Expense);
        Store.Add(new DocumentEntry(document with { AccountId = id }, null));

        Assert.True(_book.Ledger.Accounts.List().Single(usage => usage.Account.Id == id).IsUsed);
        AssertRejected(AccountingError.AccountInUse, () => _book.Ledger.Accounts.Delete(id));
        AssertRejected(AccountingError.AccountMissing, () =>
            Store.Add(new DocumentEntry(document with { Number = "AB00000002", AccountId = Ulid.NewUlid() }, null)));
    }

    // 附件

    [Fact]
    public void 附件以內容存放而且唯讀()
    {
        var document = Store.Add(new DocumentEntry(Purchase("AB00000001"), null));
        var source = WriteFile("發票.PDF", "內容");

        Attachments.AddToDocument(document, source);
        Attachments.AddToDocument(document, WriteFile("另一個名稱.pdf", "內容"));

        var stored = Attachments.ListForDocument(document);
        Assert.Equal(["發票.PDF", "另一個名稱.pdf"], stored.Select(attachment => attachment.FileName));
        Assert.Equal(2, Store.Get(document).AttachmentCount);
        var path = Attachments.GetVerifiedPath(stored[0].Id);
        Assert.Equal(path, Attachments.GetVerifiedPath(stored[1].Id));
        Assert.Equal("內容", File.ReadAllText(path));
        Assert.True(File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly));
        Assert.Equal(path, Assert.Single(Directory.GetFiles(Attachments.FolderPath)));
        Assert.True(File.Exists(source));

        Attachments.Remove(stored[0].Id);
        Assert.Equal("另一個名稱.pdf", Assert.Single(Attachments.ListForDocument(document)).FileName);
        Assert.True(File.Exists(path));
        AssertRejected(AccountingError.AttachmentLocked, () => Attachments.Remove(stored[0].Id));
    }

    [Fact]
    public void 附件遺失或內容改變時說明原因而且可以重新附上()
    {
        var document = Store.Add(new DocumentEntry(Purchase("AB00000001"), null));
        var source = WriteFile("a.png", "內容");
        Attachments.AddToDocument(document, source);
        var id = Attachments.ListForDocument(document)[0].Id;
        var path = Attachments.GetVerifiedPath(id);

        File.SetAttributes(path, FileAttributes.Normal);
        File.WriteAllText(path, "改過");
        Assert.Equal(StorageError.AttachmentChanged, Assert.Throws<StorageException>(() => Attachments.GetVerifiedPath(id)).Error);

        Attachments.AddToDocument(document, source);
        Assert.Equal("內容", File.ReadAllText(Attachments.GetVerifiedPath(id)));

        File.SetAttributes(path, FileAttributes.Normal);
        File.Delete(path);
        Assert.Equal(StorageError.AttachmentMissing, Assert.Throws<StorageException>(() => Attachments.GetVerifiedPath(id)).Error);
    }

    [Fact]
    public void 不接受的附件不會留下任何檔案()
    {
        var document = Store.Add(new DocumentEntry(Purchase("AB00000001"), null));

        AssertStorage(StorageError.AttachmentTypeNotAllowed, () => Attachments.AddToDocument(document, WriteFile("a.exe", "x")));
        AssertStorage(StorageError.AttachmentSizeNotAllowed, () => Attachments.AddToDocument(document, WriteFile("a.pdf", "")));
        AssertStorage(StorageError.AttachmentMissing, () => Attachments.AddToDocument(document, _files.File("沒有.pdf")));

        Assert.Empty(Attachments.ListForDocument(document));
        Assert.False(Directory.Exists(Attachments.FolderPath) && Directory.EnumerateFiles(Attachments.FolderPath).Any());
    }

    // 竄改

    [Theory]
    [InlineData("DELETE FROM tax_document")]
    [InlineData("UPDATE tax_document SET amount = 200 WHERE id = $document")]
    [InlineData("UPDATE tax_document SET removed_at_utc = 'x' WHERE id = $document")]
    [InlineData("UPDATE tax_document SET removed_at_utc = 'x' WHERE id = $draft")] // 還有草稿時也不能直接移除
    [InlineData("UPDATE tax_document SET source = 'x' WHERE id = $draft")]
    [InlineData("UPDATE tax_document SET id = $new WHERE id = $draft")]
    [InlineData("UPDATE tax_document SET amount = 150 WHERE id = $draft")] // 不是整數元
    [InlineData("INSERT OR REPLACE INTO tax_document SELECT id, '35', number, number_end, document_month, issued_on, filing_period, counterpart_tax_id, counterpart_name, 100, 0, treatment, customs, is_fixed_asset, non_deductible_reason, description, account_id, settlement_account_id, source, created_at_utc, NULL, NULL, NULL, NULL, NULL FROM tax_document WHERE id = $document")]
    [InlineData("INSERT OR REPLACE INTO tax_document SELECT $new, type, number, number_end, document_month, issued_on, filing_period, counterpart_tax_id, counterpart_name, 100, 0, treatment, customs, is_fixed_asset, non_deductible_reason, description, account_id, settlement_account_id, source, created_at_utc, NULL, NULL, NULL, NULL, NULL FROM tax_document WHERE id = $document")]
    [InlineData("UPDATE OR REPLACE tax_document SET number = 'AB00000001' WHERE id = $draft")]
    [InlineData("DELETE FROM document_voucher WHERE document_id = $document")]
    [InlineData("UPDATE document_voucher SET document_id = $draft WHERE document_id = $document")]
    [InlineData("INSERT INTO document_voucher SELECT $new, $draft, voucher_id, '' FROM document_voucher WHERE document_id = $document")]
    [InlineData("INSERT OR REPLACE INTO document_voucher SELECT id, $draft, voucher_id, '' FROM document_voucher WHERE document_id = $document")]
    [InlineData("INSERT INTO document_voucher SELECT $new, $document, id, '' FROM voucher WHERE status = 'draft' AND kind = 'income'")]
    [InlineData("DELETE FROM voucher WHERE id = (SELECT voucher_id FROM document_voucher WHERE document_id = $draft)")]
    [InlineData("DELETE FROM attachment")]
    [InlineData("UPDATE attachment SET sha256 = replace(sha256, 'a', 'b'), file_name = 'x'")]
    [InlineData("INSERT OR REPLACE INTO attachment SELECT id, document_id, 'x', extension, sha256, byte_size, '', NULL, NULL FROM attachment")]
    [InlineData("INSERT INTO attachment SELECT $new, NULL, 'x', extension, sha256, byte_size, '', NULL, NULL FROM attachment")] // 沒有歸屬
    [InlineData("INSERT INTO attachment SELECT $new, document_id, 'x', extension, sha256, byte_size, '', NULL, '2026-02' FROM attachment")] // 同時屬於憑證與期別
    [InlineData("INSERT INTO attachment SELECT $new, NULL, 'x', extension, sha256, byte_size, '', NULL, '2026-03' FROM attachment")] // 不是期別的最後一個月
    [InlineData("UPDATE attachment SET filing_period = '2026-02', document_id = NULL")]
    public void 直接下SQL竄改憑證會被資料庫拒絕(string sql)
    {
        var document = Add(Purchase("AB00000001"));
        Store.PostDrafts([document]);
        var draft = Add(Purchase("AB00000002"));
        _book.Ledger.Vouchers.CreateDraft(_book.Income("2026-03-05", 300));
        Attachments.AddToDocument(document, WriteFile("a.pdf", "內容"));
        var before = _book.Dump();

        using var connection = _book.OpenRaw();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, id) in new[] { ("$document", document), ("$draft", draft), ("$new", Ulid.NewUlid()) })
        {
            if (sql.Contains(name, StringComparison.Ordinal))
            {
                command.Parameters.AddWithValue(name, id.ToByteArray());
            }
        }

        var exception = Assert.Throws<SqliteException>(() => command.ExecuteNonQuery());
        Assert.True(exception.SqliteErrorCode == 19, exception.Message);
        Assert.Equal(before, _book.Dump());
    }

    private static TaxDocument Purchase(string number) => Documents.Of(DocumentType.PurchaseElectronic, number: number) with
    {
        Month = new AccountingMonth(2026, 2), IssuedOn = new DateOnly(2026, 2, 10), FilingPeriod = new AccountingMonth(2026, 2),
    };

    /// <summary>USD 1,000 × 31.5。</summary>
    private static TaxDocument Foreign(string number) => Purchase(number) with
    {
        Type = DocumentType.SalesElectronic, Amount = 30_000, Tax = 1_500, Foreign = new ForeignAmount(Currency.Usd, 1_000, 31.5m), RateSource = "某銀行即期買入",
    };

    /// <summary>分錄規則在稅務模組測試，這裡只需要平衡的傳票。</summary>
    private DocumentEntry Entry(TaxDocument document, string date = "2026-02-10") => new(
        document with { AccountId = document.AccountId ?? _book.Account("1111"), SettlementAccountId = _book.Account("1113") },
        new VoucherContent(VoucherKind.Document, DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture), "憑證",
            [JournalLine.DebitOf(_book.Account("1111"), document.Total), JournalLine.CreditOf(_book.Account("1113"), document.Total)]));

    private Ulid Add(TaxDocument document, string date = "2026-02-10") => Store.Add(Entry(document, date));

    private string WriteFile(string name, string content)
    {
        var path = _files.File(name);
        File.WriteAllText(path, content);
        return path;
    }

    private static void AssertRejected(AccountingError error, Action action) =>
        Assert.Equal(error, Assert.Throws<AccountingException>(action).Error);

    private static void AssertStorage(StorageError error, Action action) =>
        Assert.Equal(error, Assert.Throws<StorageException>(action).Error);
}
