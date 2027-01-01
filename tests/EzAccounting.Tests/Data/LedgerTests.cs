using System.Globalization;
using EzAccounting.Core;
using EzAccounting.Data;
using Microsoft.Data.Sqlite;

namespace EzAccounting.Tests.Data;

public sealed class LedgerTests : IDisposable
{
    private readonly TestLedger _book = new();

    private VoucherStore Vouchers => _book.Ledger.Vouchers;

    public void Dispose() => _book.Dispose();

    [Fact]
    public void 設定公司後建立預設科目與連續期間()
    {
        var accounts = _book.Ledger.Accounts.List();

        Assert.Equal(PresetAccounts.All.Count, accounts.Count);
        Assert.All(accounts, usage => Assert.True(usage.Account.IsActive && !usage.IsUsed));
        Assert.Equal(["2026-01", "2026-02", "2026-03"], _book.Ledger.Periods.List().Select(period => period.Month.ToString()));
        Assert.Empty(Vouchers.List());
    }

    [Fact]
    public void 每個用途代碼都有對應的預設科目()
    {
        // 這些科目在第一次使用時才新增
        string[] onDemand = [AccountRole.VatRefund, AccountRole.UnrealizedExchangeGain, AccountRole.UnrealizedExchangeLoss];
        var roles = typeof(AccountRole).GetFields().Select(field => (string)field.GetRawConstantValue()!).Except(onDemand);

        Assert.Equal(roles.Order(), PresetAccounts.All.Select(account => account.Role).OfType<string>().Order());
        Assert.All(PresetAccounts.All, account => Assert.Equal(1, PresetAccounts.All.Count(other => other.Code == account.Code)));
    }

    [Fact]
    public void 資本額自動產生已過帳的傳票()
    {
        using var book = new TestLedger(capital: 100_000);

        var summary = Assert.Single(book.Ledger.Vouchers.List());
        var voucher = book.Ledger.Vouchers.Get(summary.Id);

        Assert.Equal("2026-0001", voucher.Number.ToString());
        Assert.Equal(new DateOnly(2026, 1, 15), voucher.Content.Date);
        Assert.Equal(
            [JournalLine.DebitOf(book.Account("1113"), 100_000), JournalLine.CreditOf(book.Account("311"), 100_000)], voucher.Content.Lines);
    }

    [Fact]
    public void 公司只能設定一次而且資料可以補填()
    {
        var profile = _book.Ledger.Company.Find()!;
        AssertRejected(AccountingError.CompanyExists, () => _book.Ledger.Company.SetUp(profile, 0));

        var updated = profile with { BusinessTaxId = "04595257", TaxRegistrationNumber = "123456789", EstablishedOn = new DateOnly(2026, 1, 10), Address = "台北市" };
        _book.Ledger.Company.Update(updated);

        Assert.Equal(updated, _book.Ledger.Company.Find());
        AssertRejected(AccountingError.CompanyLocked, () => _book.Ledger.Company.Update(updated with { OpenedOn = new DateOnly(2026, 1, 1) }));
    }

    [Fact]
    public void 草稿可以修改刪除且沒有號碼()
    {
        var id = Vouchers.CreateDraft(_book.Income("2026-02-01", 100));
        var changed = _book.Income("2026-02-02", 250.5m) with { Description = "改過" };
        Vouchers.UpdateDraft(id, changed);

        var voucher = Vouchers.Get(id);
        Assert.Null(voucher.Number);
        Assert.Equal((changed.Date, "改過"), (voucher.Content.Date, voucher.Content.Description));
        Assert.Equal(changed.Lines, voucher.Content.Lines);

        Vouchers.DeleteDraft(id);
        AssertRejected(AccountingError.VoucherMissing, () => Vouchers.Get(id));
        AssertRejected(AccountingError.VoucherMissing, () => Vouchers.DeleteDraft(id));
    }

    [Fact]
    public void 過帳時依年度連續編號而失敗不跳號()
    {
        var unbalanced = Vouchers.CreateDraft(_book.Income("2026-02-01", 100) with
        {
            Lines = [JournalLine.DebitOf(_book.Account("1113"), 100), JournalLine.CreditOf(_book.Account("4121"), 90)],
        });

        Assert.Equal(1, Vouchers.Get(_book.Post("2026-02-03", 1)).Number!.Value.Sequence);
        Assert.Equal("10", AssertRejected(AccountingError.VoucherUnbalanced, () => Vouchers.Post(unbalanced)).Detail);
        Assert.Null(Vouchers.Get(unbalanced).Number);
        Assert.Equal(2, Vouchers.Get(_book.Post("2026-02-01", 1)).Number!.Value.Sequence);

        _book.Clock.Now = _book.Clock.Now.AddYears(1);
        Assert.Equal("2027-0001", Vouchers.Get(_book.Post("2027-01-02", 1)).Number.ToString());
        Assert.Equal("2026-0003", Vouchers.Get(_book.Post("2026-12-31", 1)).Number.ToString());
    }

    [Fact]
    public async Task 同時過帳時號碼仍連續且不重複()
    {
        var drafts = Enumerable.Range(0, 40).Select(_ => Vouchers.CreateDraft(_book.Income("2026-02-01", 1))).ToList();
        var cancellation = TestContext.Current.CancellationToken;

        var numbers = await Task.WhenAll(drafts.Chunk(10).Select(chunk => Task.Run(
            () => chunk.Select(id => new Ledger(_book.DatabasePath, _book.Clock).Vouchers.Post(id).Sequence).ToList(), cancellation)));

        Assert.Equal(Enumerable.Range(1, 40), numbers.SelectMany(list => list).Order());
    }

    [Fact]
    public void 夾雜失敗的一千次過帳號碼仍連續()
    {
        // 直接在同一個交易建立，縮短測試時間；過帳仍逐一進行
        var database = new LedgerDatabase(_book.DatabasePath, _book.Clock);
        var drafts = database.Write(connection => Enumerable.Range(1, 1000).Select(i =>
        {
            var content = _book.Income("2026-02-01", i);
            return VoucherStore.InsertDraft(
                connection, _book.Clock, i % 7 == 0 ? content with { Lines = [content.Lines[0]] } : content, reversesId: null);
        }).ToList());

        var posted = new List<int>();
        foreach (var id in drafts)
        {
            try
            {
                posted.Add(Vouchers.Post(id).Sequence);
            }
            catch (AccountingException exception) when (exception.Error == AccountingError.VoucherTooFewLines)
            {
            }
        }

        Assert.Equal(1000 - (1000 / 7), posted.Count);
        Assert.Equal(Enumerable.Range(1, posted.Count), posted);
        AssertAlwaysBalanced();
    }

    [Fact]
    public void 台灣清晨記帳時日期與期間正確()
    {
        // UTC 仍是 2026-12-31 16:30
        _book.Clock.Now = DateTimeOffset.Parse("2027-01-01T00:30:00+08:00", CultureInfo.InvariantCulture);
        var today = TaiwanDate.Today(_book.Clock);

        var id = _book.Post("2027-01-01", 1);

        Assert.Equal(new DateOnly(2027, 1, 1), today);
        Assert.Equal("2027-0001", Vouchers.Get(id).Number.ToString());
        Assert.Equal(id, Assert.Single(Vouchers.List(new AccountingMonth(2027, 1))).Id);
        Assert.Empty(Vouchers.List(new AccountingMonth(2026, 12)));
    }

    [Theory]
    [InlineData("2026-03-11", AccountingError.VoucherInFuture)]
    [InlineData("2026-01-14", AccountingError.VoucherBeforeOpening)]
    [InlineData("2025-12-31", AccountingError.VoucherBeforeOpening)]
    public void 不接受未來或帳務開始日之前的日期(string date, AccountingError expected)
    {
        AssertRejected(expected, () => Vouchers.CreateDraft(_book.Income(date, 1)));
        var draft = Vouchers.CreateDraft(_book.Income("2026-02-01", 1));
        AssertRejected(expected, () => Vouchers.UpdateDraft(draft, _book.Income(date, 1)));
    }

    [Fact]
    public void 外幣欄位存入後讀回相同()
    {
        var foreign = new ForeignAmount(Currency.Usd, 1234.56m, 31.23456789m);
        var content = _book.Income("2026-02-01", 38_561m);
        content = content with { Lines = [content.Lines[0] with { Foreign = foreign, Memo = "美元" }, content.Lines[1]] };

        var lines = Vouchers.Get(Vouchers.CreateDraft(content)).Content.Lines;

        Assert.Equal(content.Lines, lines);
    }

    [Fact]
    public void 沖銷產生相反的傳票並互相連結()
    {
        var original = _book.Post("2026-01-20", 100);
        var before = Vouchers.Get(original);

        var reversal = Vouchers.Get(Vouchers.Reverse(original, new DateOnly(2026, 3, 1), "沖銷"));
        var after = Vouchers.Get(original);

        Assert.Equal((original, "2026-0002"), (reversal.ReversesId!.Value, reversal.Number.ToString()));
        Assert.Equal(reversal.Id, after.ReversedById);
        Assert.Equal(before.Content.Lines, after.Content.Lines);
        Assert.Equal((before.Number, before.Content.Date, before.Content.Description), (after.Number, after.Content.Date, after.Content.Description));
        Assert.Equal(before.Content.Lines.Select(line => line.Reversed()), reversal.Content.Lines);

        AssertRejected(AccountingError.VoucherAlreadyReversed, () => Vouchers.Reverse(original, new DateOnly(2026, 3, 1), ""));
        AssertRejected(AccountingError.ReversalTargetInvalid, () => Vouchers.Reverse(reversal.Id, new DateOnly(2026, 3, 1), ""));
    }

    [Fact]
    public void 不能沖銷草稿或用更早的日期沖銷()
    {
        var draft = Vouchers.CreateDraft(_book.Income("2026-02-01", 1));
        var posted = _book.Post("2026-02-10", 1);

        AssertRejected(AccountingError.ReversalTargetInvalid, () => Vouchers.Reverse(draft, new DateOnly(2026, 3, 1), ""));
        AssertRejected(AccountingError.ReversalBeforeOriginal, () => Vouchers.Reverse(posted, new DateOnly(2026, 2, 9), ""));
        Assert.Equal(2, Vouchers.List().Count);
    }

    [Fact]
    public void 停用的科目不能用在新傳票但可以沖銷()
    {
        var posted = _book.Post("2026-02-01", 1);
        var account = _book.Ledger.Accounts.List().Single(usage => usage.Account.Code == "4121").Account;
        _book.Ledger.Accounts.Update(account.Id, account.Code, account.Name, account.Type, isActive: false);

        AssertRejected(AccountingError.AccountInactive, () => Vouchers.CreateDraft(_book.Income("2026-02-01", 1)));
        Assert.True(Vouchers.Get(Vouchers.Reverse(posted, new DateOnly(2026, 2, 1), "")).IsPosted);
    }

    [Fact]
    public void 關帳前先備份且備份仍是開放狀態()
    {
        var id = _book.Post("2026-01-20", 100);

        var backup = _book.Ledger.Periods.Close(new AccountingMonth(2026, 1));

        Assert.Equal([true, false, false], _book.Ledger.Periods.List().Select(period => period.IsClosed));
        Assert.Matches(@"^ezaccounting-before-close-2026-01-\d{8}-\d{6}\.db$", Path.GetFileName(backup));
        var restored = new Ledger(backup, _book.Clock);
        Assert.False(restored.Periods.List()[0].IsClosed);
        Assert.Equal(100, restored.Vouchers.Get(id).Content.Lines[0].Debit);
    }

    [Fact]
    public void 關帳後錯誤只能沖銷在未關帳的期間()
    {
        var id = _book.Post("2026-01-20", 100);
        _book.Ledger.Periods.Close(new AccountingMonth(2026, 1));

        AssertRejected(AccountingError.PeriodNotOpen, () => Vouchers.CreateDraft(_book.Income("2026-01-31", 1)));
        AssertRejected(AccountingError.PeriodNotOpen, () => Vouchers.Reverse(id, new DateOnly(2026, 1, 31), ""));
        Assert.True(Vouchers.Get(Vouchers.Reverse(id, new DateOnly(2026, 2, 1), "")).IsPosted);
    }

    [Fact]
    public void 關帳條件不符時說明原因且不備份()
    {
        Vouchers.CreateDraft(_book.Income("2026-01-20", 1));
        var periods = _book.Ledger.Periods;

        Assert.Equal("1", AssertRejected(AccountingError.PeriodHasDrafts, () => periods.Close(new AccountingMonth(2026, 1))).Detail);
        Assert.Equal("2026-01", AssertRejected(AccountingError.PeriodEarlierOpen, () => periods.Close(new AccountingMonth(2026, 2))).Detail);
        AssertRejected(AccountingError.PeriodNotEnded, () => periods.Close(new AccountingMonth(2026, 3)));
        AssertRejected(AccountingError.PeriodNotOpen, () => periods.Close(new AccountingMonth(2025, 12)));
        Assert.False(Directory.Exists(_book.BackupDirectory));
    }

    [Fact]
    public void 月底當天還不能關帳()
    {
        _book.Clock.Now = DateTimeOffset.Parse("2026-01-31T23:59:00+08:00", CultureInfo.InvariantCulture);
        AssertRejected(AccountingError.PeriodNotEnded, () => _book.Ledger.Periods.Close(new AccountingMonth(2026, 1)));

        _book.Clock.Now = _book.Clock.Now.AddMinutes(1);
        _book.Ledger.Periods.Close(new AccountingMonth(2026, 1));
    }

    [Fact]
    public void 備份失敗時不關帳()
    {
        // 用同名的檔案讓備份資料夾無法建立
        File.WriteAllText(_book.BackupDirectory, "");

        var exception = Assert.Throws<StorageException>(() => _book.Ledger.Periods.Close(new AccountingMonth(2026, 1)));

        Assert.Equal(StorageError.BackupFailed, exception.Error);
        Assert.All(_book.Ledger.Periods.List(), period => Assert.False(period.IsClosed));
    }

    [Fact]
    public void 科目的增修刪除規則()
    {
        var accounts = _book.Ledger.Accounts;
        var id = accounts.Add("611301", "辦公用品", AccountType.Expense);
        accounts.Update(id, "611302", "辦公用品二", AccountType.Cost, isActive: true);
        Assert.Contains(accounts.List(), usage => usage.Account == new Account(id, "611302", "辦公用品二", AccountType.Cost, null, true));
        AssertRejected(AccountingError.AccountExists, () => accounts.Add("611302", "重複", AccountType.Expense));
        AssertRejected(AccountingError.AccountExists, () => accounts.Update(id, "1111", "重複", AccountType.Cost, isActive: true));
        accounts.Delete(id);
        AssertRejected(AccountingError.AccountMissing, () => accounts.Delete(id));

        _book.Post("2026-02-01", 1);
        AssertRejected(AccountingError.AccountLocked, () => accounts.Delete(_book.Account("1113")));
        var used = accounts.Add("4199", "其他", AccountType.Revenue);
        Vouchers.CreateDraft(new VoucherContent(VoucherKind.General, new DateOnly(2026, 2, 1), "", SimpleEntry.Transfer(1, used, _book.Account("1113"))));
        AssertRejected(AccountingError.AccountInUse, () => accounts.Delete(used));
        AssertRejected(AccountingError.AccountInUse, () => accounts.Update(used, "4198", "其他", AccountType.Revenue, isActive: true));
        accounts.Update(used, "4199", "改名", AccountType.Revenue, isActive: false);
    }

    [Fact]
    public void 兩千張傳票的清單在一秒內讀完()
    {
        new LedgerDatabase(_book.DatabasePath, _book.Clock).Write(connection =>
        {
            for (var i = 0; i < 2000; i++)
            {
                VoucherStore.Post(connection, _book.Clock, VoucherStore.InsertDraft(connection, _book.Clock, _book.Income("2026-02-01", i + 1), null));
            }
        });

        var start = TimeProvider.System.GetTimestamp();
        var list = Vouchers.List();
        var elapsed = TimeProvider.System.GetElapsedTime(start);

        Assert.Equal(2000, list.Count);
        Assert.True(elapsed < TimeSpan.FromSeconds(1), $"花了 {elapsed}");
    }

    [Fact]
    public void 有資料的第一版資料庫可以升級並開始記帳()
    {
        using var directory = new TestDirectory();
        new DatabaseInitializer(directory.Path, [MigrationScript.LoadEmbedded()[0]]).Initialize();

        var ready = new DatabaseInitializer(directory.Path).Initialize();
        var ledger = new Ledger(ready.DatabasePath, _book.Clock);
        ledger.Company.SetUp(new CompanyProfile("升級後", new DateOnly(2026, 3, 1)), 1);

        Assert.NotNull(ready.BackupPath);
        Assert.Single(ledger.Vouchers.List());
    }

    private static AccountingException AssertRejected(AccountingError expected, Action action)
    {
        var exception = Assert.Throws<AccountingException>(action);
        Assert.Equal(expected, exception.Error);
        return exception;
    }

    private static AccountingException AssertRejected<T>(AccountingError expected, Func<T> action) => AssertRejected(expected, () => { action(); });

    private void AssertAlwaysBalanced()
    {
        using var connection = _book.OpenRaw();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT sum(debit) - sum(credit) FROM voucher_line JOIN voucher ON voucher.id = voucher_id WHERE status = 'posted'";
        Assert.Equal(0L, command.ExecuteScalar());
    }

    /// <summary>連續寫入（例如大量過帳）時，備份也要輪得到。</summary>
    [Fact]
    public async Task 連續寫入時另一個寫入不會一直等不到()
    {
        var cancellation = TestContext.Current.CancellationToken;
        using var book = new TestLedger();
        var database = new LedgerDatabase(book.DatabasePath, book.Clock);
        using var stop = new CancellationTokenSource();
        using var started = new ManualResetEventSlim();
        var busy = Task.Run(
            () =>
            {
                while (!stop.IsCancellationRequested)
                {
                    database.Write(_ =>
                    {
                        started.Set();
                        Thread.Sleep(100);
                    });
                }
            },
            cancellation);
        started.Wait(cancellation);

        // 備份會另外建立一個 LedgerDatabase
        var waited = System.Diagnostics.Stopwatch.StartNew();
        await Task.Run(() => new LedgerDatabase(book.DatabasePath, book.Clock).Write(_ => { }), cancellation);
        await stop.CancelAsync();
        await busy;

        Assert.InRange(waited.Elapsed.TotalSeconds, 0, 2);
    }
}
