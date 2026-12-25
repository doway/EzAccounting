using System.Globalization;
using EzAccounting.Core;

namespace EzAccounting.Tax;

/// <summary>營業稅的申報期別。每兩個月一期，以迄月代表（營業稅法第 35 條）。</summary>
public static class FilingPeriods
{
    /// <summary>進項稅額憑證的扣抵期限（營業稅法施行細則第 29 條）。</summary>
    private const int DeductionYears = 10;

    /// <summary>某個月所屬的期別。</summary>
    public static AccountingMonth Of(AccountingMonth month) => month.Month % 2 == 0 ? month : month.Next();

    public static AccountingMonth NextOf(AccountingMonth period) => period.AddMonths(2);

    public static string Name(AccountingMonth period) =>
        string.Create(CultureInfo.InvariantCulture, $"{period.Year} 年 {period.Month - 1}–{period.Month} 月");

    /// <summary>
    /// 最晚可以申報的期別：進項發票為 10 年內；進貨折讓須在發生當期（營業稅法第 15 條）；
    /// 銷貨折讓可延至次期（財政部 81/08/27 台財稅第 810836121 號函）；銷項發票只能在當期。
    /// </summary>
    public static AccountingMonth Latest(DocumentType type, AccountingMonth month) => type switch
    {
        { IsPurchase: true, IsAllowance: false, IsInMediaFile: true } => Of(month.AddMonths(12 * DeductionYears)),
        { IsPurchase: false, IsAllowance: true } => NextOf(Of(month)),
        _ => Of(month),
    };

    public static bool IsAllowed(DocumentType type, AccountingMonth month, AccountingMonth period) =>
        Of(period) == period && period >= Of(month) && period <= Latest(type, month);

    /// <summary>可以選的期別，由早到晚，不超過 <paramref name="through"/>（至少包含自己的期別）。</summary>
    public static IReadOnlyList<AccountingMonth> Choices(DocumentType type, AccountingMonth month, AccountingMonth through)
    {
        var periods = new List<AccountingMonth> { Of(month) };
        while (NextOf(periods[^1]) is var next && next <= Latest(type, month) && next <= through)
        {
            periods.Add(next);
        }

        return periods;
    }
}
