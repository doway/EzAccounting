namespace EzAccounting.Core;

/// <summary>支援的幣別與小數位數（依 ISO 4217）。新增幣別時只改這裡。</summary>
public sealed record Currency
{
    public static readonly Currency Twd = new("TWD", 2);
    public static readonly Currency Usd = new("USD", 2);
    public static readonly Currency Eur = new("EUR", 2);
    public static readonly Currency Jpy = new("JPY", 0);

    /// <summary>常用的在前，其餘是 PayPal 可能出現的幣別，依代碼排列。</summary>
    public static readonly IReadOnlyList<Currency> All =
    [
        Twd, Usd, Eur, Jpy,
        .. new[]
        {
            "AUD", "BRL", "CAD", "CHF", "CNY", "CZK", "DKK", "GBP", "HKD", "HUF", "ILS", "MXN", "MYR", "NOK", "NZD", "PHP", "PLN", "SEK", "SGD", "THB",
        }.Select(code => new Currency(code, 2)),
    ];

    private Currency(string code, int decimalPlaces)
    {
        Code = code;
        DecimalPlaces = decimalPlaces;
    }

    public string Code { get; }

    public int DecimalPlaces { get; }

    public static Currency FromCode(string code) =>
        All.FirstOrDefault(currency => currency.Code == code)
        ?? throw new ArgumentException($"不支援的幣別：{code}", nameof(code));
}
