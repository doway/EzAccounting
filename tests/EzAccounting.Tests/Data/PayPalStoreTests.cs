using System.Globalization;
using EzAccounting.Core;
using EzAccounting.Data;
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

    /// <summary>隨機收款、付款、換匯與取消，每一步都和獨立的模型比對，最後依傳票順序重算一次。</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void 任何順序的平均成本都能由傳票重算(int seed)
    {
        var random = new Random(seed);
        Currency[] currencies = [Currency.Usd, Currency.Eur, Currency.Jpy, Currency.Twd];
        var history = new List<(Ulid Id, Currency[] Currencies)>();
        for (var step = 0; step < 60; step++)
        {
            var currency = currencies[random.Next(currencies.Length)];
            var held = Position(currency).Amount;
            var choice = random.Next(10);
            if (choice < 2 && history.Count > 0)
            {
                Undo(history[^1].Id);
                history.RemoveAt(history.Count - 1);
            }
            else if (choice < 5 || held == 0)
            {
                history.Add((Add(Amount(currency, 1, 90000), currency), [currency]));
            }
            else if (choice < 8)
            {
                // 三次中約有一次全部用完
                history.Add((Add(-(random.Next(3) == 0 ? held : Math.Min(held, Amount(currency, 1, 50000))), currency), [currency]));
            }
            else
            {
                var target = currencies.Where(other => other != currency).ElementAt(random.Next(3));
                var paid = Transaction(-Math.Min(held, Amount(currency, 100, 50000))) with { Currency = currency, Code = $"C{step}" };
                var received = paid with { Gross = Amount(target, 100, 50000), Currency = target };
                Store.Import([paid, received]);
                var pair = Store.List().Where(item => item.Transaction.Code == paid.Code).OrderBy(item => item.Transaction.Gross).ToList();
                Post(pair[0], pair[1]);
                history.Add((pair[0].Id, [currency, target]));
            }

            foreach (var balance in Store.Balances())
            {
                Assert.True(balance.Position.Amount >= 0 && balance.Position.Book >= 0, $"{seed}/{step}：{balance}");
                Assert.True(balance.Position.Amount != 0 || balance.Position.Book == 0, $"{seed}/{step}：{balance}");
            }
        }

        // 只看傳票，依日期與號碼重算：每一筆支出都等於當時的平均成本
        var vouchers = _book.Ledger.Vouchers.List().Where(item => item.Number is not null).OrderBy(item => (item.Date, item.Number!.Value.Sequence))
            .Select(item => _book.Ledger.Vouchers.Get(item.Id)).ToList();
        var roles = _book.Ledger.Accounts.List().ToDictionary(usage => usage.Account.Id, usage => usage.Account.Role);
        var positions = new Dictionary<Ulid, ExchangePosition>();
        foreach (var voucher in vouchers)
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
            }
        }

        Assert.All(Store.Balances(), balance => Assert.Equal(balance.Position, positions[balance.Account.Id]));

        decimal Amount(Currency currency, int min, int max) => random.Next(min, max) / (currency.DecimalPlaces == 0 ? 1m : 100m);

        Ulid Add(decimal gross, Currency currency)
        {
            var transaction = Transaction(gross) with { Currency = currency };
            Store.Import([transaction]);
            var item = Store.List().Single(item => item.Transaction.Code == transaction.Code);
            Post(item);
            return item.Id;
        }
    }

    private PayPalTransaction Transaction(decimal gross, string time = "2026-03-02T00:00:00Z") => new()
    {
        Code = $"TX{_next++}", Currency = Currency.Usd, Gross = gross, OccurredAt = DateTimeOffset.Parse(time, CultureInfo.InvariantCulture), Kind = PayPalKind.Unknown,
    };

    /// <summary>收支都對應到業主往來，匯率 32；兩筆時是換匯。</summary>
    /// <returns>記帳日期。</returns>
    private DateOnly Post(params StoredPayPalTransaction[] items)
    {
        var date = default(DateOnly);
        Store.Post([.. items.Select(item => item.Id)], documentId: null, sources =>
        {
            var (first, last) = (sources.Transactions[0].Transaction, sources.Transactions[^1].Transaction);
            var accounts = AccountsOf(sources, first.Currency);
            date = new[] { first.OccurredOn, sources.LastDate ?? first.OccurredOn }.Max();
            var rate = new RateInput(first.Currency == Currency.Twd ? 1 : 32, "x");
            return new VoucherContent(VoucherKind.PayPal, date, "x", items.Length == 2
                ? ExchangePosting.Conversion(first, last, new RateInput(30, "x"), sources.PositionOf(first.Currency), accounts, sources.AccountOf(AccountRole.PayPal(last.Currency)).Id)
                : ExchangePosting.Other(
                    first, sources.AccountOf(AccountRole.OwnerAccount).Id, decimal.Round(Math.Abs(first.Gross) * rate.Rate, 2), rate, sources.PositionOf(first.Currency), accounts));
        });
        return date;
    }

    private static ExchangeAccounts AccountsOf(PayPalSources sources, Currency currency) => new(
        sources.AccountOf(AccountRole.PayPal(currency)).Id, sources.AccountOf(AccountRole.FeeExpense).Id,
        sources.AccountOf(AccountRole.ExchangeGain).Id, sources.AccountOf(AccountRole.ExchangeLoss).Id);

    private void Undo(Ulid id)
    {
        var voucher = _book.Ledger.Vouchers.Get(Store.List().Single(item => item.Id == id).VoucherId!.Value);
        _book.Ledger.Vouchers.Reverse(voucher.Id, voucher.Content.Date, "取消");
    }

    private ExchangePosition Position(Currency currency, DateOnly? date = null) =>
        Store.Balances(date).SingleOrDefault(balance => balance.Currency == currency)?.Position ?? default;

    private static void Fails(AccountingError error, Action action) => Assert.Equal(error, Assert.Throws<AccountingException>(action).Error);
}
