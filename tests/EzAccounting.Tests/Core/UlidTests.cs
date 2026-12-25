using EzAccounting.Core;

namespace EzAccounting.Tests.Core;

public class UlidTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 25, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void 同一毫秒內產生的主鍵嚴格遞增()
    {
        var generator = new UlidGenerator(new ManualClock(Start));

        var ids = Enumerable.Range(0, 10_000).Select(_ => generator.Next()).ToList();

        AssertStrictlyIncreasing(ids);
        Assert.All(ids, id => Assert.Equal(Start, id.Timestamp));
    }

    [Fact]
    public void 系統時間倒退時仍然遞增()
    {
        var clock = new ManualClock(Start);
        var generator = new UlidGenerator(clock);

        var before = generator.Next();
        clock.Now = Start.AddHours(-1);
        var during = generator.Next();
        clock.Now = Start.AddMilliseconds(1);
        var after = generator.Next();

        AssertStrictlyIncreasing([before, during, after]);
        Assert.Equal(clock.Now, after.Timestamp);
    }

    [Fact]
    public void 亂數部分用盡時進位到時間而不會變小()
    {
        var generator = new UlidGenerator(new ManualClock(Start), bytes => bytes.Fill(0xFF));

        var first = generator.Next();
        var second = generator.Next();

        AssertStrictlyIncreasing([first, second]);
        Assert.Equal(Start.AddMilliseconds(1), second.Timestamp);
    }

    [Fact]
    public void 位元組是大端序且時間在最前面()
    {
        var id = new UlidGenerator(new ManualClock(DateTimeOffset.FromUnixTimeMilliseconds(0x0102_0304_0506)), bytes => bytes.Fill(0xAB)).Next();

        byte[] expected = [1, 2, 3, 4, 5, 6, .. Enumerable.Repeat((byte)0xAB, 10)];
        Assert.Equal(expected, id.ToByteArray());
        Assert.Equal(id, Ulid.FromBytes(expected));
    }

    [Fact]
    public void 文字格式符合公開規格並可往返()
    {
        // ULID 規格文件的範例：01ARZ3NDEKTSV4RRFFQ69G5FAV
        const string text = "01ARZ3NDEKTSV4RRFFQ69G5FAV";

        var id = Ulid.Parse(text);

        Assert.Equal(1469922850259, id.Timestamp.ToUnixTimeMilliseconds());
        Assert.Equal(text, id.ToString());
        Assert.Equal(id, Ulid.Parse(text.ToLowerInvariant()));
        Assert.Equal(id, Ulid.FromBytes(id.ToByteArray()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("01ARZ3NDEKTSV4RRFFQ69G5FA")]
    [InlineData("01ARZ3NDEKTSV4RRFFQ69G5FAVX")]
    [InlineData("81ARZ3NDEKTSV4RRFFQ69G5FAV")]
    [InlineData("01ARZ3NDEKTSV4RRFFQ69G5FAU")]
    public void 拒絕無效的文字(string text) => Assert.Throws<FormatException>(() => Ulid.Parse(text));

    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    [InlineData(17)]
    public void 拒絕長度錯誤的位元組(int length) =>
        Assert.Throws<ArgumentException>(() => Ulid.FromBytes(new byte[length]));

    [Fact]
    public async Task 多執行緒同時產生也不重複()
    {
        var batches = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(
            () => Enumerable.Range(0, 5_000).Select(_ => Ulid.NewUlid()).ToList())));

        Assert.All(batches, AssertStrictlyIncreasing);
        Assert.Equal(40_000, batches.SelectMany(ids => ids).Distinct().Count());
    }

    private static void AssertStrictlyIncreasing(IReadOnlyList<Ulid> ids) =>
        Assert.All(ids.Zip(ids.Skip(1)), pair => Assert.True(pair.First.CompareTo(pair.Second) < 0));

    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
