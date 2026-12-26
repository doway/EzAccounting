namespace EzAccounting.Core;

/// <summary>匯率與資料庫整數的換算，全系統只有這一份。匯率乘以一億後以整數存放（小數 8 位）。</summary>
public static class ExchangeRate
{
    private const decimal Scale = 100_000_000m;

    private const decimal MaxInput = 1_000_000m;

    /// <summary>使用者輸入的匯率是否合理。上限比可以存放的範圍小，超過一定是填錯，換算時也可能溢位。</summary>
    public static bool IsValid(decimal rate) => rate is > 0 and <= MaxInput && decimal.Round(rate, 8) == rate;

    public static long ToStored(decimal rate)
    {
        var scaled = rate * Scale;
        return rate > 0 && decimal.Truncate(scaled) == scaled
            ? decimal.ToInt64(scaled)
            : throw new ArgumentOutOfRangeException(nameof(rate), rate, "匯率必須大於 0，且最多 8 位小數。");
    }

    public static decimal FromStored(long stored) => stored / Scale;
}
