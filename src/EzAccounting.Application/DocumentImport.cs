using EzAccounting.Core;
using EzAccounting.Data;
using EzAccounting.Tax;

namespace EzAccounting.Application;

public enum ImportStatus
{
    New,
    Existing,

    /// <summary>曾經移除登錄，所以不匯入。</summary>
    Removed,
    Problem,
}

/// <param name="Message">有問題的原因或提醒；沒有時為空字串。</param>
public sealed record ImportRow(
    int LineNumber, ImportStatus Status, string DirectionName, string TypeName, string Number, string Counterpart,
    decimal Amount, decimal Tax, string Message)
{
    public string StatusName => Status switch
    {
        ImportStatus.New => "新增",
        ImportStatus.Existing => "已存在",
        ImportStatus.Removed => "已移除過",
        _ => "有問題",
    };
}

/// <summary>檔案中讀得懂的資料列合計，和原始檔可以直接比對。折讓單另外計算，不和銷售額相抵。</summary>
public sealed record ImportTotal(string Name, int Count, decimal Amount, decimal Tax);

/// <summary>匯入前的預覽，尚未寫入任何資料。</summary>
public sealed class ImportPreview
{
    internal ImportPreview(string fileName, IReadOnlyList<ImportRow> rows, IReadOnlyList<ImportTotal> totals, IReadOnlyList<DocumentEntry> entries)
    {
        FileName = fileName;
        Rows = rows;
        Totals = totals;
        Entries = entries;
    }

    public string FileName { get; }

    /// <summary>有問題的排在最前面，其餘依檔案順序。</summary>
    public IReadOnlyList<ImportRow> Rows { get; }

    public IReadOnlyList<ImportTotal> Totals { get; }

    public int NewCount => Entries.Count;

    /// <summary>新增的憑證中，沒有過去的分類可以帶入，需要使用者選科目的張數。</summary>
    public int UnclassifiedCount => Entries.Count(entry => entry.Document.NeedsVoucher && entry.Voucher is null);

    internal IReadOnlyList<DocumentEntry> Entries { get; }

    public int CountOf(ImportStatus status) => Rows.Count(row => row.Status == status);
}

/// <summary>比對檔案與現有憑證，決定每一列要新增、略過或列為有問題。</summary>
internal static class DocumentImport
{
    public static ImportPreview Preview(string fileName, IReadOnlyList<MediaRow> rows, DocumentDrafting drafting)
    {
        if (drafting.Company.BusinessTaxId is not { } companyTaxId)
        {
            throw new UserErrorException("請先到「公司」頁填寫統一編號，才能確認檔案屬於這家公司。");
        }

        // 折讓單與其他憑證沒有唯一的號碼，所以用「內容相同的張數」比對，重複匯入才不會多算或少算
        var existing = CountByContent(drafting.Documents.Where(stored => !stored.IsRemoved));
        var removed = CountByContent(drafting.Documents.Where(stored => stored.IsRemoved));
        var invoices = drafting.Documents.Where(stored => !stored.IsRemoved && IsInvoice(stored.Document))
            .Select(stored => (stored.Document, LineNumber: (int?)null)).ToList();
        var results = new List<ImportRow>();
        var entries = new List<DocumentEntry>();

        foreach (var row in rows)
        {
            if (row.Document is not { } document)
            {
                results.Add(new ImportRow(row.LineNumber, ImportStatus.Problem, "", "", "", "", 0, 0, row.Problem!));
                continue;
            }

            if (OwnershipProblem(row, companyTaxId, drafting.Company.TaxRegistrationNumber) is { } ownership)
            {
                Add(row, document, ImportStatus.Problem, ownership);
            }
            else if (Take(existing, document))
            {
                Add(row, document, ImportStatus.Existing, "");
            }
            else if (Take(removed, document))
            {
                Add(row, document, ImportStatus.Removed, "曾經移除登錄，所以不匯入。要重新登錄請手動輸入。");
            }
            else if (invoices.Where(invoice => Overlaps(invoice.Document, document)).Select(invoice => ((TaxDocument, int?)?)invoice).FirstOrDefault() is { } conflict)
            {
                Add(row, document, ImportStatus.Problem, DescribeConflict(document, conflict.Item1, conflict.Item2));
            }
            else
            {
                // 只有收據可以在申報後補登，但它不在媒體申報檔裡
                if (drafting.OpenFilingPeriods(document.Type, document.Month) is not [var period, ..])
                {
                    Add(row, document, ImportStatus.Problem, $"{FilingPeriods.Name(document.FilingPeriod)}已經申報，而這種憑證只能在當期申報。漏報時請先到「營業稅」頁取消申報紀錄。");
                    continue;
                }

                var moved = period == document.FilingPeriod ? "" : $"所屬期別已經申報，改在 {FilingPeriods.Name(period)}申報。";
                document = document with { FilingPeriod = period };
                var problems = DocumentRules.Check(document, companyTaxId, drafting.Today);
                if (problems.Any(problem => problem.IsBlocking))
                {
                    Add(row, document, ImportStatus.Problem, string.Concat(problems.Where(problem => problem.IsBlocking).Select(problem => problem.Message)));
                    continue;
                }

                var entry = drafting.Entry(drafting.Suggest(document));
                entries.Add(entry);
                if (IsInvoice(document))
                {
                    invoices.Add((document, row.LineNumber));
                }

                Add(row, document, ImportStatus.New, moved + string.Concat(
                    DocumentRules.Check(entry.Document, companyTaxId, drafting.Today).Select(problem => problem.Message)));
            }
        }

        return new ImportPreview(
            fileName, [.. results.OrderBy(row => row.Status != ImportStatus.Problem).ThenBy(row => row.LineNumber)],
            Totals([.. rows.Select(row => row.Document).OfType<TaxDocument>()]), entries);

        void Add(MediaRow row, TaxDocument document, ImportStatus status, string message) => results.Add(new ImportRow(
            row.LineNumber, status, DocumentService.DirectionName(document.Type), document.Type.Name, DocumentService.NumberText(document),
            document.CounterpartTaxId ?? "", document.Amount, document.Tax, message));
    }

    private static List<ImportTotal> Totals(IReadOnlyList<TaxDocument> documents) =>
    [
        .. from document in documents
           group document by (document.Type.IsPurchase, document.Type.IsAllowance) into kind
           orderby kind.Key
           select new ImportTotal(
               DocumentService.DirectionName(kind.Key.IsPurchase, kind.Key.IsAllowance),
               kind.Count(), kind.Sum(document => document.Amount), kind.Sum(document => document.Tax)),
    ];

    private static string? OwnershipProblem(MediaRow row, string companyTaxId, string? registrationNumber)
    {
        if (row.CompanyTaxId != companyTaxId)
        {
            return $"這一列屬於統一編號 {(row.CompanyTaxId.Length > 0 ? row.CompanyTaxId : "（空白）")}，不是這家公司。";
        }

        return registrationNumber is not null && row.RegistrationNumber != registrationNumber
            ? $"稅籍編號 {row.RegistrationNumber} 和公司資料的 {registrationNumber} 不同。"
            : null;
    }

    private static string DescribeConflict(TaxDocument document, TaxDocument other, int? lineNumber)
    {
        if (lineNumber is { } line)
        {
            return $"和檔案第 {line} 列的發票號碼重複。";
        }

        return document.Treatment == TaxTreatment.Void && other.NeedsVoucher
            ? "這張發票登錄時是有效的，檔案中已經作廢。請到憑證頁把它改成作廢；已過帳時先用「沖銷後更正」。"
            : "這個發票號碼已經登錄過，但內容不同。請核對原始憑證後，到憑證頁修改。";
    }

    /// <summary>只比對檔案裡有的欄位。使用者補充的名稱、分類、期別與不可扣抵原因不影響比對。</summary>
    private static object ContentKey(TaxDocument document) => (
        document.Type, document.Number, document.NumberEnd, document.Month, document.CounterpartTaxId,
        document.Amount, document.Tax, document.Treatment, document.Customs);

    private static Dictionary<object, int> CountByContent(IEnumerable<StoredDocument> documents) =>
        documents.GroupBy(stored => ContentKey(stored.Document)).ToDictionary(group => group.Key, group => group.Count());

    private static bool Take(Dictionary<object, int> counts, TaxDocument document)
    {
        var key = ContentKey(document);
        if (counts.GetValueOrDefault(key) == 0)
        {
            return false;
        }

        counts[key]--;
        return true;
    }

    private static bool IsInvoice(TaxDocument document) =>
        document.Type is { IsAllowance: false, IsInMediaFile: true } && DocumentType.IsInvoiceNumber(document.Number);

    /// <summary>和資料庫觸發器的規則相同：同方向、同年度、同字軌，而且號碼範圍重疊。</summary>
    private static bool Overlaps(TaxDocument left, TaxDocument right) =>
        IsInvoice(right) && left.Type.IsPurchase == right.Type.IsPurchase && left.Month.Year == right.Month.Year
        && string.CompareOrdinal(left.Number, 0, right.Number, 0, 2) == 0
        && string.CompareOrdinal(left.Number[2..], right.NumberEnd ?? right.Number[2..]) <= 0
        && string.CompareOrdinal(left.NumberEnd ?? left.Number[2..], right.Number[2..]) >= 0;
}
