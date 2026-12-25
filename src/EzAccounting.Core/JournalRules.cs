namespace EzAccounting.Core;

/// <summary>分錄的規則。資料庫的觸發器會再檢查一次，這裡是為了提早給出明確的原因。</summary>
public static class JournalRules
{
    /// <summary>草稿也必須符合的規則：每筆只有一邊大於 0，且新臺幣最多到分。</summary>
    public static void EnsureLinesValid(IReadOnlyList<JournalLine> lines)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var valid = line.Debit >= 0 && line.Credit >= 0 && (line.Debit == 0) != (line.Credit == 0)
                && IsStorable(line.Debit) && IsStorable(line.Credit);
            if (!valid)
            {
                throw new AccountingException(AccountingError.LineAmountInvalid, $"{i + 1}");
            }
        }
    }

    /// <summary>過帳前的規則：至少兩筆，且借貸相等。</summary>
    public static void EnsureCanPost(IReadOnlyList<JournalLine> lines)
    {
        EnsureLinesValid(lines);
        if (lines.Count < 2)
        {
            throw new AccountingException(AccountingError.VoucherTooFewLines);
        }

        var difference = lines.Sum(line => line.Debit) - lines.Sum(line => line.Credit);
        if (difference != 0)
        {
            throw new AccountingException(AccountingError.VoucherUnbalanced, Math.Abs(difference).ToString("#,0.##"));
        }
    }

    // 上限與資料表的 CHECK 相同（999,999,999,999,999 分）
    private static bool IsStorable(decimal amount) =>
        amount <= 9_999_999_999_999.99m && decimal.Round(amount, Currency.Twd.DecimalPlaces) == amount;
}
