using EzAccounting.Core;
using EzAccounting.Tax;

namespace EzAccounting.Tests.Tax;

/// <summary>規格 SC-002：每一種憑證的分錄。</summary>
public class DocumentPostingTests
{
    private static readonly Ulid Purpose = Ulid.NewUlid();
    private static readonly Ulid Settlement = Ulid.NewUlid();
    private static readonly Ulid InputVat = Ulid.NewUlid();
    private static readonly Ulid OutputVat = Ulid.NewUlid();

    [Theory]
    // 種類、銷售額、有沒有統一編號、入帳的銷售額與稅額
    [InlineData("21", 1_000, true, 1_000, 50)]
    [InlineData("25", 1_000, true, 1_000, 50)]
    [InlineData("22", 1_000, false, 1_000, 50)]
    [InlineData("23", 1_000, true, 1_000, 50)]
    [InlineData("24", 1_000, true, 1_000, 50)]
    [InlineData("31", 1_000, true, 1_000, 50)]
    [InlineData("35", 1_000, true, 1_000, 50)]
    [InlineData("36", 1_000, true, 1_000, 50)]
    [InlineData("33", 1_000, true, 1_000, 50)]
    [InlineData("34", 1_000, true, 1_000, 50)]
    [InlineData("33", 1_000, false, 1_000, 50)]
    [InlineData("31", 2_100, false, 2_000, 100)]
    [InlineData("32", 2_100, false, 2_000, 100)]
    [InlineData("35", 2_100, false, 2_000, 100)]
    [InlineData("36", 2_100, false, 2_000, 100)]
    [InlineData("foreign_service", 1_000, false, 1_000, 0)]
    [InlineData("receipt", 1_000, false, 1_000, 0)]
    public void 每種憑證的分錄(string code, int amount, bool hasCounterpart, int net, int tax)
    {
        var type = DocumentType.FromCode(code);
        var document = Classified(Documents.Of(type, amount, hasCounterpart ? Documents.Other : null));

        var expected = (type.IsPurchase, type.IsAllowance) switch
        {
            (true, false) => Lines(debit: [(Purpose, net), (InputVat, tax)], credit: [(Settlement, net + tax)]),
            (true, true) => Lines(debit: [(Settlement, net + tax)], credit: [(Purpose, net), (InputVat, tax)]),
            (false, false) => Lines(debit: [(Settlement, net + tax)], credit: [(Purpose, net), (OutputVat, tax)]),
            (false, true) => Lines(debit: [(Purpose, net), (OutputVat, tax)], credit: [(Settlement, net + tax)]),
        };
        var actual = DocumentPosting.Lines(document, InputVat, OutputVat);

        Assert.Equal(expected.ToHashSet(), actual.ToHashSet());
        Assert.Equal(expected.Count, actual.Count);
        Assert.Equal(actual.Sum(line => line.Debit), actual.Sum(line => line.Credit));

        // 借方排在前面，和一般傳票相同
        Assert.Equal(actual.OrderByDescending(line => line.Debit > 0), actual);
    }

    [Theory]
    [InlineData("21")]
    [InlineData("22")]
    [InlineData("23")]
    [InlineData("24")]
    [InlineData("25")]
    public void 不可扣抵時稅額計入成本或費用(string code)
    {
        var document = Classified(Documents.Of(DocumentType.FromCode(code)) with { NonDeductible = NonDeductibleReason.Entertainment });

        Assert.Equal((1_050, 0), DocumentPosting.Split(document));
        Assert.Equal(2, DocumentPosting.Lines(document, InputVat, OutputVat).Count);
    }

    [Fact]
    public void 二聯式收銀機發票的進項由含稅總額拆出稅額() =>
        Assert.Equal((2_000, 100), DocumentPosting.Split(Documents.Of(DocumentType.PurchaseOther, 2_100, number: "AB12345678")));

    [Fact]
    public void 其他憑證只填含稅總額時也拆出稅額() =>
        Assert.Equal((2_000, 100), DocumentPosting.Split(Documents.Of(DocumentType.PurchaseOther, 2_100) with { Tax = 0 }));

    [Theory]
    [InlineData("21")]
    [InlineData("25")]
    [InlineData("23")]
    [InlineData("24")]
    [InlineData("33")]
    [InlineData("34")]
    [InlineData("35")]
    public void 憑證上稅額是零時不會自己算出稅額(string code) =>
        Assert.Equal((1_000, 0), DocumentPosting.Split(Documents.Of(DocumentType.FromCode(code)) with { Tax = 0 }));

    [Fact]
    public void 零稅率與免稅沒有稅額()
    {
        var sale = Documents.Of(DocumentType.SalesElectronic, counterpart: null) with { Tax = 0 };

        Assert.Equal((1_000, 0), DocumentPosting.Split(sale with { Treatment = TaxTreatment.ZeroRated, Customs = "1" }));
        Assert.Equal((1_000, 0), DocumentPosting.Split(sale with { Treatment = TaxTreatment.Exempt }));
    }

    [Fact]
    public void 沒有分類或作廢的憑證不能產生分錄()
    {
        var document = Documents.Of(DocumentType.SalesElectronic);

        Assert.Throws<ArgumentException>(() => DocumentPosting.Lines(document, InputVat, OutputVat));
        Assert.Throws<ArgumentException>(() => DocumentPosting.Lines(Classified(document) with { Treatment = TaxTreatment.Void }, InputVat, OutputVat));
    }

    [Fact]
    public void 外幣只記在收款的科目()
    {
        var foreign = new ForeignAmount(Currency.Usd, 1_000, 31.5m);
        var document = Classified(Documents.Of(DocumentType.SalesElectronic, 30_000)) with { Foreign = foreign, RateSource = "某銀行" };

        var lines = DocumentPosting.Lines(document, InputVat, OutputVat);

        Assert.Equal(
            [JournalLine.DebitOf(Settlement, 31_500, "USD 1,000.00 × 31.5（某銀行）") with { Foreign = foreign }, JournalLine.CreditOf(OutputVat, 1_500), JournalLine.CreditOf(Purpose, 30_000)],
            lines);
    }

    private static TaxDocument Classified(TaxDocument document) => document with { AccountId = Purpose, SettlementAccountId = Settlement };

    private static List<JournalLine> Lines((Ulid Account, int Amount)[] debit, (Ulid Account, int Amount)[] credit) =>
    [
        .. debit.Where(line => line.Amount > 0).Select(line => JournalLine.DebitOf(line.Account, line.Amount)),
        .. credit.Where(line => line.Amount > 0).Select(line => JournalLine.CreditOf(line.Account, line.Amount)),
    ];
}
