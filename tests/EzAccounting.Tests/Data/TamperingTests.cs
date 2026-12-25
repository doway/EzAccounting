using EzAccounting.Core;
using EzAccounting.Data;
using Microsoft.Data.Sqlite;

namespace EzAccounting.Tests.Data;

/// <summary>規格 FR-018、SC-003：繞過程式直接下 SQL，也不能改變已過帳的傳票與已關帳的期間。</summary>
public sealed class TamperingTests : IDisposable
{
    private readonly TestLedger _book = new();
    private readonly Ulid _posted;
    private readonly Ulid _other;
    private readonly Ulid _draft;

    public TamperingTests()
    {
        _posted = _book.Post("2026-01-20", 100);
        _other = _book.Post("2026-02-20", 200);
        _draft = _book.Ledger.Vouchers.CreateDraft(_book.Income("2026-03-05", 300));
        _book.Ledger.Periods.Close(new AccountingMonth(2026, 1));
    }

    public void Dispose() => _book.Dispose();

    private const string LineColumns = "id, voucher_id, line_no, account_id, debit, credit, memo";
    private const string VoucherColumns = "id, kind, voucher_date, description, status, created_at_utc";

    [Theory]
    // 已過帳的傳票
    [InlineData("UPDATE voucher SET description = 'x' WHERE id = $other")]
    [InlineData("UPDATE voucher SET status = 'draft', number_year = NULL, number_seq = NULL, posted_at_utc = NULL WHERE id = $other")]
    [InlineData("UPDATE voucher SET voucher_date = '2026-03-01' WHERE id = $other")]
    [InlineData("UPDATE voucher SET number_seq = 99 WHERE id = $other")]
    [InlineData("DELETE FROM voucher WHERE id = $other")]
    [InlineData("INSERT OR REPLACE INTO voucher (" + VoucherColumns + ") VALUES ($other, 'x', '2026-02-20', '', 'draft', '')")]
    [InlineData("REPLACE INTO voucher (" + VoucherColumns + ") VALUES ($other, 'x', '2026-02-20', '', 'draft', '')")]
    [InlineData("INSERT INTO voucher (" + VoucherColumns + ") VALUES ($other, 'x', '2026-02-20', '', 'draft', '') ON CONFLICT (id) DO UPDATE SET description = 'x'")]
    [InlineData("UPDATE OR REPLACE voucher SET id = $other WHERE id = $draft")]
    [InlineData("UPDATE voucher SET reverses_voucher_id = $other WHERE id = $draft")]
    // 直接新增已過帳的傳票，或不合規定就過帳
    [InlineData("INSERT INTO voucher VALUES ($new, 'x', '2026-03-01', '', 'posted', 2026, 3, NULL, '', '')")]
    [InlineData("INSERT OR REPLACE INTO voucher VALUES ($new, 'x', '2026-03-01', '', 'posted', 2026, 2, NULL, '', '')")]
    [InlineData("UPDATE OR REPLACE voucher SET status = 'posted', number_year = 2026, number_seq = 2, posted_at_utc = '' WHERE id = $draft")]
    [InlineData("UPDATE voucher SET status = 'posted', number_year = 2026, number_seq = 4, posted_at_utc = '' WHERE id = $draft")]
    [InlineData("UPDATE voucher SET status = 'posted', number_year = 2025, number_seq = 1, posted_at_utc = '' WHERE id = $draft")]
    [InlineData("UPDATE voucher SET status = 'posted', posted_at_utc = '' WHERE id = $draft")]
    // 已過帳傳票的分錄
    [InlineData("UPDATE voucher_line SET debit = debit + 1 WHERE voucher_id = $other AND debit > 0")]
    [InlineData("UPDATE voucher_line SET memo = 'x' WHERE voucher_id = $other")]
    [InlineData("UPDATE voucher_line SET account_id = (SELECT id FROM account WHERE code = '1111') WHERE voucher_id = $other")]
    [InlineData("DELETE FROM voucher_line WHERE voucher_id = $other")]
    [InlineData("DELETE FROM voucher_line")]
    [InlineData("UPDATE voucher_line SET voucher_id = $draft, line_no = line_no + 10 WHERE voucher_id = $other")]
    [InlineData("UPDATE voucher_line SET voucher_id = $other, line_no = line_no + 10 WHERE voucher_id = $draft")]
    [InlineData("INSERT INTO voucher_line (" + LineColumns + ") VALUES ($new, $other, 3, (SELECT id FROM account WHERE code = '1111'), 1, 0, '')")]
    [InlineData("INSERT OR REPLACE INTO voucher_line (" + LineColumns + ") SELECT id, $draft, 9, account_id, 1, 0, '' FROM voucher_line WHERE voucher_id = $other AND line_no = 1")]
    [InlineData("UPDATE OR REPLACE voucher_line SET id = (SELECT id FROM voucher_line WHERE voucher_id = $other AND line_no = 1) WHERE voucher_id = $draft AND line_no = 1")]
    // 已關帳的期間
    [InlineData("INSERT INTO voucher (" + VoucherColumns + ") VALUES ($new, 'x', '2026-01-25', '', 'draft', '')")]
    [InlineData("UPDATE voucher SET voucher_date = '2026-01-25' WHERE id = $draft")]
    [InlineData("UPDATE voucher SET description = 'x' WHERE id = $posted")]
    [InlineData("DELETE FROM voucher WHERE id = $posted")]
    [InlineData("DELETE FROM voucher_line WHERE voucher_id = $posted")]
    [InlineData("UPDATE accounting_period SET status = 'open', closed_at_utc = NULL WHERE period = '2026-01'")]
    [InlineData("UPDATE accounting_period SET closed_at_utc = 'x' WHERE period = '2026-01'")]
    [InlineData("UPDATE accounting_period SET period = '2025-12' WHERE period = '2026-01'")]
    [InlineData("DELETE FROM accounting_period WHERE period = '2026-01'")]
    [InlineData("INSERT OR REPLACE INTO accounting_period VALUES ($new, '2026-01', 'open', NULL)")]
    [InlineData("INSERT OR REPLACE INTO accounting_period SELECT id, '2026-04', 'open', NULL FROM accounting_period WHERE period = '2026-01'")]
    [InlineData("UPDATE OR REPLACE accounting_period SET period = '2026-01' WHERE period = '2026-02'")]
    // 期間必須存在：刪除或跳過期間都不能繞過鎖定
    [InlineData("DELETE FROM accounting_period WHERE period = '2026-03'")]
    [InlineData("INSERT INTO accounting_period VALUES ($new, '2026-06', 'open', NULL)")]
    [InlineData("INSERT INTO accounting_period VALUES ($new, '2026-04', 'closed', 'x')")]
    [InlineData("INSERT INTO voucher (" + VoucherColumns + ") VALUES ($new, 'x', '2026-04-01', '', 'draft', '')")]
    [InlineData("INSERT INTO voucher (" + VoucherColumns + ") VALUES ($new, 'x', '2025-12-01', '', 'draft', '')")]
    [InlineData("UPDATE accounting_period SET status = 'closed', closed_at_utc = 'x' WHERE period = '2026-03'")]
    // 帳務開始日與使用過的科目
    [InlineData("UPDATE company SET opened_on = '2025-01-01'")]
    [InlineData("DELETE FROM company")]
    [InlineData("INSERT OR REPLACE INTO company (id, singleton, name, representative, address, opened_on, created_at_utc) VALUES ($new, 1, 'x', '', '', '2025-01-01', '')")]
    [InlineData("UPDATE account SET type = 'asset' WHERE code = '4121'")]
    [InlineData("UPDATE account SET code = '4199' WHERE code = '4121'")]
    [InlineData("DELETE FROM account WHERE code = '4121'")]
    [InlineData("INSERT OR REPLACE INTO account VALUES ($new, '4121', 'x', 'asset', NULL, 1)")]
    [InlineData("INSERT OR REPLACE INTO account SELECT id, '9999', 'x', 'asset', NULL, 1 FROM account WHERE code = '4121'")]
    [InlineData("INSERT OR REPLACE INTO account VALUES ($new, '9999', 'x', 'asset', 'bank', 1)")]
    [InlineData("UPDATE OR REPLACE account SET code = '4121' WHERE code = '1111'")]
    [InlineData("UPDATE account SET role = NULL WHERE code = '1113'")]
    public void 直接下SQL竄改會被資料庫拒絕(string sql)
    {
        var before = _book.Dump();

        var exception = Assert.Throws<SqliteException>(() => Execute(sql));

        // 19 是違反限制；寫錯 SQL 會是 1，不能算是擋下
        Assert.True(exception.SqliteErrorCode == 19, exception.Message);
        Assert.Equal(before, _book.Dump());
    }

    [Fact]
    public void 只有一筆分錄或不平衡時直接下SQL也不能過帳()
    {
        const string Post = "UPDATE voucher SET status = 'posted', number_year = 2026, number_seq = 3, posted_at_utc = '' WHERE id = $draft";
        Execute("UPDATE voucher_line SET debit = 299 WHERE voucher_id = $draft AND debit > 0");
        Assert.Contains("voucher_unbalanced", Assert.Throws<SqliteException>(() => Execute(Post)).Message);

        Execute("DELETE FROM voucher_line WHERE voucher_id = $draft AND line_no = 2");
        Assert.Contains("voucher_too_few_lines", Assert.Throws<SqliteException>(() => Execute(Post)).Message);
    }

    [Fact]
    public void 內容不同的沖銷傳票不能過帳()
    {
        Execute($"INSERT INTO voucher (id, kind, voucher_date, description, status, reverses_voucher_id, created_at_utc) VALUES ($new, 'reversal', '2026-03-01', '', 'draft', $other, '')");
        Execute($"INSERT INTO voucher_line ({LineColumns}) SELECT $line1, $new, 1, account_id, 0, 199, '' FROM voucher_line WHERE voucher_id = $other AND line_no = 1");
        Execute($"INSERT INTO voucher_line ({LineColumns}) SELECT $line2, $new, 2, account_id, 199, 0, '' FROM voucher_line WHERE voucher_id = $other AND line_no = 2");

        var exception = Assert.Throws<SqliteException>(() =>
            Execute("UPDATE voucher SET status = 'posted', number_year = 2026, number_seq = 3, posted_at_utc = '' WHERE id = $new"));

        Assert.Contains("reversal_mismatch", exception.Message);
    }

    [Fact]
    public void 每個觸發器代碼都有對應的錯誤()
    {
        var codes = MigrationScript.LoadEmbedded()
            .SelectMany(script => System.Text.RegularExpressions.Regex.Matches(script.Sql, @"RAISE\s*\(\s*ABORT\s*,\s*'([^']+)'"))
            .Select(match => match.Groups[1].Value).Distinct().ToList();

        Assert.NotEmpty(codes);
        Assert.All(codes, code => Assert.True(Enum.TryParse<AccountingError>(code.Replace("_", ""), ignoreCase: true, out _), code));
    }

    [Fact]
    public void 期間內有草稿時直接下SQL也不能關帳()
    {
        _book.Ledger.Periods.Close(new AccountingMonth(2026, 2));

        var exception = Assert.Throws<SqliteException>(() =>
            Execute("UPDATE accounting_period SET status = 'closed', closed_at_utc = 'x' WHERE period = '2026-03'"));

        Assert.Contains("period_has_drafts", exception.Message);
    }

    [Fact]
    public void 草稿仍然可以正常修改()
    {
        Execute("UPDATE voucher SET description = 'x' WHERE id = $draft");
        Execute("UPDATE voucher_line SET memo = 'x' WHERE voucher_id = $draft");

        Assert.Equal("x", _book.Ledger.Vouchers.Get(_draft).Content.Description);
    }

    private static readonly Ulid New = Ulid.NewUlid();

    private void Execute(string sql)
    {
        using var connection = _book.OpenRaw();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        var values = new Dictionary<string, Ulid>
        {
            ["$posted"] = _posted, ["$other"] = _other, ["$draft"] = _draft, ["$new"] = New,
            ["$line1"] = Ulid.NewUlid(), ["$line2"] = Ulid.NewUlid(),
        };
        foreach (var (name, id) in values.Where(value => sql.Contains(value.Key, StringComparison.Ordinal)))
        {
            command.Parameters.AddWithValue(name, id.ToByteArray());
        }

        command.ExecuteNonQuery();
    }
}
