using System.Globalization;
using EzAccounting.Core;

namespace EzAccounting.Tax;

/// <summary>官方檔案使用的民國年月，五碼，例如 11510。</summary>
public static class RocMonth
{
    private const int Offset = 1911;

    public static string Format(AccountingMonth month) =>
        string.Create(CultureInfo.InvariantCulture, $"{month.Year - Offset:000}{month.Month:00}");

    public static AccountingMonth? TryParse(string text) =>
        text.Length == 5 && text.All(char.IsAsciiDigit)
        && int.Parse(text[..3], CultureInfo.InvariantCulture) is > 0 and var year
        && int.Parse(text[3..], CultureInfo.InvariantCulture) is >= 1 and <= 12 and var month
            ? new AccountingMonth(year + Offset, month)
            : null;
}
