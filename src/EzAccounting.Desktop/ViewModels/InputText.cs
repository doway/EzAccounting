using System.Globalization;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

/// <summary>畫面文字與金額、日期的換算。</summary>
internal static class InputText
{
    /// <param name="field">欄位名稱，用在錯誤說明。</param>
    /// <returns>空白時為 0。</returns>
    public static decimal Amount(string? text, string field) =>
        string.IsNullOrWhiteSpace(text) ? 0
        : TryAmount(text, out var amount) ? amount
        : throw new UserErrorException($"{field}必須是數字。");

    public static bool TryAmount(string? text, out decimal amount) =>
        decimal.TryParse(text?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out amount);

    public static string Of(decimal amount) => amount.ToString("#,0.##", CultureInfo.InvariantCulture);

    /// <summary>分錄表中，沒有金額的一邊留白。</summary>
    public static string OrBlank(decimal amount) => amount == 0 ? "" : Of(amount);

    public static DateOnly? Date(DateTime? value) => value is { } date ? DateOnly.FromDateTime(date) : null;

    public static DateTime? Date(DateOnly? value) => value?.ToDateTime(TimeOnly.MinValue);
}
