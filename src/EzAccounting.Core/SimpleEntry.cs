namespace EzAccounting.Core;

/// <summary>把使用者看得懂的收入、支出、轉帳，轉成借貸分錄。</summary>
public static class SimpleEntry
{
    /// <param name="receivedIn">錢進到哪裡，例如銀行存款或應收帳款。</param>
    public static IReadOnlyList<JournalLine> Income(decimal amount, Ulid receivedIn, Ulid revenue) =>
        Transfer(amount, from: revenue, to: receivedIn);

    /// <param name="paidFrom">錢從哪裡付，例如銀行存款或負責人代墊。</param>
    public static IReadOnlyList<JournalLine> Expense(decimal amount, Ulid paidFrom, Ulid purpose) =>
        Transfer(amount, from: paidFrom, to: purpose);

    public static IReadOnlyList<JournalLine> Transfer(decimal amount, Ulid from, Ulid to) =>
        [JournalLine.DebitOf(to, amount), JournalLine.CreditOf(from, amount)];
}
