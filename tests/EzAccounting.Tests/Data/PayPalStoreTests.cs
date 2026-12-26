using System.Globalization;
using EzAccounting.Core;
using EzAccounting.Data;
using EzAccounting.Tests.Tax;
using Microsoft.Data.Sqlite;

namespace EzAccounting.Tests.Data;

public sealed class PayPalStoreTests : IDisposable
{
    private readonly TestLedger _book = new();
    private int _next = 1;

    private PayPalStore Store => _book.Ledger.PayPal;

    public void Dispose() => _book.Dispose();

    [Fact]
    public void 匯入後內容不變而且依時間排列()
    {
        var later = Transaction(-20.5m, "2026-03-05T10:00:00Z") with { ReferenceCode = "R", Balance = 79.5m, TypeName = "General Payment", EventCode = "T0000", CounterpartName = "Acme", InvoiceNumber = "INV-1", Kind = PayPalKind.Other };
        var earlier = Transaction(100, "2026-03-01T16:30:00Z") with { Currency = Currency.Jpy };

        Store.Import([later, earlier]);

        Assert.Equal([earlier, later], Store.List().Select(item => item.Transaction));
        Assert.Equal(new DateOnly(2026, 3, 2), Store.List()[0].Transaction.OccurredOn);
    }

    [Fact]
    public void 重複的交易整批拒絕但換匯的兩列可以使用相同編號()
    {
        var one = Transaction(-100) with { Code = "SAME" };
        Store.Import([one, one with { Gross = 3150, Currency = Currency.Twd }, one with { Gross = 100 }]);

        Fails(AccountingError.PayPalTransactionExists, () => Store.Import([Transaction(1), one with { Gross = -5 }]));

        Assert.Equal(3, Store.List().Count);
    }

    [Fact]
    public void 沒入帳過的可以整次復原而入帳過的不行()
    {
        Store.Import([Transaction(100), Transaction(200)]);
        _book.Clock.Now = _book.Clock.Now.AddMinutes(1);
        Store.Import([Transaction(300)]);

        Store.RemoveImport(Store.List()[0].Id);
        var left = Assert.Single(Store.List());
        Assert.Equal(300, left.Transaction.Gross);

        Post(left);
        Undo(left.Id);
        Fails(AccountingError.PayPalTransactionLocked, () => Store.RemoveImport(left.Id));
        Assert.True(Store.List()[0] is { HasHistory: true, IsPending: true });
    }

    [Fact]
    public void 入帳後不能改分類也不能再入帳()
    {
        Store.Import([Transaction(100)]);
        var item = Store.List()[0];
        Post(item);

        Fails(AccountingError.PayPalPosted, () => Store.SetKind(item.Id, PayPalKind.Hold));
        Fails(AccountingError.PayPalPosted, () => Post(item));
    }

    [Fact]
    public void 標示為保留款的不能入帳()
    {
        Store.Import([Transaction(100)]);
        var item = Store.List()[0];
        Store.SetKind(item.Id, PayPalKind.Hold);

        Fails(AccountingError.PayPalPosted, () => Post(item));
        Store.SetKind(item.Id, PayPalKind.Other);
        Post(item);
        Assert.True(Store.List()[0].IsPosted);
    }

    [Fact]
    public void 只能從同一幣別最近一筆開始取消()
    {
        Store.Import([Transaction(100), Transaction(200), Transaction(300) with { Currency = Currency.Eur }]);
        var items = Store.List();
        foreach (var item in items)
        {
            Post(item);
        }

        // 從傳票頁沖銷也受到相同的限制
        Fails(AccountingError.PayPalNotLatest, () => Undo(items[0].Id));
        Undo(items[1].Id);
        Undo(items[0].Id);

        Assert.Equal([false, false, true], Store.List().Select(item => item.IsPosted));
        Assert.Equal(new ExchangePosition(0, 0), Position(Currency.Usd));
        Assert.Equal(new ExchangePosition(300, 9600), Position(Currency.Eur));
    }

    [Fact]
    public void 一般傳票不能使用PayPal科目()
    {
        Store.Import([Transaction(100)]);
        Post(Store.List()[0]);
        var paypal = _book.Ledger.Accounts.ByRole(AccountRole.PayPal(Currency.Usd));
        Assert.Equal(("1116", "PayPal（USD）"), (paypal.Code, paypal.Name));

        var draft = _book.Ledger.Vouchers.CreateDraft(new VoucherContent(
            VoucherKind.General, new DateOnly(2026, 3, 2), "x", SimpleEntry.Transfer(50, paypal.Id, _book.Account("1113"))));

        Fails(AccountingError.PayPalAccountLocked, () => _book.Ledger.Vouchers.Post(draft));
    }

    [Fact]
    public void 原幣不足時全部復原而且不留下科目()
    {
        Store.Import([Transaction(-100)]);
        var before = _book.Dump();

        Fails(AccountingError.ExchangeInsufficient, () => Post(Store.List()[0]));

        Assert.Equal(before, _book.Dump());
    }

    [Fact]
    public void 外部工具也不能竄改交易與入帳紀錄()
    {
        Store.Import([Transaction(100)]);
        Post(Store.List()[0]);
        using var connection = _book.OpenRaw();
        foreach (var (sql, code) in new[]
        {
            ("UPDATE paypal_transaction SET gross = 5", "paypal_transaction_locked"),
            ("UPDATE paypal_transaction SET kind = 'other'", "paypal_posted"),
            ("DELETE FROM paypal_transaction", "paypal_transaction_locked"),
            ("INSERT OR REPLACE INTO paypal_transaction SELECT * FROM paypal_transaction", "paypal_transaction_exists"),
            ("UPDATE paypal_posting SET document_id = NULL", "paypal_transaction_locked"),
            ("DELETE FROM paypal_posting", "paypal_transaction_locked"),
            ("INSERT OR REPLACE INTO paypal_posting SELECT * FROM paypal_posting", "paypal_transaction_locked"),
        })
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            Assert.Contains($"'{code}'", Assert.Throws<SqliteException>(() => command.ExecuteNonQuery()).Message);
        }
    }

    [Fact]
    public void 年底評價與迴轉不影響平均成本而且可以補評價()
    {
        _book.Clock.Now = DateTimeOffset.Parse("2027-01-05T09:00:00+08:00", CultureInfo.InvariantCulture);
        Store.Import([Transaction(100, "2026-12-20T00:00:00Z"), Transaction(100, "2026-12-30T00:00:00Z")]);
        var items = Store.List();
        Post(items[0]);

        Assert.NotNull(Revalue(33));
        Assert.Equal(new ExchangePosition(100, 3300), Position(Currency.Usd, new DateOnly(2026, 12, 31)));
        Assert.Equal(new ExchangePosition(100, 3200), Position(Currency.Usd));
        Assert.Null(Revalue(33));

        // 評價後補登去年的交易，傳票仍可記在去年，再評價一次只記差額
        Assert.Equal(new DateOnly(2026, 12, 30), Post(items[1]));
        Assert.NotNull(Revalue(33));
        Assert.Equal(new ExchangePosition(200, 6600), Position(Currency.Usd, new DateOnly(2026, 12, 31)));
        Assert.Equal(new ExchangePosition(200, 6400), Position(Currency.Usd));

        VoucherNumber? Revalue(decimal rate) => Store.Revalue(new DateOnly(2026, 12, 31), "迴轉", (balances, accountOf) =>
        {
            var lines = ExchangePosting.Revaluation(
                balances.Select(balance => (balance.Account.Id, balance.Currency, balance.Position, new RateInput(rate, "x"))),
                accountOf(AccountRole.UnrealizedExchangeGain).Id, accountOf(AccountRole.UnrealizedExchangeLoss).Id);
            return lines.Count == 0 ? null : new VoucherContent(VoucherKind.ExchangeRevaluation, new DateOnly(2026, 12, 31), "評價", lines);
        });
    }

    [Fact]
    public void 取消的日期不能早於同一幣別後來的傳票()
    {
        Store.Import([Transaction(100, "2026-03-01T00:00:00Z"), Transaction(-50, "2026-03-05T00:00:00Z")]);
        var items = Store.List();
        Post(items[0]);
        Post(items[1]);
        _book.Clock.Now = _book.Clock.Now.AddDays(10);
        Undo(items[1].Id, new DateOnly(2026, 3, 8));

        // 3/5 支出、3/8 取消。如果 3/6 就取消收款，依日期重算時 3/6 到 3/8 的餘額會是負數
        Fails(AccountingError.PayPalDateOrder, () => Undo(items[0].Id, new DateOnly(2026, 3, 6)));
        Assert.Equal(new DateOnly(2026, 3, 8), Store.EarliestReversal(Store.List()[0].VoucherId!.Value));
        Undo(items[0].Id, new DateOnly(2026, 3, 8));

        // 重新入帳也不能早於取消的日期
        Fails(AccountingError.PayPalDateOrder, () => Store.Post([items[0].Id], documentId: null, sources => Content(sources, new DateOnly(2026, 3, 7))));
        Assert.Equal(new DateOnly(2026, 3, 8), Post(items[0]));
    }

    [Fact]
    public void 分錄和交易的淨額不同時全部復原()
    {
        Store.Import([Transaction(100)]);
        var before = _book.Dump();

        Assert.Throws<InvalidOperationException>(() => Store.Post([Store.List()[0].Id], documentId: null, sources =>
            Content(sources with { Transactions = [sources.Transactions[0] with { Transaction = sources.Transactions[0].Transaction with { Gross = 99 } }] }, new DateOnly(2026, 3, 2))));

        Assert.Equal(before, _book.Dump());
    }

    [Fact]
    public void 收款只能對應已過帳的憑證()
    {
        var document = _book.Ledger.Documents.Add(new DocumentEntry(
            Documents.Of(DocumentType.SalesElectronic) with
            {
                Month = new AccountingMonth(2026, 2), IssuedOn = new DateOnly(2026, 2, 10), FilingPeriod = new AccountingMonth(2026, 2),
                AccountId = _book.Account("4121"), SettlementAccountId = _book.Account("1113"),
            },
            new VoucherContent(VoucherKind.Document, new DateOnly(2026, 2, 10), "x", SimpleEntry.Transfer(1_050, _book.Account("1113"), _book.Account("1111")))));
        Store.Import([Transaction(100)]);
        var item = Store.List()[0];

        Fails(AccountingError.DocumentNotPosted, () => Store.Post([item.Id], document, sources => Content(sources, new DateOnly(2026, 3, 2))));
        _book.Ledger.Documents.PostDrafts([document]);
        Store.Post([item.Id], document, sources => Content(sources, new DateOnly(2026, 3, 2)));
        Assert.True(_book.Ledger.Documents.Get(document).IsPaid);
    }

    [Fact]
    public void 評價傳票不能改變原幣()
    {
        Store.Import([Transaction(100)]);
        Post(Store.List()[0]);
        var paypal = _book.Ledger.Accounts.ByRole(AccountRole.PayPal(Currency.Usd)).Id;
        foreach (var foreign in new[] { null, new ForeignAmount(Currency.Usd, 1, 32) })
        {
            var draft = _book.Ledger.Vouchers.CreateDraft(new VoucherContent(
                VoucherKind.ExchangeRevaluation, new DateOnly(2026, 3, 2), "x",
                [JournalLine.DebitOf(paypal, 50) with { Foreign = foreign }, JournalLine.CreditOf(_book.Account("1113"), 50)]));

            Fails(AccountingError.PayPalAccountLocked, () => _book.Ledger.Vouchers.Post(draft));
        }
    }

    /// <summary>
    /// 隨機收款、付款、換匯、取消與年底評價，日期跨年而且不照順序，並包含手續費。
    /// 每一步檢查餘額，最後只看傳票，依日期與號碼重算一次平均成本。
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void 任何順序的平均成本都能由傳票重算(int seed)
    {
        const int steps = 60;
        _book.Clock.Now = DateTimeOffset.Parse("2027-03-31T09:00:00+08:00", CultureInfo.InvariantCulture);
        var random = new Random(seed);
        Currency[] currencies = [Currency.Usd, Currency.Eur, Currency.Jpy, Currency.Twd];
        var history = new List<Ulid>();
        var (undone, late, revalued) = (0, 0, 0);
        for (var step = 0; step < steps; step++)
        {
            var currency = currencies[random.Next(currencies.Length)];
            var held = Position(currency).Amount;
            var choice = random.Next(11);
            if (choice < 2 && history.Count > 0)
            {
                // 取消的日期可以比最早可用的日期晚，最多晚 5 天
                var item = Store.List().Single(item => item.Id == history[^1]);
                Undo(item.Id, Store.EarliestReversal(item.VoucherId!.Value).AddDays(random.Next(6)));
                history.RemoveAt(history.Count - 1);
                undone++;
            }
            else if (choice == 10)
            {
                var before = currencies.Select(item => Position(item)).ToList();
                revalued += Revalue(random.Next(2900, 3500) / 100m) is null ? 0 : 1;
                Assert.Equal(before, currencies.Select(item => Position(item)));
            }
            else if (choice < 6 || held < 10)
            {
                var gross = Amount(currency, 1_000, 90_000);
                Add(gross, -decimal.Round(gross * random.Next(0, 60) / 1000m, currency.DecimalPlaces), currency);
            }
            else if (choice < 9)
            {
                // 約三分之一全部用完，手續費也包含在內
                var net = random.Next(3) == 0 ? held : Math.Min(held, Amount(currency, 1_000, 50_000));
                var fee = decimal.Round(net * random.Next(0, 50) / 1000m, currency.DecimalPlaces);
                Add(-(net - fee), -fee, currency);
            }
            else
            {
                var target = currencies.Where(other => other != currency).ElementAt(random.Next(3));
                var paid = At(Transaction(-Math.Min(held, Amount(currency, 1_000, 50_000))) with { Currency = currency, Code = $"C{step}" });
                var received = paid with { Gross = Amount(target, 1_000, 50_000), Currency = target };
                Store.Import([paid, received]);
                var pair = Store.List().Where(item => item.Transaction.Code == paid.Code).OrderBy(item => item.Transaction.Gross).ToList();
                late += Post(pair[0], pair[1]) > paid.OccurredOn ? 1 : 0;
                history.Add(pair[0].Id);
            }

            foreach (var balance in Store.Balances())
            {
                Assert.True(balance.Position.Amount >= 0 && balance.Position.Book >= 0, $"{seed}/{step}：{balance}");
                Assert.True(balance.Position.Amount != 0 || balance.Position.Book == 0, $"{seed}/{step}：{balance}");
            }
        }

        // 確認隨機的內容真的包含這些情況
        Assert.True(undone > 0 && late > 0 && revalued > 0, $"取消 {undone}、延後 {late}、評價 {revalued}");
        var vouchers = _book.Ledger.Vouchers.List().Where(item => item.Number is not null).OrderBy(item => (item.Date, item.Number!.Value.Sequence))
            .Select(item => _book.Ledger.Vouchers.Get(item.Id)).ToList();
        Assert.Equal([2026, 2027], vouchers.Select(voucher => voucher.Content.Date.Year).Distinct());
        var revaluations = vouchers.Where(voucher => voucher.Content.Kind == VoucherKind.ExchangeRevaluation).Select(voucher => voucher.Id).ToHashSet();
        var roles = _book.Ledger.Accounts.List().ToDictionary(usage => usage.Account.Id, usage => usage.Account.Role);
        var positions = new Dictionary<Ulid, ExchangePosition>();
        foreach (var voucher in vouchers.Where(voucher => !revaluations.Contains(voucher.Id) && !revaluations.Contains(voucher.ReversesId ?? voucher.Id)))
        {
            foreach (var line in voucher.Content.Lines.Where(line => AccountRole.IsPayPal(roles[line.AccountId])))
            {
                var position = positions.GetValueOrDefault(line.AccountId);
                var amount = line.Foreign?.Amount ?? line.Debit + line.Credit;
                if (line.Credit > 0 && voucher.ReversesId is null)
                {
                    Assert.Equal(position.CostOf(amount), line.Credit);
                }

                positions[line.AccountId] = new(position.Amount + (line.Debit > 0 ? amount : -amount), position.Book + line.Debit - line.Credit);
                Assert.True(positions[line.AccountId] is { Amount: >= 0, Book: >= 0 }, $"{seed}：{voucher.Number}");
            }
        }

        Assert.All(Store.Balances(), balance => Assert.Equal(balance.Position, positions[balance.Account.Id]));

        decimal Amount(Currency currency, int min, int max) => random.Next(min, max) / (currency.DecimalPlaces == 0 ? 1m : 100m);

        // 大致往後，但前後 10 天內不照順序，從 2026-12-01 到 2027-02
        PayPalTransaction At(PayPalTransaction transaction) => transaction with
        {
            OccurredAt = new DateTimeOffset(2026, 12, 11, 3, 0, 0, TimeSpan.Zero).AddDays((history.Count * 60 / steps) + random.Next(-10, 11)),
        };

        void Add(decimal gross, decimal fee, Currency currency)
        {
            var transaction = At(Transaction(gross) with { Currency = currency, Fee = fee });
            Store.Import([transaction]);
            var item = Store.List().Single(item => item.Transaction.Code == transaction.Code);
            late += Post(item) > transaction.OccurredOn ? 1 : 0;
            history.Add(item.Id);
        }

        VoucherNumber? Revalue(decimal rate) => Store.Revalue(new DateOnly(2026, 12, 31), "迴轉", (balances, accountOf) =>
        {
            var lines = ExchangePosting.Revaluation(
                balances.Where(balance => balance.Currency != Currency.Twd).Select(balance => (balance.Account.Id, balance.Currency, balance.Position, new RateInput(rate, "x"))),
                accountOf(AccountRole.UnrealizedExchangeGain).Id, accountOf(AccountRole.UnrealizedExchangeLoss).Id);
            return lines.Count == 0 ? null : new VoucherContent(VoucherKind.ExchangeRevaluation, new DateOnly(2026, 12, 31), "評價", lines);
        });
    }

    private PayPalTransaction Transaction(decimal gross, string time = "2026-03-02T00:00:00Z") => new()
    {
        Code = $"TX{_next++}", Currency = Currency.Usd, Gross = gross, OccurredAt = DateTimeOffset.Parse(time, CultureInfo.InvariantCulture), Kind = PayPalKind.Unknown,
    };

    /// <summary>兩筆時是換匯。日期不早於同一幣別最後的傳票。</summary>
    /// <returns>記帳日期。</returns>
    private DateOnly Post(params StoredPayPalTransaction[] items)
    {
        var date = default(DateOnly);
        Store.Post([.. items.Select(item => item.Id)], documentId: null, sources =>
        {
            var occurred = sources.Transactions[0].Transaction.OccurredOn;
            return Content(sources, date = sources.LastDate > occurred ? sources.LastDate.Value : occurred);
        });
        return date;
    }

    /// <summary>收支都對應到業主往來，匯率 32；換匯的目的幣別是 30。</summary>
    private static VoucherContent Content(PayPalSources sources, DateOnly date)
    {
        var (first, last) = (sources.Transactions[0].Transaction, sources.Transactions[^1].Transaction);
        var accounts = AccountsOf(sources, first.Currency);
        var rate = new RateInput(first.Currency == Currency.Twd ? 1 : 32, "x");
        return new VoucherContent(VoucherKind.PayPal, date, "x", sources.Transactions.Count == 2
            ? ExchangePosting.Conversion(first, last, new RateInput(30, "x"), sources.PositionOf(first.Currency), accounts, sources.AccountOf(AccountRole.PayPal(last.Currency)).Id)
            : ExchangePosting.Other(
                first, sources.AccountOf(AccountRole.OwnerAccount).Id, decimal.Round(Math.Abs(first.Gross) * rate.Rate, 2), rate, sources.PositionOf(first.Currency), accounts));
    }

    private static ExchangeAccounts AccountsOf(PayPalSources sources, Currency currency) => new(
        sources.AccountOf(AccountRole.PayPal(currency)).Id, sources.AccountOf(AccountRole.FeeExpense).Id,
        sources.AccountOf(AccountRole.ExchangeGain).Id, sources.AccountOf(AccountRole.ExchangeLoss).Id);

    private void Undo(Ulid id, DateOnly? date = null)
    {
        var voucher = _book.Ledger.Vouchers.Get(Store.List().Single(item => item.Id == id).VoucherId!.Value);
        _book.Ledger.Vouchers.Reverse(voucher.Id, date ?? voucher.Content.Date, "取消");
    }

    private ExchangePosition Position(Currency currency, DateOnly? date = null) =>
        Store.Balances(date).SingleOrDefault(balance => balance.Currency == currency)?.Position ?? default;

    private static void Fails(AccountingError error, Action action) => Assert.Equal(error, Assert.Throws<AccountingException>(action).Error);
}
