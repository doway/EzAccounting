namespace EzAccounting.Core;

/// <summary>
/// 金額與資料庫整數的換算，全系統只有這一份。金額在程式內一律是 <see cref="decimal"/>，
/// 存入資料庫時換算成該幣別最小單位的整數（例如新臺幣 1.50 元存成 150）。
/// 無法精確換算時一律拒絕，不會捨入；需要捨入的地方必須由呼叫端先明確處理。
/// </summary>
public static class MinorUnits
{
    /// <exception cref="ArgumentException">小數位數超過該幣別的上限。</exception>
    /// <exception cref="OverflowException">超出 64 位元整數的範圍。</exception>
    public static long FromAmount(decimal amount, Currency currency)
    {
        ArgumentNullException.ThrowIfNull(currency);
        if (decimal.Round(amount, currency.DecimalPlaces) != amount)
        {
            throw new ArgumentException($"{currency.Code} 金額 {amount} 的小數超過 {currency.DecimalPlaces} 位。", nameof(amount));
        }

        return decimal.ToInt64(amount * UnitsPerMajor(currency));
    }

    public static decimal ToAmount(long minorUnits, Currency currency)
    {
        ArgumentNullException.ThrowIfNull(currency);
        return minorUnits / UnitsPerMajor(currency);
    }

    private static decimal UnitsPerMajor(Currency currency)
    {
        var units = 1m;
        for (var i = 0; i < currency.DecimalPlaces; i++)
        {
            units *= 10;
        }

        return units;
    }
}
