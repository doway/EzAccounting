namespace EzAccounting.Core;

public enum PayPalKind
{
    /// <summary>不認得的類型，要由使用者選擇。</summary>
    Unknown,

    /// <summary>客戶付款，必須對應銷項憑證。</summary>
    Receipt,

    /// <summary>換匯，在明細中是兩列。</summary>
    Conversion,

    /// <summary>提領到銀行。</summary>
    Withdrawal,

    /// <summary>PayPal 保留或釋放款項。錢仍屬於公司，不入帳。</summary>
    Hold,

    /// <summary>其他收支：付款、手續費、退款、存入等。</summary>
    Other,
}

/// <summary>PayPal 明細的一列。支出的金額為負數，手續費也是負數。</summary>
public sealed record PayPalTransaction
{
    public required string Code { get; init; }

    /// <summary>相關交易的編號；沒有時為空字串。</summary>
    public string ReferenceCode { get; init; } = "";

    public required Currency Currency { get; init; }

    /// <summary>總額，不會是 0。</summary>
    public required decimal Gross { get; init; }

    public decimal Fee { get; init; }

    /// <summary>這筆交易之後，PayPal 顯示的可動用餘額。</summary>
    public decimal? Balance { get; init; }

    public required DateTimeOffset OccurredAt { get; init; }

    public string TypeName { get; init; } = "";

    /// <summary>T 開頭的交易代碼；檔案沒有這一欄時為空字串。</summary>
    public string EventCode { get; init; } = "";

    public string CounterpartName { get; init; } = "";

    public string InvoiceNumber { get; init; } = "";

    public PayPalKind Kind { get; init; }

    public decimal Net => Gross + Fee;

    public bool IsInflow => Gross > 0;

    /// <summary>台灣日期。</summary>
    public DateOnly OccurredOn => TaiwanDate.Of(OccurredAt);
}
