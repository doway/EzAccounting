using System.Text.RegularExpressions;
using EzAccounting.Core;

namespace EzAccounting.Application;

/// <summary>
/// 由 PayPal 的交易代碼或類型文字判斷分類。代碼表見 developer.paypal.com/reports/reference/t-codes。
/// 檔案預設沒有代碼，這時依文字判斷；不認得時由使用者選擇，不猜測。
/// </summary>
internal static partial class PayPalTypes
{
    private static readonly HashSet<string> HoldCodes = ["T0505", "T1105", "T1110", "T1111"];
    private static readonly HashSet<string> WithdrawalCodes = ["T0105", "T0108", "T0109", "T0110", "T0502"];

    public static PayPalKind Classify(PayPalTransaction transaction)
    {
        var kind = transaction.EventCode.Length > 0 ? ByCode(transaction.EventCode) : ByName(transaction.TypeName);
        return kind switch
        {
            PayPalKind.Receipt when !transaction.IsInflow => PayPalKind.Other,

            // 退回的提領
            PayPalKind.Withdrawal when transaction.IsInflow => PayPalKind.Other,
            _ => kind,
        };
    }

    /// <summary>其他收支建議的對方科目；沒有把握時為 null。</summary>
    public static string? SuggestRole(PayPalTransaction transaction)
    {
        var name = transaction.TypeName.ToLowerInvariant();
        return Refund().IsMatch(name) || name.Contains("payment reversal", StringComparison.Ordinal) ? (transaction.IsInflow ? null : AccountRole.AccountsReceivable)
            : Fee().IsMatch(name) ? AccountRole.FeeExpense
            : (name.Contains("bank deposit", StringComparison.Ordinal) || name.Contains("withdrawal", StringComparison.Ordinal)) && transaction.IsInflow ? AccountRole.Bank
            : null;
    }

    private static PayPalKind ByCode(string code) => code.Length != 5 ? PayPalKind.Unknown : HoldCodes.Contains(code) ? PayPalKind.Hold
        : WithdrawalCodes.Contains(code) ? PayPalKind.Withdrawal
        : code[..3] switch
        {
            "T00" or "T30" => PayPalKind.Receipt,
            "T02" => PayPalKind.Conversion,
            "T04" or "T17" => PayPalKind.Withdrawal,
            "T13" or "T15" => PayPalKind.Hold,
            "T21" when code is not ("T2109" or "T2110") => PayPalKind.Hold,
            "T01" or "T03" or "T05" or "T06" or "T07" or "T08" or "T09" or "T10" or "T11" or "T12" or "T14" or "T16" or "T18" or "T19"
                or "T20" or "T21" or "T23" => PayPalKind.Other,
            _ => PayPalKind.Unknown,
        };

    // 順序很重要，例如「Payment refund」是退款而不是付款，「Reversal of general account hold」是保留款
    private static PayPalKind ByName(string type)
    {
        var name = type.ToLowerInvariant();
        return name.Contains("conversion", StringComparison.Ordinal) ? PayPalKind.Conversion
            : name.Contains("chained payment", StringComparison.Ordinal) ? PayPalKind.Receipt
            : Refund().IsMatch(name) ? PayPalKind.Other
            : Hold().IsMatch(name) ? PayPalKind.Hold
            : Adjustment().IsMatch(name) ? PayPalKind.Other
            : Withdrawal().IsMatch(name) ? PayPalKind.Withdrawal
            : Payment().IsMatch(name) ? PayPalKind.Receipt
            : PayPalKind.Unknown;
    }

    [GeneratedRegex(@"\brefund\b|non-reference credit")]
    private static partial Regex Refund();

    [GeneratedRegex(@"\bfees?\b")]
    private static partial Regex Fee();

    [GeneratedRegex(@"\bholds?\b|\breserve\b|\breleased?\b|\bauthorizations?\b|\breauthorization\b|\bblocked\b")]
    private static partial Regex Hold();

    [GeneratedRegex(@"\bfees?\b|\breversals?\b|chargeback|adjustment|correction|cancel|rejected|deposit|\bfunding\b|buyer credit|\bbml\b|credit card withdrawal|debit card (transaction|cash)|\bbonus\b")]
    private static partial Regex Adjustment();

    [GeneratedRegex(@"withdraw|auto-sweep")]
    private static partial Regex Withdrawal();

    [GeneratedRegex(@"payments?\b|payout|recoupment")]
    private static partial Regex Payment();
}
