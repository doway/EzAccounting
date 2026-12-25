using System.Diagnostics;
using System.Globalization;
using EzAccounting.Application;
using EzAccounting.Core;
using EzAccounting.Data;
using EzAccounting.Tests.Data;
using EzAccounting.Tests.Tax;

namespace EzAccounting.Tests.Application;

/// <summary>帳務從 2026-01-15 開始，今天是 2027-11-20，因此資料跨兩個年度。</summary>
public sealed class ReportServiceTests : IDisposable
{
    private readonly TestLedger _book = new(capital: 100_000);
    private readonly Workspace _workspace;

    public ReportServiceTests()
    {
        _book.Clock.Now = new TestClock("2027-11-20 09:00").Now;
        _workspace = new Workspace(_book.DatabasePath, _book.Clock);
    }

    private ReportService Service => _workspace.Reports;

    public void Dispose() => _book.Dispose();

    // 每一張報表的內容

    [Fact]
    public void 損益表()
    {
        PostSample();

        var report = Service.Create(new ReportRequest(ReportKind.IncomeStatement, "2027-01", "2027-11"));

        Assert.Equal(["項目", "2027-01 至 2027-11", "2026-01 至 2026-11", "增減"], report.Columns.Select(column => column.Name));
        Assert.Equal(
            [
                "營業收入", "4114 銷貨折讓|-500|0|-500", "4121 勞務收入|20,000|50,000|-30,000", "營業收入淨額|19,500|50,000|-30,500",
                "營業成本合計|0|0|0", "營業毛利|19,500|50,000|-30,500",
                "營業費用", "6112 租金支出|24,000|12,000|12,000", "營業費用合計|24,000|12,000|12,000", "營業淨利（淨損）|-4,500|38,000|-42,500",
                "營業外收入", "7111 利息收入|10.5|0|10.5", "營業外收入合計|10.5|0|10.5",
                "營業外支出合計|0|0|0", "稅前淨利（淨損）|-4,489.5|38,000|-42,489.5", "所得稅費用合計|0|0|0", "本期淨利（淨損）|-4,489.5|38,000|-42,489.5",
            ],
            Lines(report));
        Assert.Equal("2027-01-01 至 2027-11-20", report.PeriodText);
        Assert.Null(report.Imbalance);
    }

    /// <summary>2026 年的淨利 38,000 併入累積盈虧，2027 年的淨損列在本期損益。</summary>
    [Fact]
    public void 資產負債表()
    {
        PostSample();

        var report = Service.Create(new ReportRequest(ReportKind.BalanceSheet, "2027-01", "2027-11"));

        Assert.Equal(["項目", "2027-11-20", "2026-11-30", "增減"], report.Columns.Select(column => column.Name));
        Assert.Equal(
            [
                "流動資產", "1113 銀行存款|63,510.5|68,000|-4,489.5", "流動資產合計|63,510.5|68,000|-4,489.5",
                "非流動資產", "1431 辦公設備—成本|60,000|60,000|0", "非流動資產合計|60,000|60,000|0", "資產總額|123,510.5|128,000|-4,489.5",
                "流動負債合計|0|0|0", "非流動負債", "2393 業主（股東）往來|-10,000|-10,000|0", "非流動負債合計|-10,000|-10,000|0", "負債總額|-10,000|-10,000|0",
                "權益", "311 資本（或股本）|100,000|100,000|0", "3351 累積盈虧|38,000|0|38,000", "本期損益|-4,489.5|38,000|-42,489.5",
                "權益總額|133,510.5|138,000|-4,489.5", "負債及權益總額|123,510.5|128,000|-4,489.5",
            ],
            Lines(report));
        Assert.Null(report.Imbalance);

        // 本期損益連到同一年的損益表
        var profit = Service.Create(report.Rows.Single(row => row.Cells[0].Text == "本期損益").Link!.Report!);
        Assert.Equal((ReportKind.IncomeStatement, "2027-01", -4_489.5m), (profit.Request.Kind, profit.Request.From, profit.Rows[^1].Cells[1].Amount));
    }

    [Fact]
    public void 總分類帳()
    {
        PostSample();

        var bank = Service.Create(new ReportRequest(ReportKind.GeneralLedger, "2027-02", "2027-03", AccountId: Id("1113")));
        Assert.Equal(
            [
                "||1113 銀行存款|||", "||期初餘額|||68,000", "2027-02-05|2027-0001|房租||24,000|44,000", "2027-03-05|2027-0002|專案收入|20,000||64,000",
                "||本期合計與期末餘額|20,000|24,000|64,000",
            ],
            Lines(bank));

        // 費用每年從 0 開始
        var rent = Service.Create(new ReportRequest(ReportKind.GeneralLedger, "2027-01", "2027-11", AccountId: Id("6112")));
        Assert.Equal(["||6112 租金支出|||", "||期初餘額|||0", "2027-02-05|2027-0001|房租|24,000||24,000", "||本期合計與期末餘額|24,000|0|24,000"], Lines(rent));

        var earnings = Service.Create(new ReportRequest(ReportKind.GeneralLedger, "2027-01", "2027-11", AccountId: Id("3351")));
        Assert.Equal(
            ["||3351 累積盈虧|||", "||期初餘額（不含以前年度損益）|||0", "||加：以前年度損益 38,000|||38,000", "||本期合計與期末餘額|0|0|38,000"], Lines(earnings));
        Assert.Equal(new ReportRequest(ReportKind.IncomeStatement, "2026-01", "2026-12"), earnings.Rows[2].Link!.Report);

        // 每一筆都能開啟原來的傳票
        Assert.Equal("2027-0001", _workspace.Vouchers.Get(bank.Rows[2].Link!.VoucherId!).Number);
    }

    [Fact]
    public void 試算表與日記帳()
    {
        PostSample();

        var trial = Service.Create(new ReportRequest(ReportKind.TrialBalance, "2027-02", "2027-02"));
        Assert.Equal(
            [
                "1113 銀行存款||24,000|44,000|", "1431 辦公設備—成本|||60,000|", "2393 業主（股東）往來|||10,000|", "311 資本（或股本）||||100,000",
                "3351 累積盈虧||||38,000", "6112 租金支出|24,000||24,000|", "合計|24,000|24,000|138,000|138,000",
            ],
            Lines(trial));

        var journal = Service.Create(new ReportRequest(ReportKind.Journal, "2027-02", "2027-02"));
        Assert.Equal(
            ["2027-02-05|2027-0001|房租||", "||6112 租金支出|24,000|", "||1113 銀行存款||24,000", "||合計|24,000|24,000"], Lines(journal));
        Assert.All(journal.Rows.SkipLast(1), row => Assert.Equal("2027-0001", _workspace.Vouchers.Get(row.Link!.VoucherId!).Number));
    }

    // 勾稽

    /// <summary>規格 SC-001、SC-002：以隨機傳票檢查，並和逐筆加總的結果比對。</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void 五種報表互相一致且等於傳票加總(int seed)
    {
        var lines = PostRandom(new Random(seed), 80);
        var before = _book.Dump();
        var accounts = _book.Ledger.Accounts.List().Select(usage => usage.Account).ToDictionary(account => account.Id.ToString());
        foreach (var (from, to) in new[] { ("2026-01", "2026-12"), ("2027-01", "2027-11"), ("2027-02", "2027-04"), ("2026-12", "2026-12"), ("2026-03", "2026-07") })
        {
            var (first, last) = (AccountingMonth.Parse(from).FirstDay, AccountingMonth.Parse(to).LastDay);
            var year = new DateOnly(last.Year, 1, 1);
            var trial = Service.Create(new ReportRequest(ReportKind.TrialBalance, from, to));
            var sheet = Service.Create(new ReportRequest(ReportKind.BalanceSheet, from, to, ReportComparison.PreviousPeriod));
            var statement = Service.Create(new ReportRequest(ReportKind.IncomeStatement, from, to));
            Assert.Null(trial.Imbalance);
            Assert.Null(sheet.Imbalance);
            Assert.Equal(Amount(sheet, "資產總額"), Amount(sheet, "負債及權益總額"));
            Assert.Equal(Amount(sheet, "資產總額", 2), Amount(sheet, "負債及權益總額", 2));

            foreach (var row in trial.Rows.SkipLast(1))
            {
                var account = accounts[row.Link!.Report!.AccountId!];
                var isProfit = FinancialStatements.IsProfitOrLoss(account.Type);
                var closing = Balance(line => line.Account == account.Id && line.Date <= last && (!isProfit || line.Date >= year));
                if (account.Role == AccountRole.RetainedEarnings)
                {
                    closing += Balance(line => line.Date < year && FinancialStatements.IsProfitOrLoss(accounts[line.Account.ToString()].Type));
                }

                Assert.Equal(closing, (row.Cells[3].Amount ?? 0) - (row.Cells[4].Amount ?? 0));
                Assert.Equal(Sum(line => line.Account == account.Id && line.Date >= first && line.Date <= last, line => line.Debit), row.Cells[1].Amount ?? 0);
                var natural = FinancialStatements.Natural(account.Type, closing);
                Assert.Equal(natural, Service.Create(row.Link.Report).Rows[^1].Cells[5].Amount);
                var name = $"{account.Code} {account.Name}";
                if (!isProfit && closing != 0)
                {
                    Assert.Equal(natural, Amount(sheet, name));
                }

                if (isProfit && Balance(line => line.Account == account.Id && line.Date >= first && line.Date <= last) is var period and not 0)
                {
                    Assert.Equal(FinancialStatements.Natural(account.Type, period), Amount(statement, name));
                }
            }

            var yearToDate = Service.Create(new ReportRequest(ReportKind.IncomeStatement, $"{last.Year}-01", to));
            Assert.Equal(Amount(yearToDate, "本期淨利（淨損）"), Amount(sheet, "本期損益"));
            var journal = Service.Create(new ReportRequest(ReportKind.Journal, from, to));
            Assert.Equal(Sum(line => line.Date >= first && line.Date <= last, line => line.Debit), journal.Rows[^1].Cells[3].Amount);
            Assert.Equal(trial.Rows[^1].Cells[1].Amount, journal.Rows[^1].Cells[3].Amount);
        }

        Assert.Equal(before, _book.Dump());

        decimal Sum(Func<Line, bool> filter, Func<Line, decimal> value) => lines.Where(filter).Sum(value);
        decimal Balance(Func<Line, bool> filter) => Sum(filter, line => line.Debit - line.Credit);
    }

    /// <summary>比較欄要用自己的報表日計算，即使比較的期間跨年。</summary>
    [Theory]
    [InlineData("2027-02", "2027-04", "2026-11", "2027-01")]
    [InlineData("2027-01", "2027-03", "2026-10", "2026-12")]
    public void 資產負債表的比較欄等於當時的資產負債表(string from, string to, string previousFrom, string previousTo)
    {
        PostRandom(new Random(7), 60);

        var sheet = Service.Create(new ReportRequest(ReportKind.BalanceSheet, from, to, ReportComparison.PreviousPeriod));
        var before = Service.Create(new ReportRequest(ReportKind.BalanceSheet, previousTo, previousTo));

        Assert.True(string.CompareOrdinal(previousFrom, previousTo) < 0);
        foreach (var row in before.Rows.Where(row => row.Cells[^1].Amount is not null && row.Cells[1].Amount != 0))
        {
            Assert.Equal(row.Cells[1].Amount, Amount(sheet, row.Cells[0].Text, 2));
        }
    }

    [Fact]
    public void 關帳後的報表不受之後的傳票影響()
    {
        PostSample();
        for (var month = new AccountingMonth(2026, 1); month <= new AccountingMonth(2027, 2); month = month.Next())
        {
            _workspace.Periods.Close(month.ToString());
        }

        var requests = Enum.GetValues<ReportKind>().SelectMany(kind => new[] { new ReportRequest(kind, "2026-01", "2026-12"), new ReportRequest(kind, "2027-01", "2027-02") }).ToList();
        var before = requests.Select(Snapshot).ToList();

        _book.Clock.Now = new TestClock("2028-02-10 09:00").Now;
        Post("2027-03-20", "6113", "1113", 999);
        var closed = _workspace.Vouchers.List("2027-02").Single();
        _workspace.Vouchers.Reverse(closed.Id, new DateOnly(2027, 11, 20));

        Assert.Equal(before, requests.Select(Snapshot));

        string Snapshot(ReportRequest request)
        {
            var report = Service.Create(request);
            return string.Join('\n', [report.Title, report.PeriodText, report.Imbalance ?? "", .. Lines(report), .. report.Notes]);
        }
    }

    // 期間與說明

    [Fact]
    public void 期間的快速選項()
    {
        Assert.Equal(
            [
                new ReportPreset("今年", "2027-01", "2027-11", ReportComparison.LastYear), new ReportPreset("去年", "2026-01", "2026-12", ReportComparison.LastYear),
                new ReportPreset("本月", "2027-11", "2027-11", ReportComparison.PreviousPeriod), new ReportPreset("上月", "2027-10", "2027-10", ReportComparison.PreviousPeriod),
                new ReportPreset("這一期營業稅", "2027-11", "2027-11", ReportComparison.PreviousPeriod),
            ],
            Service.Presets());
        Assert.Equal(("2026-01", "2027-11", 23), (Service.Months()[0], Service.Months()[^1], Service.Months().Count));

        _book.Clock.Now = new TestClock("2026-01-20 09:00").Now;
        Assert.Equal(["今年", "本月", "這一期營業稅"], Service.Presets().Select(preset => preset.Name));
        Assert.All(Service.Presets(), preset => Assert.Equal(("2026-01", "2026-01"), (preset.From, preset.To)));
    }

    [Theory]
    [InlineData("2027-05", "2027-04", "不能早於")]
    [InlineData("2026-12", "2027-01", "同一年")]
    public void 期間不正確時說明原因(string from, string to, string message) =>
        Assert.Contains(message, Assert.Throws<UserErrorException>(() => Service.Create(new ReportRequest(ReportKind.Journal, from, to))).Message);

    [Fact]
    public void 說明草稿與還沒關帳()
    {
        PostSample();
        _book.Ledger.Vouchers.CreateDraft(_book.Income("2027-03-10", 500));

        Assert.Contains("還有 1 張草稿沒有計入", Service.Create(new ReportRequest(ReportKind.Journal, "2027-03", "2027-03")).Notes[0]);
        Assert.DoesNotContain(Service.Create(new ReportRequest(ReportKind.Journal, "2027-02", "2027-02")).Notes, note => note.Contains("草稿", StringComparison.Ordinal));

        // 有期初或期末餘額的報表是累計的，之前的草稿也要說明
        foreach (var kind in Enum.GetValues<ReportKind>())
        {
            var isCumulative = kind is ReportKind.BalanceSheet or ReportKind.TrialBalance or ReportKind.GeneralLedger;
            Assert.Equal(isCumulative, Service.Create(new ReportRequest(kind, "2027-11", "2027-11")).Notes.Any(note => note.Contains("還有 1 張草稿沒有計入", StringComparison.Ordinal)));
        }

        Assert.Contains(Service.Create(new ReportRequest(ReportKind.IncomeStatement, "2026-01", "2026-12")).Notes, note => note.Contains("早於帳務開始日 2026-01-15", StringComparison.Ordinal));
    }

    [Fact]
    public void 沒有傳票的期間是空的報表()
    {
        foreach (var kind in Enum.GetValues<ReportKind>())
        {
            var report = Service.Create(new ReportRequest(kind, "2027-05", "2027-05"));
            Assert.Null(report.Imbalance);
            Assert.All(report.Rows, row => Assert.Equal(report.Columns.Count, row.Cells.Count));
        }
    }

    // 摘要

    [Fact]
    public void 待辦頁的概況()
    {
        _book.Clock.Now = new TestClock("2026-02-20 09:00").Now;
        _workspace.Company.Update(_workspace.Company.Find()! with { BusinessTaxId = Documents.Company });
        Post("2026-01-20", "1113", "4121", 10_000);
        Post("2026-02-10", "6113", "1113", 3_000);
        _workspace.Documents.Save(null, new DocumentInput
        {
            Type = "35", Number = "AB12345678", IssuedOn = new DateOnly(2026, 2, 15), Amount = 20_000, Tax = 1_000, CounterpartTaxId = Documents.Other,
            AccountId = Id("4121"), SettlementAccountId = Id("1113"),
        });

        var summary = Service.Summary();

        // 還沒過帳的憑證只計入預估營業稅
        Assert.Equal(("2026 年 1–2 月", 10_000m, 3_000m, 107_000m), (summary.PeriodName, summary.Income, summary.Expense, summary.BankBalance));
        Assert.Equal(("預估應繳營業稅", 1_000m), (summary.VatName, summary.Vat));
        Assert.Equal(7_000m, Service.Create(summary.Profit).Rows[^1].Cells[1].Amount);
        Assert.Equal(107_000m, Service.Create(summary.Bank).Rows[^1].Cells[5].Amount);
    }

    /// <summary>規格 SC-004。</summary>
    [Fact]
    public void 一萬筆分錄在一秒內完成()
    {
        PostMany(5_000);
        Service.Create(new ReportRequest(ReportKind.Journal, "2026-01", "2026-01"));
        var stopwatch = Stopwatch.StartNew();

        foreach (var kind in Enum.GetValues<ReportKind>())
        {
            stopwatch.Restart();
            var report = Service.Create(new ReportRequest(kind, "2026-01", "2026-12"));
            Assert.True(stopwatch.ElapsedMilliseconds < 1_000, $"{kind} 花了 {stopwatch.ElapsedMilliseconds} 毫秒");
            Assert.True(kind is not (ReportKind.Journal or ReportKind.GeneralLedger) || report.Rows.Count > 10_000);
        }
    }

    private sealed record Line(DateOnly Date, Ulid Account, decimal Debit, decimal Credit);

    /// <summary>2026 年淨利 38,000；2027 年淨損 4,489.5。</summary>
    private void PostSample()
    {
        Post("2026-02-05", "6112", "1113", 12_000, "房租");
        Post("2026-03-05", "1113", "4121", 50_000, "專案收入");
        Post("2026-04-05", "1431", "1113", 60_000, "筆記型電腦");
        Post("2026-05-05", "2393", "1113", 10_000, "還給負責人");
        Post("2027-02-05", "6112", "1113", 24_000, "房租");
        Post("2027-03-05", "1113", "4121", 20_000, "專案收入");
        Post("2027-04-05", "4114", "1113", 500, "折讓");
        Post("2027-05-05", "1113", "7111", 10.5m, "利息");
    }

    private void Post(string date, string debit, string credit, decimal amount, string description = "測試") => _book.Ledger.Vouchers.Post(
        _book.Ledger.Vouchers.CreateDraft(new VoucherContent(
            VoucherKind.General, DateOnly.Parse(date, CultureInfo.InvariantCulture), description,
            [JournalLine.DebitOf(_book.Account(debit), amount), JournalLine.CreditOf(_book.Account(credit), amount)])));

    /// <returns>已過帳的每一筆分錄，包含開業資本額。</returns>
    private List<Line> PostRandom(Random random, int count)
    {
        var accounts = _book.Ledger.Accounts.List().Select(usage => usage.Account.Id).ToArray();
        for (var i = 0; i < count; i++)
        {
            var amounts = Enumerable.Range(0, random.Next(1, 4)).Select(_ => random.Next(1, 5_000_000) / 100m).ToList();
            var content = new VoucherContent(
                VoucherKind.General, new DateOnly(2026, 1, 15).AddDays(random.Next(0, 670)), $"第 {i} 張",
                [
                    .. amounts.Select(amount => JournalLine.DebitOf(accounts[random.Next(accounts.Length)], amount)),
                    JournalLine.CreditOf(accounts[random.Next(accounts.Length)], amounts.Sum()),
                ]);
            var id = _book.Ledger.Vouchers.CreateDraft(content);
            if (random.Next(10) > 0)
            {
                _book.Ledger.Vouchers.Post(id);
                if (random.Next(10) == 0)
                {
                    _book.Ledger.Vouchers.Reverse(id, new DateOnly(2027, 11, 19), "沖銷");
                }
            }
        }

        return
        [
            .. _book.Ledger.Vouchers.List().Where(voucher => voucher.Number is not null).Select(voucher => _book.Ledger.Vouchers.Get(voucher.Id))
                .SelectMany(voucher => voucher.Content.Lines.Select(line => new Line(voucher.Content.Date, line.AccountId, line.Debit, line.Credit))),
        ];
    }

    /// <summary>在一個交易內直接寫入，避免測試花太多時間。</summary>
    private void PostMany(int count)
    {
        using var connection = _book.OpenRaw();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO voucher (id, kind, voucher_date, description, status, created_at_utc) VALUES ($id, 'general', '2026-01-20', '大量資料', 'draft', '');
            INSERT INTO voucher_line (id, voucher_id, line_no, account_id, debit, credit, memo) VALUES ($line1, $id, 1, $debit, 100, 0, '');
            INSERT INTO voucher_line (id, voucher_id, line_no, account_id, debit, credit, memo) VALUES ($line2, $id, 2, $credit, 0, 100, '');
            UPDATE voucher SET status = 'posted', number_year = 2026, number_seq = $seq, posted_at_utc = '' WHERE id = $id;
            """;
        foreach (var name in new[] { "$id", "$line1", "$line2", "$debit", "$credit", "$seq" })
        {
            command.Parameters.AddWithValue(name, DBNull.Value);
        }

        command.Parameters["$debit"].Value = _book.Account("6113").ToByteArray();
        command.Parameters["$credit"].Value = _book.Account("1113").ToByteArray();
        for (var i = 0; i < count; i++)
        {
            foreach (var name in new[] { "$id", "$line1", "$line2" })
            {
                command.Parameters[name].Value = Ulid.NewUlid().ToByteArray();
            }

            command.Parameters["$seq"].Value = i + 2; // 第 1 號是開業資本額
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private static IEnumerable<string> Lines(Report report) => report.Rows.Select(row =>
        row.Style == ReportRowStyle.Heading && row.Cells[0].Text.Length > 0 && row.Cells.Skip(1).All(cell => cell.Text.Length == 0)
            ? row.Cells[0].Text : string.Join('|', row.Cells.Select(cell => cell.Text)));

    /// <summary>某一列的金額；沒有列出時是 0。</summary>
    private static decimal Amount(Report report, string name, int column = 1) =>
        report.Rows.SingleOrDefault(row => row.Cells[0].Text == name && row.Cells[column].Amount is not null)?.Cells[column].Amount ?? 0;

    private string Id(string code) => _book.Account(code).ToString();
}
