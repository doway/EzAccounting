using System.Globalization;

namespace EzAccounting.Core;

/// <summary>傳票的來源種類。資料庫不限制清單，之後的功能可以增加。</summary>
public static class VoucherKind
{
    public const string Income = "income";
    public const string Expense = "expense";
    public const string Transfer = "transfer";
    public const string General = "general";
    public const string Opening = "opening";
    public const string Reversal = "reversal";

    /// <summary>由進銷項憑證產生，只能從憑證修改。</summary>
    public const string Document = "document";

    /// <summary>標示營業稅已申報時產生的結轉傳票，只能以取消申報紀錄沖銷。</summary>
    public const string VatSettlement = "vat_settlement";

    /// <summary>由 PayPal 交易產生，只能從最近一筆開始取消。</summary>
    public const string PayPal = "paypal";

    /// <summary>外幣餘額的年底評價。次年 1 月 1 日以沖銷傳票迴轉。</summary>
    public const string ExchangeRevaluation = "exchange_revaluation";
}

/// <summary>過帳後的傳票號碼，每年度從 1 開始。</summary>
public readonly record struct VoucherNumber(int Year, int Sequence)
{
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Year:0000}-{Sequence:0000}");
}

/// <param name="Amount">原幣金額。期末評價只調整新臺幣時為 0。</param>
/// <param name="Rate">1 單位原幣等於多少新臺幣。</param>
public sealed record ForeignAmount(Currency Currency, decimal Amount, decimal Rate);

/// <summary>一筆分錄，借方與貸方只有一邊大於 0，單位是新臺幣元。</summary>
public sealed record JournalLine(Ulid AccountId, decimal Debit, decimal Credit, string Memo = "", ForeignAmount? Foreign = null)
{
    public static JournalLine DebitOf(Ulid accountId, decimal amount, string memo = "") => new(accountId, amount, 0, memo);

    public static JournalLine CreditOf(Ulid accountId, decimal amount, string memo = "") => new(accountId, 0, amount, memo);

    public JournalLine Reversed() => this with { Debit = Credit, Credit = Debit };
}

/// <summary>傳票的內容，尚未包含狀態與號碼。</summary>
public sealed record VoucherContent(string Kind, DateOnly Date, string Description, IReadOnlyList<JournalLine> Lines);

/// <param name="Number">草稿為 null。</param>
/// <param name="ReversesId">這張是沖銷傳票時，被沖銷的傳票。</param>
/// <param name="ReversedById">這張已被沖銷時，沖銷它的傳票。</param>
public sealed record Voucher(
    Ulid Id, VoucherContent Content, VoucherNumber? Number, Ulid? ReversesId, Ulid? ReversedById)
{
    public bool IsPosted => Number is not null;
}
