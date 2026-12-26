namespace EzAccounting.Core;

/// <summary>
/// 台灣的今天。記帳日期一律用台灣日期，不可用電腦的時區或 UTC 判斷，
/// 否則使用者出國或在清晨記帳時會算錯日期與期間。
/// </summary>
public static class TaiwanDate
{
    // 台灣自 1980 年起沒有日光節約時間，固定為 UTC+8
    private static readonly TimeSpan Offset = TimeSpan.FromHours(8);

    public static DateOnly Today(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        return Of(timeProvider.GetUtcNow());
    }

    public static DateOnly Of(DateTimeOffset time) => DateOnly.FromDateTime(time.ToOffset(Offset).DateTime);
}
