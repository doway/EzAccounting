using EzAccounting.Core;
using EzAccounting.Data;

namespace EzAccounting.Application;

/// <param name="Month">例如 2026-01。</param>
/// <param name="CanClose">是下一個可以關帳的月份；仍可能因為有草稿而被拒絕。</param>
public sealed record PeriodItem(string Month, bool IsClosed, int DraftCount, int PostedCount, bool CanClose)
{
    public string StatusName => IsClosed ? "已關帳" : "開放";
}

public sealed class PeriodService
{
    private readonly Ledger _ledger;
    private readonly TimeProvider _timeProvider;

    internal PeriodService(Ledger ledger, TimeProvider timeProvider)
    {
        _ledger = ledger;
        _timeProvider = timeProvider;
    }

    /// <summary>由新到舊。</summary>
    public IReadOnlyList<PeriodItem> List() => UserErrorException.Translate(() =>
    {
        var today = TaiwanDate.Today(_timeProvider);
        var periods = _ledger.Periods.List();
        var next = periods.FirstOrDefault(period => !period.IsClosed)?.Month;
        return periods.Reverse().Select(period => new PeriodItem(
            period.Month.ToString(), period.IsClosed, period.DraftCount, period.PostedCount,
            period.Month == next && period.Month.LastDay < today)).ToList();
    });

    /// <summary>備份後關帳，無法復原。</summary>
    /// <returns>關帳前的備份檔。</returns>
    public string Close(string month) => UserErrorException.Translate(() => _ledger.Periods.Close(AccountingMonth.Parse(month)));
}
