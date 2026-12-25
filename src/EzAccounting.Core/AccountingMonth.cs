using System.Globalization;

namespace EzAccounting.Core;

/// <summary>會計期間，以月為單位。</summary>
public readonly record struct AccountingMonth(int Year, int Month) : IComparable<AccountingMonth>
{
    public DateOnly FirstDay => new(Year, Month, 1);

    public DateOnly LastDay => FirstDay.AddMonths(1).AddDays(-1);

    public static AccountingMonth Of(DateOnly date) => new(date.Year, date.Month);

    public static AccountingMonth Parse(string text) => Of(DateOnly.ParseExact(text + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture));

    public AccountingMonth Next() => AddMonths(1);

    public AccountingMonth AddMonths(int months) => Of(FirstDay.AddMonths(months));

    public int CompareTo(AccountingMonth other) => FirstDay.CompareTo(other.FirstDay);

    public static bool operator <(AccountingMonth left, AccountingMonth right) => left.CompareTo(right) < 0;

    public static bool operator >(AccountingMonth left, AccountingMonth right) => left.CompareTo(right) > 0;

    public static bool operator <=(AccountingMonth left, AccountingMonth right) => left.CompareTo(right) <= 0;

    public static bool operator >=(AccountingMonth left, AccountingMonth right) => left.CompareTo(right) >= 0;

    public override string ToString() => FirstDay.ToString("yyyy-MM", CultureInfo.InvariantCulture);
}
