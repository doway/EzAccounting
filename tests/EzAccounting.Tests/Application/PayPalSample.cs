using System.Text;

namespace EzAccounting.Tests.Application;

/// <summary>自製的 PayPal 明細，欄位依官方文件。不是真實帳戶的資料。</summary>
internal static class PayPalSample
{
    private static readonly string[] Header =
        ["Date", "Time", "TimeZone", "Name", "Type", "Status", "Currency", "Gross", "Fee", "Net", "Transaction ID", "Reference Txn ID", "Invoice Number", "Balance", "Balance Impact"];

    public static string FilePath =>
        Path.Combine(typeof(PayPalSample).Assembly.GetCustomAttributes(false).OfType<System.Reflection.AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "RepositoryRoot").Value!, "tests", "EzAccounting.Tests", "Application", "paypal-sample.csv");

    /// <summary>已完成的一列，欄位可以個別改變。</summary>
    public static Dictionary<string, string> Row(string code, string date, string gross, params (string Name, string Value)[] changes)
    {
        var row = new Dictionary<string, string>
        {
            ["Date"] = date, ["Time"] = "09:00:00", ["TimeZone"] = "GMT+08:00", ["Name"] = "Example Studio", ["Type"] = "General Payment", ["Status"] = "Completed",
            ["Currency"] = "USD", ["Gross"] = gross, ["Fee"] = "0.00", ["Net"] = gross, ["Transaction ID"] = code, ["Balance Impact"] = gross.StartsWith('-') ? "Debit" : "Credit",
        };
        foreach (var (name, value) in changes)
        {
            row[name] = value;
        }

        return row;
    }

    public static byte[] Build(params Dictionary<string, string>[] rows) => Build(',', Header, rows);

    public static byte[] Build(char delimiter, IEnumerable<string> header, params Dictionary<string, string>[] rows) => Encoding.UTF8.GetBytes(string.Concat(
        rows.Prepend(header.ToDictionary(name => name)).Select(row => string.Join(delimiter, header.Select(name => $"\"{row.GetValueOrDefault(name, "").Replace("\"", "\"\"", StringComparison.Ordinal)}\"")) + "\r\n")));

    public static string[] HeaderWith(params string[] more) => [.. Header, .. more];

    public static string[] HeaderWithout(params string[] names) => [.. Header.Except(names)];
}
