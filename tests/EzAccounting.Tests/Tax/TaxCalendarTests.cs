using EzAccounting.Core;
using EzAccounting.Tax;

namespace EzAccounting.Tests.Tax;

public sealed class TaxCalendarTests
{
    /// <summary>規格 SC-001：成立滿一年的公司，一整年的期限。</summary>
    [Fact]
    public void 全年的期限()
    {
        var deadlines = TaxCalendar.List(new DateOnly(2026, 1, 1), null, new DateOnly(2027, 12, 31)).Where(item => item.DueOn.Year == 2027);

        Assert.Equal(
            [
                (TaxTask.Vat, "2026-12", "2027-01-15"), (TaxTask.Withholding, "2026", "2027-01-31"), (TaxTask.Vat, "2027-02", "2027-03-15"),
                (TaxTask.Shareholder, "2026", "2027-03-31"), (TaxTask.Vat, "2027-04", "2027-05-15"), (TaxTask.IncomeTax, "2026", "2027-05-31"),
                (TaxTask.Vat, "2027-06", "2027-07-15"), (TaxTask.Vat, "2027-08", "2027-09-15"), (TaxTask.ProvisionalTax, "2027", "2027-09-30"),
                (TaxTask.Vat, "2027-10", "2027-11-15"),
            ],
            deadlines.Select(item => (item.Task, item.Period, item.DueOn.ToString("yyyy-MM-dd"))));
    }

    [Fact]
    public void 成立當年只有營業稅與首次股東資訊()
    {
        var deadlines = TaxCalendar.List(new DateOnly(2026, 9, 10), new DateOnly(2026, 9, 10), new DateOnly(2026, 12, 31));

        Assert.Equal(
            [(TaxTask.ShareholderFirst, "2026", new DateOnly(2026, 9, 25)), (TaxTask.Vat, "2026-10", new DateOnly(2026, 11, 15))],
            deadlines.Select(item => (item.Task, item.Period, item.DueOn)));
    }

    [Fact]
    public void 帳務開始之前就到期的不列出()
    {
        // 2020 年成立，2026-04-20 才開始使用
        var deadlines = TaxCalendar.List(new DateOnly(2026, 4, 20), new DateOnly(2020, 5, 5), new DateOnly(2026, 6, 30));

        Assert.Equal([(TaxTask.Vat, "2026-04"), (TaxTask.IncomeTax, "2025")], deadlines.Select(item => (item.Task, item.Period)));
    }

    [Theory]
    [InlineData("2026-10", "2026-11-15", "2026-11-16")] // 週日
    [InlineData("2027-04", "2027-05-15", "2027-05-17")] // 週六
    [InlineData("2026-08", "2026-09-15", "2026-09-15")]
    public void 遇週末順延到下週一(string period, string due, string extended)
    {
        var deadline = new TaxDeadline(TaxTask.Vat, period, TaxCalendar.VatDueOn(AccountingMonth.Parse(period)));

        Assert.Equal((DateOnly.Parse(due), DateOnly.Parse(extended)), (deadline.DueOn, deadline.ExtendedDueOn));
    }
}
