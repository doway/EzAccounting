using System.Text;
using EzAccounting.Application;
using EzAccounting.Core;
using static EzAccounting.Tests.Application.PayPalSample;

namespace EzAccounting.Tests.Application;

public sealed class PayPalFileTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 5, 9, 0, 0, TimeSpan.FromHours(8));

    private static PayPalFile Parse(byte[] content, PayPalDateOrder? order = null, string? timeZone = null) =>
        PayPalFile.Parse(content, new PayPalFileOptions(order, timeZone), Now);

    private static PayPalRow One(params (string Name, string Value)[] changes) =>
        Assert.Single(Parse(Build(Row("T1", "09/20/2026", "100.00", changes))).Rows);

    private static string Error(byte[] content) => Assert.Throws<UserErrorException>(() => Parse(content)).Message;

    [Fact]
    public void 範例檔的每一列()
    {
        var rows = Parse(File.ReadAllBytes(FilePath)).Rows;

        Assert.Equal(
            [
                (2, PayPalRowStatus.Importable, PayPalKind.Receipt), (3, PayPalRowStatus.Importable, PayPalKind.Conversion),
                (4, PayPalRowStatus.Importable, PayPalKind.Conversion), (5, PayPalRowStatus.Importable, PayPalKind.Other),
                (6, PayPalRowStatus.Importable, PayPalKind.Hold), (7, PayPalRowStatus.Importable, PayPalKind.Withdrawal),
                (8, PayPalRowStatus.Skipped, null), (9, PayPalRowStatus.Skipped, null),
            ],
            rows.Select(row => (row.LineNumber, row.Status, row.Transaction?.Kind)));
        var first = rows[0].Transaction!;
        Assert.Equal(("Example Studio, Inc.", 1_000m, -44.30m, 955.70m, 955.70m, "INV-001"), (first.CounterpartName, first.Gross, first.Fee, first.Net, first.Balance, first.InvoiceNumber));

        // 9/14 20:00 PDT 是台灣的 9/15
        Assert.Equal(new DateOnly(2026, 9, 15), rows[1].Transaction!.OccurredOn);
        Assert.Contains("Pending", rows[6].Message);
        Assert.Contains("Memo", rows[7].Message);
    }

    // 檔案格式

    [Theory]
    [InlineData(',')]
    [InlineData('\t')]
    [InlineData(';')]
    public void 分隔字元與欄位順序不影響結果(char delimiter)
    {
        var row = Row("T1", "09/20/2026", "1,234.50", ("Net", "1,234.50"), ("Name", "a\"b\r\nc;d,e\tf"));

        var parsed = Assert.Single(Parse(Build(delimiter, HeaderWith("Subject").Reverse(), row)).Rows).Transaction!;

        Assert.Equal((1_234.50m, "a\"b\r\nc;d,e\tf"), (parsed.Gross, parsed.CounterpartName));
    }

    [Fact]
    public void 缺少欄位時列出名稱()
    {
        var message = Error(Build(',', HeaderWithout("Fee", "Reference Txn ID"), Row("T1", "09/20/2026", "1.00")));

        Assert.Contains("Fee、Reference Txn ID", message);
        Assert.Contains("Customize report fields", message);
    }

    [Theory]
    [InlineData("日期,時間,時區,名稱\r\n2026/9/1,1:00,PDT,a\r\n")]
    [InlineData("")]
    [InlineData("不是表格")]
    public void 不是英文版明細時說明怎麼重新下載(string text) => Assert.Contains("切換成英文", Error(Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void 其他編碼與不完整的檔案()
    {
        Assert.Contains("UTF-8", Error([0xA4, 0xA4, 0xA4, 0xE5]));
        Assert.Contains("雙引號沒有結束", Error([.. Build(Row("T1", "09/20/2026", "1.00")), .. "\"abc"u8]));
    }

    // 日期與時區

    [Theory]
    [InlineData("09/20/2026")]
    [InlineData("20/09/2026")]
    [InlineData("20.09.2026")]
    [InlineData("2026-09-20")]
    public void 能由內容判斷日期順序(string date) =>
        Assert.Equal(new DateOnly(2026, 9, 20), Assert.Single(Parse(Build(Row("T1", date, "1.00"))).Rows).Transaction!.OccurredOn);

    [Fact]
    public void 日期順序不明時要選擇()
    {
        var content = Build(Row("T1", "03/05/2026", "1.00"));

        Assert.True(Parse(content).NeedsDateOrder);
        Assert.Empty(Parse(content).Rows);
        Assert.Equal(new DateOnly(2026, 3, 5), Parse(content, PayPalDateOrder.MonthFirst).Rows[0].Transaction!.OccurredOn);
        Assert.Equal(new DateOnly(2026, 5, 3), Parse(content, PayPalDateOrder.DayFirst).Rows[0].Transaction!.OccurredOn);

        // 檔案能判斷時，不使用選擇的結果
        Assert.Equal(
            new DateOnly(2026, 9, 20), Parse(Build(Row("T1", "09/20/2026", "1.00")), PayPalDateOrder.DayFirst).Rows[0].Transaction!.OccurredOn);
    }

    [Fact]
    public void 日期順序混在一起時拒絕() =>
        Assert.Contains("順序不一致", Error(Build(Row("T1", "09/20/2026", "1.00"), Row("T2", "20/09/2026", "1.00"))));

    [Theory]
    [InlineData("PST", "2026-09-21 01:00")]
    [InlineData("PDT", "2026-09-21 00:00")]
    [InlineData("GMT", "2026-09-20 17:00")]
    [InlineData("GMT+08:00", "2026-09-20 09:00")]
    [InlineData("UTC-3", "2026-09-20 20:00")]
    [InlineData("America/New_York", "2026-09-20 21:00")]
    [InlineData("Asia/Taipei", "2026-09-20 09:00")]
    public void 換算成台灣時間(string zone, string expected) =>
        Assert.Equal(expected, One(("TimeZone", zone)).Transaction!.OccurredAt.ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd HH:mm"));

    [Theory]
    [InlineData("CST")]
    [InlineData("")]
    [InlineData("Mars/Base")]
    [InlineData("GMT+99")]
    public void 不認得的時區要選擇(string zone)
    {
        var content = Build(Row("T1", "09/20/2026", "1.00", ("TimeZone", zone)));

        Assert.Equal([zone], Parse(content).UnknownTimeZones);
        Assert.Equal(new DateOnly(2026, 9, 20), Parse(content, timeZone: "Asia/Taipei").Rows[0].Transaction!.OccurredOn);
    }

    [Theory]
    [InlineData("1:05:00 PM")]
    [InlineData("13:05")]
    public void 十二與二十四小時制(string time) => Assert.Equal(5, One(("Time", time)).Transaction!.OccurredAt.Hour);

    // 金額

    [Fact]
    public void 整份檔案決定小數點()
    {
        var rows = Parse(Build(
            Row("T1", "09/20/2026", "1.234,50", ("Fee", "-34,50"), ("Net", "1.200,00")), Row("T2", "09/20/2026", "5", ("Currency", "JPY"), ("Fee", "0,00"), ("Net", "5,00")))).Rows;

        Assert.Equal([1_234.50m, 5m], rows.Select(row => row.Transaction!.Gross));
        Assert.Contains("金額看不懂", Error(Build(Row("T1", "09/20/2026", "1,234.50"), Row("T2", "09/20/2026", "1.234,50"))));
        Assert.Contains("金額看不懂", Error(Build(Row("T1", "09/20/2026", "$5"))));
    }

    [Theory]
    [InlineData("Net", "99.00", "淨額")]
    [InlineData("Balance Impact", "Debit", "正負")]
    [InlineData("Currency", "ZZZ", "還不支援的幣別")]
    [InlineData("Transaction ID", "", "交易編號")]
    [InlineData("Date", "13/45/2026", "看不懂")]
    [InlineData("Time", "noon", "看不懂")]
    [InlineData("Status", "Frozen", "不認得的狀態")]
    [InlineData("Status", "", "不認得的狀態")]
    public void 有問題的列要說明(string column, string value, string expected)
    {
        var row = One((column, value));

        Assert.Equal((PayPalRowStatus.Problem, (PayPalTransaction?)null), (row.Status, row.Transaction));
        Assert.Contains(expected, row.Message);
    }

    [Fact]
    public void 未來的日期與只有手續費的列()
    {
        Assert.Contains("晚於今天", One(("Date", "12/25/2026")).Message);
        Assert.Contains("還不支援", One(("Gross", "0.00"), ("Fee", "-1.00"), ("Net", "-1.00"), ("Balance Impact", "Debit")).Message);
        Assert.Equal(PayPalRowStatus.Skipped, One(("Gross", "0.00"), ("Net", "0.00")).Status);
    }

    [Fact]
    public void 檔案裡重複的交易不匯入第二筆()
    {
        var rows = Parse(Build(
            Row("T1", "09/20/2026", "5.00"), Row("T1", "09/20/2026", "5.00"), Row("T1", "09/20/2026", "-5.00"), Row("T1", "09/20/2026", "5.00", ("Currency", "EUR")))).Rows;

        Assert.Equal(
            [PayPalRowStatus.Importable, PayPalRowStatus.Problem, PayPalRowStatus.Importable, PayPalRowStatus.Importable], rows.Select(row => row.Status));
    }

    // 狀態與分類

    [Theory]
    [InlineData("Completed", PayPalRowStatus.Importable)]
    [InlineData("Refunded", PayPalRowStatus.Importable)]
    [InlineData("Partially Refunded", PayPalRowStatus.Importable)]
    [InlineData("Reversed", PayPalRowStatus.Importable)]
    [InlineData("Pending", PayPalRowStatus.Skipped)]
    [InlineData("Unverified", PayPalRowStatus.Skipped)]
    [InlineData("Denied", PayPalRowStatus.Skipped)]
    [InlineData("Canceled", PayPalRowStatus.Skipped)]
    public void 官方文件列出的狀態(string status, object expected)
    {
        var row = One(("Status", status));

        Assert.Equal(expected, row.Status);
        Assert.Equal(status == "Completed", row.Message.Length == 0);
    }

    [Theory]
    [InlineData("General Payment", "10.00", PayPalKind.Receipt)]
    [InlineData("Express Checkout Payment", "10.00", PayPalKind.Receipt)]
    [InlineData("Website Payment", "10.00", PayPalKind.Receipt)]
    [InlineData("Subscription Payment", "-10.00", PayPalKind.Other)]
    [InlineData("Payment Refund", "-10.00", PayPalKind.Other)]
    [InlineData("Payment Reversal", "-10.00", PayPalKind.Other)]
    [InlineData("Payment Fee", "-10.00", PayPalKind.Other)]
    [InlineData("Chargeback", "-10.00", PayPalKind.Other)]
    [InlineData("General Currency Conversion", "10.00", PayPalKind.Conversion)]
    [InlineData("General Withdrawal", "-10.00", PayPalKind.Withdrawal)]
    [InlineData("Reversal of ACH Withdrawal Transaction", "10.00", PayPalKind.Other)]
    [InlineData("Bank Deposit to PP Account", "10.00", PayPalKind.Other)]
    [InlineData("Account Hold for Open Authorization", "-10.00", PayPalKind.Hold)]
    [InlineData("Reversal of General Account Hold", "10.00", PayPalKind.Hold)]
    [InlineData("Payment Review Hold", "-10.00", PayPalKind.Hold)]
    [InlineData("Payment Release", "10.00", PayPalKind.Hold)]
    [InlineData("Something New", "10.00", PayPalKind.Unknown)]
    [InlineData("", "10.00", PayPalKind.Unknown)]
    public void 依類型文字分類(string type, string gross, PayPalKind expected)
    {
        var row = Assert.Single(Parse(Build(Row("T1", "09/20/2026", gross, ("Type", type)))).Rows);

        Assert.Equal(expected, row.Transaction!.Kind);
    }

    [Theory]
    [InlineData("T0006", "10.00", PayPalKind.Receipt)]
    [InlineData("T0006", "-10.00", PayPalKind.Other)]
    [InlineData("T0201", "-10.00", PayPalKind.Conversion)]
    [InlineData("T0403", "-10.00", PayPalKind.Withdrawal)]
    [InlineData("T0400", "10.00", PayPalKind.Other)]
    [InlineData("T1107", "-10.00", PayPalKind.Other)]
    [InlineData("T1105", "10.00", PayPalKind.Hold)]
    [InlineData("T1501", "-10.00", PayPalKind.Hold)]
    [InlineData("T2106", "10.00", PayPalKind.Hold)]
    [InlineData("T2110", "10.00", PayPalKind.Other)]
    [InlineData("T9900", "10.00", PayPalKind.Unknown)]
    public void 有代碼時以代碼為準(string code, string gross, PayPalKind expected)
    {
        var file = Parse(Build(
            ',', HeaderWith("Transaction Event Code"), Row("T1", "09/20/2026", gross, ("Type", "General Withdrawal"), ("Transaction Event Code", code))));

        Assert.True(file.HasEventCodes);
        Assert.Equal((expected, code), (file.Rows[0].Transaction!.Kind, file.Rows[0].Transaction!.EventCode));
    }
}
