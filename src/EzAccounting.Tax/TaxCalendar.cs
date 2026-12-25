using System.Globalization;
using EzAccounting.Core;

namespace EzAccounting.Tax;

public enum TaxTask
{
    /// <summary>營業稅。</summary>
    Vat,

    /// <summary>設立後首次申報主要股東資訊。</summary>
    ShareholderFirst,

    /// <summary>主要股東資訊的年度申報。</summary>
    Shareholder,

    /// <summary>各類所得扣繳憑單。</summary>
    Withholding,

    /// <summary>營利事業所得稅結算申報。</summary>
    IncomeTax,

    /// <summary>營利事業所得稅暫繳。</summary>
    ProvisionalTax,
}

/// <param name="Period">營業稅為期別的最後一個月（2026-10），其餘為申報的年度（2026）。</param>
/// <param name="DueOn">法定期限。</param>
public sealed record TaxDeadline(TaxTask Task, string Period, DateOnly DueOn)
{
    /// <summary>遇週末順延到下週一（行政程序法第 48 條）。國定假日每年公告，這裡不判斷。</summary>
    public DateOnly ExtendedDueOn => DueOn.DayOfWeek switch
    {
        DayOfWeek.Saturday => DueOn.AddDays(2),
        DayOfWeek.Sunday => DueOn.AddDays(1),
        _ => DueOn,
    };
}

/// <summary>一人公司每年的申報期限。條文出處見 specs/005-filing-guide/research.md。</summary>
public static class TaxCalendar
{
    /// <summary>主要股東資訊申報的施行日。</summary>
    private static readonly DateOnly ShareholderRuleStart = new(2018, 11, 1);

    /// <summary>次期開始 15 日內（營業稅法第 35 條）。</summary>
    public static DateOnly VatDueOn(AccountingMonth period) => period.Next().FirstDay.AddDays(14);

    /// <summary>期限在帳務開始日到 <paramref name="through"/> 之間的工作，依期限排列。</summary>
    /// <param name="establishedOn">設立日期；不知道時以帳務開始日代替。</param>
    public static IReadOnlyList<TaxDeadline> List(DateOnly openedOn, DateOnly? establishedOn, DateOnly through)
    {
        var start = establishedOn is { } established && established < openedOn ? established : openedOn;
        var deadlines = new List<TaxDeadline>();
        for (var period = FilingPeriods.Of(AccountingMonth.Of(openedOn)); VatDueOn(period) <= through; period = FilingPeriods.NextOf(period))
        {
            deadlines.Add(new TaxDeadline(TaxTask.Vat, period.ToString(), VatDueOn(period)));
        }

        if (establishedOn is { } day && day >= ShareholderRuleStart)
        {
            deadlines.Add(new TaxDeadline(TaxTask.ShareholderFirst, Year(day.Year), day.AddDays(15)));
        }

        // 每年申報的都是上一年度，所以從成立的次年開始
        for (var year = start.Year + 1; year <= through.Year; year++)
        {
            deadlines.Add(new TaxDeadline(TaxTask.Withholding, Year(year - 1), new DateOnly(year, 1, 31)));
            deadlines.Add(new TaxDeadline(TaxTask.Shareholder, Year(year - 1), new DateOnly(year, 3, 31)));
            deadlines.Add(new TaxDeadline(TaxTask.IncomeTax, Year(year - 1), new DateOnly(year, 5, 31)));
            deadlines.Add(new TaxDeadline(TaxTask.ProvisionalTax, Year(year), new DateOnly(year, 9, 30)));
        }

        return [.. deadlines.Where(deadline => deadline.DueOn >= openedOn && deadline.DueOn <= through).OrderBy(deadline => deadline.DueOn).ThenBy(deadline => deadline.Task)];
    }

    private static string Year(int year) => year.ToString(CultureInfo.InvariantCulture);
}
