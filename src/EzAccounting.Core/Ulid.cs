using System.Buffers.Binary;
using System.Security.Cryptography;

namespace EzAccounting.Core;

/// <summary>
/// 所有資料表的主鍵。高 48 位元是 Unix 毫秒時間，低 80 位元是亂數。
/// 存入資料庫時一律使用 <see cref="ToByteArray"/> 的 big-endian 位元組，排序才會等於時間順序。
/// 不可轉成 <c>System.Guid</c> 再存放，因為它的位元組順序不同。
/// </summary>
public readonly record struct Ulid : IComparable<Ulid>
{
    public const int ByteLength = 16;
    private const int TextLength = 26;
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    private static readonly UlidGenerator Shared = new(TimeProvider.System);

    private readonly UInt128 _value;

    internal Ulid(UInt128 value) => _value = value;

    /// <summary>產生新的主鍵。同一行程內，後產生的一定大於先產生的。</summary>
    public static Ulid NewUlid() => Shared.Next();

    public DateTimeOffset Timestamp => DateTimeOffset.FromUnixTimeMilliseconds((long)(_value >> 80));

    public byte[] ToByteArray()
    {
        var bytes = new byte[ByteLength];
        BinaryPrimitives.WriteUInt128BigEndian(bytes, _value);
        return bytes;
    }

    public static Ulid FromBytes(ReadOnlySpan<byte> bytes) =>
        bytes.Length == ByteLength
            ? new Ulid(BinaryPrimitives.ReadUInt128BigEndian(bytes))
            : throw new ArgumentException($"ULID 必須是 {ByteLength} 位元組，實際為 {bytes.Length}。", nameof(bytes));

    /// <summary>26 個字元的 Crockford Base32 文字，供畫面與紀錄顯示。</summary>
    public override string ToString() => string.Create(TextLength, _value, static (chars, value) =>
    {
        for (var i = chars.Length - 1; i >= 0; i--, value >>= 5)
        {
            chars[i] = Alphabet[(int)(value & 31)];
        }
    });

    public static Ulid Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        // 26 個字元有 130 位元，第一個字元大於 7 就超出 128 位元
        if (text.Length != TextLength || text[0] > '7')
        {
            throw new FormatException("不是有效的 ULID 文字。");
        }

        UInt128 value = 0;
        foreach (var c in text)
        {
            var digit = Alphabet.IndexOf(char.ToUpperInvariant(c), StringComparison.Ordinal);
            if (digit < 0)
            {
                throw new FormatException("不是有效的 ULID 文字。");
            }

            value = (value << 5) | (uint)digit;
        }

        return new Ulid(value);
    }

    public int CompareTo(Ulid other) => _value.CompareTo(other._value);
}

/// <summary>產生嚴格遞增的 <see cref="Ulid"/>。一般程式請用 <see cref="Ulid.NewUlid"/>。</summary>
internal sealed class UlidGenerator(TimeProvider timeProvider, Action<Span<byte>>? fillRandom = null)
{
    private const int RandomLength = 10;

    private readonly Action<Span<byte>> _fillRandom = fillRandom ?? RandomNumberGenerator.Fill;
    private readonly Lock _lock = new();
    private UInt128 _last;

    public Ulid Next()
    {
        Span<byte> bytes = stackalloc byte[Ulid.ByteLength];
        _fillRandom(bytes[^RandomLength..]);
        var random = BinaryPrimitives.ReadUInt128BigEndian(bytes);

        lock (_lock)
        {
            var milliseconds = (UInt128)timeProvider.GetUtcNow().ToUnixTimeMilliseconds();

            // 同一毫秒或時鐘倒退時改用上一個值加 1；低位溢位會自然進位到時間，仍然遞增
            _last = milliseconds > _last >> 80 ? (milliseconds << 80) | random : checked(_last + 1);
            return new Ulid(_last);
        }
    }
}
