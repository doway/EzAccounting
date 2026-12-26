using EzAccounting.Application;
using static EzAccounting.Tests.Application.PayPalSample;

namespace EzAccounting.Tests.Application;

/// <summary>年底評價與兌換損益計算表。今天固定為 2027-01-05。</summary>
public sealed class RevaluationServiceTests : PayPalTestBase
{
    private const string Bank = "某銀行 2026-12-31";

    public RevaluationServiceTests() => Clock.Now = new Data.TestClock("2027-01-05 09:00").Now;

    private RevaluationService Revaluation => Workspace.Revaluation;

    [Fact]
    public void 評價餘額與還沒收款的憑證並在次年迴轉()
    {
        Fund(100, 30);
        var open = Invoice("AB00000001", 200, 31);
        Invoice("AB00000002", 0, 0, amount: 500);
        Invoice("AB00000003", 300, 31, settlement: "1113");
        Assert.Equal([2026], Revaluation.Years());

        var detail = Revaluation.Get(2026);
        Assert.Equal(
            [("", "PayPal（USD）", 100m, 3_000m), (open, "應收帳款 2026-09-10 AB00000001 Example Studio", 200m, 6_200m)],
            detail.Items.Select(item => (item.DocumentId, item.Name, item.Amount, item.Book)));
        Assert.Equal((null, false), (detail.Problem, detail.IsRepeated));
        Assert.Equal(["USD"], detail.Currencies);

        var preview = Revaluation.Preview(Input(32));
        Assert.Equal("未實現兌換利益 400 元", preview.Result);
        Assert.Equal(["1116 PayPal（USD）", "7183 未實現兌換利益", "1191 應收帳款", "7183 未實現兌換利益"], preview.Lines.Select(line => line.AccountName));
        Assert.DoesNotContain(Workspace.Accounts.List(), account => account.Code == "7183");

        Assert.NotNull(Revaluation.Post(Input(32)));
        Assert.Equal((3_200m, 400m), (Balance("1116", "2026-12"), Balance("7183", "2026-12")));
        Assert.Equal(6_400m + 500, Balance("1191", "2026-12"));
        Assert.Equal((3_000m, 6_700m, -400m), (Balance("1116", "2027-01"), Balance("1191", "2027-01"), Balance("7183", "2027-01")));
    }

    [Fact]
    public void 預覽時兩個新科目的編號不同()
    {
        // 美元升值、歐元貶值時同時需要兩個新科目
        Fund(100, 30);
        Import(Conversion("C1", "-50.00", "USD"), Conversion("C2", "40.00", "EUR"));
        Post("C1", Service.Get(Id("C1")).Suggestion with { Rate = 36, RateSource = Bank });

        var preview = Revaluation.Preview(new RevaluationInput(2026, [new("USD", 32, Bank), new("EUR", 34, Bank)], []));

        Assert.Equal(["7183 未實現兌換利益", "7184 未實現兌換損失"], preview.Lines.Select(line => line.AccountName).Where(name => name.Contains("未實現", StringComparison.Ordinal)));
        Assert.Equal("未實現兌換利益 20 元", preview.Result);
    }

    [Fact]
    public void 已經用其他方式收款的憑證可以排除()
    {
        var first = Invoice("AB00000001", 200, 31);
        Invoice("AB00000002", 100, 31);

        Assert.Equal("未實現兌換利益 100 元", Revaluation.Preview(Input(32, first)).Result);
        Revaluation.Post(Input(32));

        // 評價後才發現要排除：只記差額
        Assert.True(Revaluation.Get(2026).IsRepeated);
        Assert.Equal("未實現兌換損失 200 元", Revaluation.Preview(Input(32, first)).Result);
        Revaluation.Post(Input(32, first));
        Assert.Equal("沒有差額，不需要評價。", Revaluation.Preview(Input(32, first)).Result);
        Assert.Null(Revaluation.Post(Input(32, first)));
        Assert.Equal((9_400m, 9_300m), (Balance("1191", "2026-12"), Balance("1191", "2027-01")));
    }

    /// <summary>以當年底的帳為準：次年的收款不影響，更正後還沒過帳的不在帳上。</summary>
    [Fact]
    public void 次年收款的憑證仍然要評價()
    {
        var paid = Invoice("AB00000001", 200, 31);
        var corrected = Invoice("AB00000002", 100, 31);
        Import(Row("T1", "01/03/2027", "200.00"));
        Assert.Equal(new DateOnly(2027, 1, 3), Pay("T1", paid, 33).Date);
        Workspace.Documents.Reopen(corrected);
        Workspace.Documents.Save(corrected, Workspace.Documents.Get(corrected).Input with { ForeignAmount = 90 });

        Assert.Equal([(paid, 200m, 6_200m)], Revaluation.Get(2026).Items.Select(item => (item.DocumentId, item.Amount, item.Book)));
        Workspace.Documents.PostDrafts([corrected]);
        Assert.Equal([(paid, 200m, 6_200m), (corrected, 90m, 2_790m)], Revaluation.Get(2026).Items.Select(item => (item.DocumentId, item.Amount, item.Book)));
        Revaluation.Post(Input(32));
        Assert.Equal(9_280m, Balance("1191", "2026-12"));
    }

    [Fact]
    public void 還不能評價時說明原因()
    {
        Fund(100, 30);
        Assert.Contains("還沒結束", Revaluation.Get(2027).Problem);

        Import(Row("T1", "12/31/2026", "-5.00"), Row("T2", "01/01/2027", "-5.00"));
        Assert.Contains("還有 1 筆", Revaluation.Get(2026).Problem);
        Assert.Contains("還有 1 筆", Assert.Throws<UserErrorException>(() => Revaluation.Post(Input(32))).Message);

        Post("T1", new PayPalEntry { AccountId = AccountId("6135"), TwdAmount = 150 });
        Assert.Contains("1 USD", Assert.Throws<UserErrorException>(() => Revaluation.Preview(new RevaluationInput(2026, [], []))).Message);
        Assert.Contains("匯率來源", Assert.Throws<UserErrorException>(() => Revaluation.Preview(new RevaluationInput(2026, [new("USD", 32, "")], []))).Message);
        Revaluation.Preview(Input(32));

        foreach (var month in new[] { "2026-09", "2026-10", "2026-11", "2026-12" })
        {
            Workspace.Periods.Close(month);
        }

        Assert.Contains("2026-12 已經關帳", Assert.Throws<UserErrorException>(() => Revaluation.Preview(Input(32))).Message);
    }

    [Fact]
    public void 沒有外幣時不需要評價()
    {
        Invoice("AB00000001", 0, 0, amount: 500);

        Assert.Empty(Revaluation.Years());
    }

    // 兌換損益計算表

    /// <summary>規格 SC-003：合計等於兌換利益減兌換損失；未實現的部分分開列出。</summary>
    [Fact]
    public void 兌換損益計算表列出成本的計算過程()
    {
        Fund(100, 30);
        Import(Row("T1", "10/05/2026", "-40.00"));
        Post("T1", new PayPalEntry { AccountId = AccountId("6135"), TwdAmount = 1_240 });
        Import(Conversion("C1", "-10.00", "USD", "10/25/2026"), Conversion("C2", "9.00", "EUR", "10/25/2026"));
        Post("C1", Service.Get(Id("C1")).Suggestion with { Rate = 32, RateSource = Bank });
        Journal(new DateOnly(2026, 11, 3), "7182", "1113", 7);
        Revaluation.Post(new RevaluationInput(2026, [new("USD", 33, Bank), new("EUR", 32, Bank)], []));

        Assert.Equal(
            [
                "Heading|||1116 PayPal（USD）|||||",
                "Normal|||期初餘額|||100|3,000|",
                "Normal|2026-10-05|PayPal 其他收支 Example Studio|-40|-1,200|60|1,800|40",
                "Normal|2026-10-25|PayPal 換匯 Example Studio|-10|-300|50|1,500|-12",
                "Heading|||1117 PayPal（EUR）|||||",
                "Normal|||期初餘額|||0|0|",
                "Normal|2026-10-25|PayPal 換匯 Example Studio|9|288|9|288|",
                "Heading|||沒有經過 PayPal 的兌換損益|||||",
                "Normal|2026-11-03|調整|||||-7",
                "Total|||已實現兌換損益合計（利益減損失）|||||21",
                "Heading|||未實現兌換損益（年底評價與迴轉，不計入上面的合計）|||||",
                "Normal|2026-12-31|2026 年底外幣評價|||||150",
                "Subtotal|||未實現兌換損益合計|||||150",
            ],
            Lines("2026-10", "2026-12"));
        Assert.Equal(21, Balance("7181", "2026-12") - Balance("7182", "2026-12"));

        // 次年的期初沿用成本，不含評價；迴轉列在未實現
        Assert.Equal("Normal|||期初餘額|||50|1,500|", Lines("2027-01", "2027-01")[1]);
        Assert.Equal("Subtotal|||未實現兌換損益合計|||||-150", Lines("2027-01", "2027-01")[^1]);
        Assert.Equal("Total|||已實現兌換損益合計（利益減損失）|||||0", Lines("2027-01", "2027-01")[^4]);
    }

    /// <summary>規格 SC-002、SC-003：任何順序的收款、支出、換匯、提領與取消。</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void 隨機順序的結果都對得起來(int seed)
    {
        var random = new Random(seed);
        var posted = new Stack<string>();
        for (var i = 0; i < 24; i++)
        {
            var date = new DateOnly(2026, 9, 11).AddDays((i * 4) + random.Next(-8, 4));
            var day = date.ToString("MM'/'dd'/'yyyy", System.Globalization.CultureInfo.InvariantCulture);
            var (code, usd) = ($"R{i}", Service.Balances().FirstOrDefault(balance => balance.Currency == "USD")?.Book ?? 0);
            var amount = decimal.Round(usd * random.Next(1, 101) / 100, 2);
            switch (random.Next(5))
            {
                case 1 when amount > 1:
                    Import(Row(code, day, $"-{amount:0.00}"));
                    Post(code, new PayPalEntry { AccountId = AccountId("6135"), Rate = RandomRate(), RateSource = Bank });
                    break;
                case 2 when amount > 1:
                    Import(Row(code, day, $"-{amount:0.00}", ("Type", "General Withdrawal")));
                    Post(code, new PayPalEntry { AccountId = AccountId("1113"), TwdAmount = decimal.Round(amount * RandomRate(), 0) });
                    break;
                case 3 when amount > 1:
                    Import(Conversion(code, $"-{amount:0.00}", "USD", day), Conversion(code + "E", $"{decimal.Round(amount * 0.9m, 2):0.00}", "EUR", day));
                    Post(code, new PayPalEntry { PairId = Id(code + "E"), Rate = RandomRate(), RateSource = Bank });
                    break;
                case 4 when posted.Count > 0:
                    Service.Undo(posted.Pop());
                    continue;
                default:
                    var gross = random.Next(100, 100_000) / 100m;
                    var fee = decimal.Round(gross * 0.044m, 2);
                    Import(Row(code, day, $"{gross:0.00}", ("Fee", $"-{fee:0.00}"), ("Net", $"{gross - fee:0.00}")));
                    Pay(code, Invoice($"RR{i:00000000}", gross, RandomRate()), RandomRate());
                    break;
            }

            posted.Push(Id(code));
        }

        foreach (var (from, to) in new[] { ("2026-09", "2026-12"), ("2026-11", "2026-12") })
        {
            var report = Workspace.Reports.Create(new ReportRequest(ReportKind.ExchangeGainLoss, from, to));
            var movements = new[] { "7181", "7182" }.Select(code => Workspace.Reports.Create(new ReportRequest(ReportKind.GeneralLedger, from, to, AccountId: AccountId(code))).Rows[^1].Cells).ToList();
            Assert.Equal(movements.Sum(cells => cells[4].Amount!.Value - cells[3].Amount!.Value), report.Rows.Single(row => row.Style == ReportRowStyle.Total).Cells[^1].Amount);
            Assert.Null(Workspace.Reports.Create(new ReportRequest(ReportKind.BalanceSheet, from, to)).Imbalance);

            // 計算表最後的餘額就是帳上的餘額；原幣是 0 時帳面也是 0
            foreach (var balance in Service.Balances())
            {
                var last = report.Rows.SkipWhile(row => !row.Cells[2].Text.EndsWith($"（{balance.Currency}）", StringComparison.Ordinal)).Skip(1).TakeWhile(row => row.Style == ReportRowStyle.Normal).LastOrDefault();
                Assert.Equal((balance.Book, balance.BookTwd), last is null ? (0, 0) : (last.Cells[5].Amount, last.Cells[6].Amount));
                Assert.True(balance.Book != 0 || balance.BookTwd == 0);
            }
        }

        decimal RandomRate() => random.Next(29_000, 34_000) / 1000m;
    }

    private static RevaluationInput Input(decimal rate, params string[] excluded) => new(2026, [new("USD", rate, Bank)], excluded);

    private void Journal(DateOnly date, string debit, string credit, decimal amount) => Workspace.Vouchers.Post(Workspace.Vouchers.SaveDraft(
        null, new VoucherInput(EntryMode.General, date, "調整", [new(AccountId(debit), amount, 0), new(AccountId(credit), 0, amount)])));

    /// <summary>科目在月底的餘額；損益科目從當年開始計算。</summary>
    private decimal Balance(string code, string month) => Workspace.Reports.Create(new ReportRequest(
        ReportKind.GeneralLedger, month[..4] == "2026" ? "2026-09" : "2027-01", month, AccountId: AccountId(code))).Rows[^1].Cells[^1].Amount!.Value;

    /// <summary>不含傳票號碼。</summary>
    private List<string> Lines(string from, string to) =>
    [
        .. Workspace.Reports.Create(new ReportRequest(ReportKind.ExchangeGainLoss, from, to)).Rows.Select(row => string.Join('|',
            row.Cells.Select(cell => cell.Text).Where((_, index) => index != 1 || row.Cells[1].Text.Length == 0).Prepend(row.Style.ToString()))),
    ];
}
