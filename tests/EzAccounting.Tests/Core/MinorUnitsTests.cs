using EzAccounting.Core;

namespace EzAccounting.Tests.Core;

public class MinorUnitsTests
{
    [Theory]
    [InlineData("TWD", "1.50", 150)]
    [InlineData("TWD", "-1.5", -150)]
    [InlineData("USD", "0.01", 1)]
    [InlineData("EUR", "0", 0)]
    [InlineData("JPY", "1234", 1234)]
    [InlineData("JPY", "1234.000", 1234)]
    [InlineData("TWD", "92233720368547758.07", long.MaxValue)]
    [InlineData("TWD", "-92233720368547758.08", long.MinValue)]
    public void 依幣別的小數位數換算並可還原(string code, string amount, long expected)
    {
        var currency = Currency.FromCode(code);
        var value = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);

        var minorUnits = MinorUnits.FromAmount(value, currency);

        Assert.Equal(expected, minorUnits);
        Assert.Equal(value, MinorUnits.ToAmount(minorUnits, currency));
    }

    [Theory]
    [InlineData("TWD", "0.001")]
    [InlineData("TWD", "-1.005")]
    [InlineData("JPY", "0.5")]
    [InlineData("USD", "0.0000000000000000000000000001")]
    [InlineData("USD", "12345678901234567.000000000001")]
    public void 小數位數過多時拒絕而不是捨入(string code, string amount) =>
        Assert.Throws<ArgumentException>(() => MinorUnits.FromAmount(
            decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), Currency.FromCode(code)));

    [Fact]
    public void 超出整數範圍時拒絕()
    {
        Assert.Throws<OverflowException>(() => MinorUnits.FromAmount(92233720368547758.08m, Currency.Twd));
        Assert.Throws<OverflowException>(() => MinorUnits.FromAmount(-92233720368547758.09m, Currency.Twd));
        Assert.Throws<OverflowException>(() => MinorUnits.FromAmount(decimal.MaxValue, Currency.Twd));
        Assert.Throws<OverflowException>(() => MinorUnits.FromAmount(decimal.MinValue, Currency.Jpy));
    }

    [Theory]
    [InlineData("GBP")]
    [InlineData("twd")]
    [InlineData("")]
    public void 拒絕不支援的幣別(string code) => Assert.Throws<ArgumentException>(() => Currency.FromCode(code));
}
