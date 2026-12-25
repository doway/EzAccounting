namespace EzAccounting.Core;

/// <summary>匯率與資料庫整數的換算，全系統只有這一份。匯率乘以一億後以整數存放（小數 8 位）。</summary>
public static class ExchangeRate
{
    private const decimal Scale = 100_000_000m;

    public static long ToStored(decimal rate)
    {
        var scaled = rate * Scale;
        return rate > 0 && decimal.Truncate(scaled) == scaled
            ? decimal.ToInt64(scaled)
            : throw new ArgumentOutOfRangeException(nameof(rate), rate, "匯率必須大於 0，且最多 8 位小數。");
    }

    public static decimal FromStored(long stored) => stored / Scale;
}
