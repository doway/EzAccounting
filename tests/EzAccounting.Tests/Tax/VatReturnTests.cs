using EzAccounting.Core;
using EzAccounting.Tax;

namespace EzAccounting.Tests.Tax;

/// <summary>401 各欄的計算與結轉分錄。期待的數字是依官方說明手算，不是由程式產生。</summary>
public class VatReturnTests
{
    private static readonly AccountingMonth Period = new(2026, 10);

    private static readonly SettlementAccounts Accounts =
        new(Ulid.NewUlid(), Ulid.NewUlid(), Ulid.NewUlid(), Ulid.NewUlid(), Ulid.NewUlid(), Ulid.NewUlid());

    // 每一種憑證要填的欄位

    [Theory]
    [InlineData("31", 1, 2)]
    [InlineData("35", 5, 6)]
    [InlineData("32", 9, 10)]
    [InlineData("36", 13, 14)]
    [InlineData("33", 17, 18)]
    [InlineData("34", 17, 18)]
    [InlineData("21", 28, 29)]
    [InlineData("25", 32, 33)]
    [InlineData("22", 36, 37)]
    [InlineData("23", 40, 41)]
    [InlineData("24", 40, 41)]
    public void 每種憑證的金額與稅額填在規定的欄位(string code, int amountBox, int taxBox)
    {
        var type = DocumentType.FromCode(code);
        var amount = type == DocumentType.SalesDuplicate ? 1_050 : 1_000;

        var result = Calculate(Documents.Of(type, amount));

        Assert.Equal((1_000, 50), (result[amountBox], result[taxBox]));
        Assert.Equal(type.IsPurchase ? 0 : type.IsAllowance ? -1_000 : 1_000, result[21]);
        Assert.Equal(type.IsPurchase ? type.IsAllowance ? -1_000 : 1_000 : 0, result[48]);
        Assert.Equal(result[21], result[25]);
        Assert.Equal(result[22], result[101]);
        Assert.Equal(result[45], result[107]);
    }

    [Theory]
    [InlineData("21", 30, 31)]
    [InlineData("25", 34, 35)]
    [InlineData("22", 38, 39)]
    [InlineData("23", 42, 43)]
    [InlineData("24", 42, 43)]
    public void 固定資產填在另外的欄位(string code, int amountBox, int taxBox)
    {
        var type = DocumentType.FromCode(code);

        var result = Calculate(Documents.Of(type) with { IsFixedAsset = true });

        Assert.Equal((1_000, 50), (result[amountBox], result[taxBox]));
        var sign = type.IsAllowance ? -1 : 1;
        Assert.Equal((sign * 1_000, sign * 50, sign * 1_000, 0), (result[46], result[47], result[49], result[48]));
        Assert.Equal((sign * 50, sign * 50), (result[107], result[113]));
    }

    [Fact]
    public void 不可扣抵的進項以含稅總額計入進項總金額()
    {
        var result = Calculate(
            Documents.Of(DocumentType.PurchaseElectronic) with { NonDeductible = NonDeductibleReason.Entertainment },
            Documents.Of(DocumentType.PurchaseElectronic, 2_000) with { NonDeductible = NonDeductibleReason.PassengerCar, IsFixedAsset = true },
            Documents.Of(DocumentType.PurchaseAllowance, 100) with { NonDeductible = NonDeductibleReason.Entertainment },
            Documents.Of(DocumentType.Receipt, 300));

        Assert.Equal((1_050 - 105 + 300, 2_100), (result[48], result[49]));
        Assert.Equal((0, 0, 0, 0), (result[44], result[45], result[47], result[107]));
    }

    [Fact]
    public void 國外勞務只填給付金額()
    {
        var result = Calculate(Documents.Of(DocumentType.ForeignService, 50_000));

        Assert.Equal((50_000, 0, 0), (result[74], result[48], result[107]));
    }

    [Fact]
    public void 作廢與空白未使用不計入金額與份數()
    {
        var result = Calculate(
            Documents.Of(DocumentType.SalesElectronic),
            Documents.Of(DocumentType.SalesElectronic, 0, null, "AB12345679") with { Treatment = TaxTreatment.Void },
            Documents.Of(DocumentType.SalesElectronic, 0, null, "AB12345680") with { Treatment = TaxTreatment.Unused, NumberEnd = "12345699" },
            Documents.Of(DocumentType.SalesWithoutInvoice),
            Documents.Of(DocumentType.SalesAllowance, 100));

        Assert.Equal(1, result.InvoiceCount);
        Assert.Equal(1_000 + 1_000 - 100, result[21]);
    }

    [Fact]
    public void 連續發票的份數是起訖號之間的張數() =>
        Assert.Equal(10, Calculate(Documents.Of(DocumentType.SalesDuplicate, 1_050, null, "AB12345670") with { NumberEnd = "12345679" }).InvoiceCount);

    // 彙總換算：issue #2 實測，三張 100 元的個人發票稅額是 14 元，不是逐張計算的 15 元

    [Fact]
    public void 含稅的憑證先加總再換算()
    {
        var result = Calculate(
            [.. Enumerable.Range(1, 3).Select(i => Documents.Of(DocumentType.SalesElectronic, 100, null, $"AB1234567{i}")),
                Documents.Of(DocumentType.SalesElectronic, 1_000)]);

        Assert.Equal((286 + 1_000, 14 + 50), (result[5], result[6]));
    }

    [Fact]
    public void 不同欄位的含稅憑證分開加總()
    {
        var result = Calculate(
            Documents.Of(DocumentType.SalesElectronic, 100, null),
            Documents.Of(DocumentType.SalesDuplicate, 100),
            Documents.Of(DocumentType.PurchaseOther, 100) with { Tax = 0 },
            Documents.Of(DocumentType.PurchaseOther, 100) with { Tax = 0, IsFixedAsset = true });

        Assert.Equal((95, 5, 95, 5), (result[5], result[6], result[9], result[10]));
        Assert.Equal((95, 5, 95, 5), (result[36], result[37], result[38], result[39]));
    }

    // 應納、留抵與退稅

    [Theory]
    // 銷項稅額、費用進項稅額、固定資產進項稅額、上期留抵 → 應納、溢付、退稅、累積留抵
    [InlineData(500, 200, 0, 0, 300, 0, 0, 0)]
    [InlineData(500, 200, 0, 100, 200, 0, 0, 0)]
    [InlineData(500, 500, 0, 0, 0, 0, 0, 0)]
    [InlineData(500, 600, 0, 1_000, 0, 1_100, 0, 1_100)]
    [InlineData(0, 100, 300, 0, 0, 400, 300, 100)]
    [InlineData(300, 100, 300, 0, 0, 100, 100, 0)]
    [InlineData(1_000, 0, 300, 0, 700, 0, 0, 0)]
    [InlineData(0, 0, 0, 0, 0, 0, 0, 0)]
    public void 稅額計算(
        int output, int input, int assetInput, int carried, int payable, int overpaid, int refund, int carryForward)
    {
        TaxDocument[] documents =
        [
            Documents.Of(DocumentType.SalesElectronic, output * 20),
            Documents.Of(DocumentType.PurchaseElectronic, input * 20),
            Documents.Of(DocumentType.PurchaseElectronic, assetInput * 20) with { IsFixedAsset = true },
        ];

        var result = VatReturn.Calculate(Period, documents, carried);

        Assert.Equal((output, input + assetInput, carried, input + assetInput + carried), (result[101], result[107], result[108], result[110]));
        Assert.Equal((payable, overpaid, refund, carryForward), (result[111], result[112], result[114], result[115]));
        Assert.Equal((0, 0), (result[27], result[106]));
        AssertBalanced(VatSettlement.Lines(result, documents, Accounts));
    }

    [Fact]
    public void 折讓大於進項時不會退稅()
    {
        var result = Calculate(
            Documents.Of(DocumentType.PurchaseAllowance) with { IsFixedAsset = true },
            Documents.Of(DocumentType.PurchaseElectronic, 2_000));

        Assert.Equal((-50, 50, 0, 50), (result[113], result[112], result[114], result[115]));
    }

    // 欄位來源

    [Fact]
    public void 欄位的來源憑證加總等於欄位金額()
    {
        TaxDocument[] documents =
        [
            Documents.Of(DocumentType.SalesElectronic, 3_000), Documents.Of(DocumentType.SalesTriplicate), Documents.Of(DocumentType.SalesAllowance, 200),
            Documents.Of(DocumentType.SalesDuplicate, 1_050), Documents.Of(DocumentType.PurchaseTriplicate),
            Documents.Of(DocumentType.PurchaseElectronic, 4_000) with { IsFixedAsset = true }, Documents.Of(DocumentType.PurchaseAllowance, 100),
            Documents.Of(DocumentType.PurchaseElectronic, 500) with { NonDeductible = NonDeductibleReason.Employee },
            Documents.Of(DocumentType.Receipt, 70), Documents.Of(DocumentType.ForeignService, 90),
        ];

        var result = VatReturn.Calculate(Period, documents, 0);

        foreach (var box in new[] { 1, 5, 9, 21, 22, 25, 28, 34, 44, 45, 46, 47, 48, 49, 74, 101, 107, 113 })
        {
            Assert.Equal(result[box], documents.Sum(document => VatReturn.ContributionOf(document, box) ?? 0));
        }

        Assert.Equal(-200, documents.Sum(document => VatReturn.ContributionOf(document, 17)));
        Assert.All(documents, document => Assert.Null(VatReturn.ContributionOf(document, 111)));
    }

    [Theory]
    [InlineData("35", TaxTreatment.ZeroRated, true)]
    [InlineData("35", TaxTreatment.Exempt, true)]
    [InlineData("35", TaxTreatment.Taxable, false)]
    [InlineData("35", TaxTreatment.Void, false)]
    [InlineData("25", TaxTreatment.Exempt, false)]
    public void 零稅率與免稅的銷售還不支援(string code, TaxTreatment treatment, bool expected) =>
        Assert.Equal(expected, VatReturn.IsUnsupported(Documents.Of(DocumentType.FromCode(code)) with { Treatment = treatment }));

    // 結轉

    [Fact]
    public void 結轉含稅尾差()
    {
        // 帳上逐張入帳 5,015，申報書彙總 5,014
        TaxDocument[] documents =
        [
            Documents.Of(DocumentType.SalesElectronic, 100_000),
            .. Enumerable.Range(1, 3).Select(i => Documents.Of(DocumentType.SalesElectronic, 100, null, $"AB1234567{i}")),
        ];

        var lines = VatSettlement.Lines(VatReturn.Calculate(Period, documents, 0), documents, Accounts);

        Assert.Equal([(Accounts.OutputVat, 5_015, 0), (Accounts.Payable, 0, 5_014), (Accounts.Rounding, 0, 1)], Amounts(lines));
        Assert.Equal("營業稅尾差", lines[^1].Memo);
    }

    [Fact]
    public void 結轉退稅與留抵()
    {
        TaxDocument[] documents =
        [
            Documents.Of(DocumentType.SalesElectronic, 2_000),
            Documents.Of(DocumentType.PurchaseElectronic, 4_000),
            Documents.Of(DocumentType.PurchaseElectronic, 6_000) with { IsFixedAsset = true },
        ];

        var lines = VatSettlement.Lines(VatReturn.Calculate(Period, documents, 50), documents, Accounts);

        // 100 − (500 + 50) = −450；退稅 300，留抵由 50 增加為 150
        Assert.Equal(
            [(Accounts.OutputVat, 100, 0), (Accounts.CarriedForward, 100, 0), (Accounts.Refund, 300, 0), (Accounts.InputVat, 0, 500)],
            Amounts(lines));
    }

    [Fact]
    public void 使用上期留抵()
    {
        TaxDocument[] documents = [Documents.Of(DocumentType.SalesElectronic, 2_000)];

        var lines = VatSettlement.Lines(VatReturn.Calculate(Period, documents, 130), documents, Accounts);

        Assert.Equal([(Accounts.OutputVat, 100, 0), (Accounts.CarriedForward, 0, 100)], Amounts(lines));
    }

    [Fact]
    public void 整期沒有稅額時不需要結轉傳票() =>
        Assert.Empty(VatSettlement.Lines(VatReturn.Calculate(Period, [], 70), [], Accounts));

    [Fact]
    public void 差額不是尾差時停止()
    {
        var other = VatReturn.Calculate(Period, [Documents.Of(DocumentType.SalesElectronic, 2_000)], 0);

        Assert.Throws<InvalidOperationException>(() => VatSettlement.Lines(other, [Documents.Of(DocumentType.SalesElectronic)], Accounts));
    }

    [Fact]
    public void 縣市代號不重複()
    {
        Assert.Equal(22, Counties.All.Count);
        Assert.Equal(22, Counties.All.Select(county => county.Code).Distinct().Count());
        Assert.Equal(22, Counties.All.Select(county => county.Name).Distinct().Count());
        Assert.Contains(("H", "桃園市"), Counties.All);
    }

    private static VatReturn Calculate(params TaxDocument[] documents) => VatReturn.Calculate(Period, documents, 0);

    private static List<(Ulid, decimal, decimal)> Amounts(IEnumerable<JournalLine> lines) =>
        [.. lines.Select(line => (line.AccountId, line.Debit, line.Credit))];

    private static void AssertBalanced(IReadOnlyList<JournalLine> lines) =>
        Assert.Equal(lines.Sum(line => line.Debit), lines.Sum(line => line.Credit));
}
