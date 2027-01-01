using System.Buffers.Binary;
using SkiaSharp;

namespace EzAccounting.Desktop;

/// <summary>
/// 為 PDF 準備只含用到的字的字型。重做字碼對照表，搜尋與複製才會得到正確的字；
/// TrueType 字型另外清空沒用到的字形，因為 SkiaSharp 會嵌入整套，微軟正黑體一種粗細就有十幾 MB。
/// 不改變字形編號，所以其他資料表可以照用。格式見 https://learn.microsoft.com/typography/opentype/spec/otff
/// </summary>
internal static class FontSubset
{
    /// <summary>沒有用到的資料表（例如排版規則與點陣字）不放進去。</summary>
    private static readonly string[] Copied = ["OS/2", "cvt ", "fpgm", "hhea", "hmtx", "maxp", "name", "post", "prep"];

    /// <summary>CFF 格式的字形。</summary>
    private const string CompactOutlines = "CFF ";

    /// <summary>彩色的字（例如表情符號）不在一般的字形裡。</summary>
    private static readonly string[] Colored = ["CBDT", "COLR", "SVG ", "sbix"];

    /// <param name="characters">用到的字碼與字形編號。</param>
    /// <returns>彩色字型，或不是 TrueType 與 CFF 格式（例如 macOS 介面用的蘋方）時為 null。</returns>
    public static SKTypeface? Create(SKTypeface source, IReadOnlyDictionary<int, ushort> characters)
    {
        if (Colored.Any(tag => Table(source, tag) is not null) || Table(source, "head") is not { Length: >= 54 } head)
        {
            return null;
        }

        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal) { ["head"] = head, ["cmap"] = CharacterMap(characters) };
        if (Table(source, "glyf") is { } outlines && Table(source, "loca") is { } locations)
        {
            // 位置一律用 4 個位元組
            (tables["glyf"], tables["loca"]) = Keep(outlines, Offsets(locations, isLong: head[51] != 0), characters.Values);
            BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(50), 1);
        }
        else if (Table(source, CompactOutlines) is { } compact)
        {
            // 蘋方是這種格式，在 PDF 裡本來就只有用到的字形，不必清空
            tables[CompactOutlines] = compact;
        }
        else
        {
            return null;
        }

        // 檢查碼最後一起計算
        head.AsSpan(8, 4).Clear();
        foreach (var tag in Copied)
        {
            if (Table(source, tag) is { } table)
            {
                tables[tag] = table;
            }
        }

        using var data = SKData.CreateCopy(Assemble(tables));
        return SKTypeface.FromData(data);
    }

    private static byte[]? Table(SKTypeface typeface, string tag) =>
        typeface.TryGetTableData(((uint)tag[0] << 24) | ((uint)tag[1] << 16) | ((uint)tag[2] << 8) | tag[3], out var table) && table.Length > 0 ? table : null;

    /// <summary>
    /// 只放用到的字碼。有些字形同時對應一般的字與部首符號（例如「目」與 U+2F6C），
    /// 照用原本的對照表時，PDF 會記成部首符號，搜尋與複製的文字就不對。
    /// </summary>
    private static byte[] CharacterMap(IReadOnlyDictionary<int, ushort> characters)
    {
        const int HeaderSize = 12, GroupsStart = HeaderSize + 16, GroupSize = 12;
        var found = characters.Where(item => item.Value != 0).OrderBy(item => item.Key).ToList();
        var table = new byte[GroupsStart + (found.Count * GroupSize)];

        // 一份對照表，用於 Windows 的完整 Unicode，格式 12
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(4), 3);
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(6), 10);
        BinaryPrimitives.WriteInt32BigEndian(table.AsSpan(8), HeaderSize);
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(HeaderSize), 12);
        BinaryPrimitives.WriteInt32BigEndian(table.AsSpan(HeaderSize + 4), table.Length - HeaderSize);
        BinaryPrimitives.WriteInt32BigEndian(table.AsSpan(HeaderSize + 12), found.Count);
        foreach (var (index, (character, glyph)) in found.Index())
        {
            var group = table.AsSpan(GroupsStart + (index * GroupSize));
            BinaryPrimitives.WriteInt32BigEndian(group, character);
            BinaryPrimitives.WriteInt32BigEndian(group[4..], character);
            BinaryPrimitives.WriteInt32BigEndian(group[8..], glyph);
        }

        return table;
    }

    private static int[] Offsets(byte[] locations, bool isLong)
    {
        var offsets = new int[locations.Length / (isLong ? 4 : 2)];
        for (var i = 0; i < offsets.Length; i++)
        {
            offsets[i] = isLong
                ? checked((int)BinaryPrimitives.ReadUInt32BigEndian(locations.AsSpan(i * 4)))
                : BinaryPrimitives.ReadUInt16BigEndian(locations.AsSpan(i * 2)) * 2;
        }

        return offsets;
    }

    private static (byte[] Outlines, byte[] Locations) Keep(byte[] outlines, int[] offsets, IEnumerable<ushort> glyphs)
    {
        // 第 0 個是找不到字時的方框
        var kept = new SortedSet<int> { 0 };
        var pending = new Stack<int>(glyphs.Select(glyph => (int)glyph));
        while (pending.TryPop(out var glyph))
        {
            if (glyph < offsets.Length - 1 && kept.Add(glyph))
            {
                foreach (var part in Parts(outlines.AsSpan(offsets[glyph]..offsets[glyph + 1])))
                {
                    pending.Push(part);
                }
            }
        }

        using var result = new MemoryStream();
        var locations = new byte[offsets.Length * 4];
        for (var glyph = 0; glyph < offsets.Length; glyph++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(locations.AsSpan(glyph * 4), (uint)result.Length);
            if (kept.Contains(glyph) && glyph < offsets.Length - 1)
            {
                result.Write(outlines.AsSpan(offsets[glyph]..offsets[glyph + 1]));
                result.SetLength((result.Length + 3) & ~3);
                result.Position = result.Length;
            }
        }

        return (result.ToArray(), locations);
    }

    /// <summary>由其他字形組成的字（例如有重音的字母）用到的字形。</summary>
    private static List<int> Parts(ReadOnlySpan<byte> outline)
    {
        const int WordArguments = 0x1, HasScale = 0x8, HasMore = 0x20, HasTwoScales = 0x40, HasMatrix = 0x80;
        var parts = new List<int>();
        if (outline.Length < 10 || BinaryPrimitives.ReadInt16BigEndian(outline) >= 0)
        {
            return parts;
        }

        for (int position = 10, flags = HasMore; (flags & HasMore) != 0;)
        {
            flags = BinaryPrimitives.ReadUInt16BigEndian(outline[position..]);
            parts.Add(BinaryPrimitives.ReadUInt16BigEndian(outline[(position + 2)..]));
            position += 4 + ((flags & WordArguments) != 0 ? 4 : 2)
                + ((flags & HasScale) != 0 ? 2 : (flags & HasTwoScales) != 0 ? 4 : (flags & HasMatrix) != 0 ? 8 : 0);
        }

        return parts;
    }

    private static byte[] Assemble(SortedDictionary<string, byte[]> tables)
    {
        const int HeaderSize = 12, EntrySize = 16;
        var file = new byte[HeaderSize + (EntrySize * tables.Count) + tables.Values.Sum(table => Padded(table.Length))];
        var selector = (int)Math.Log2(tables.Count);
        var searchRange = (1 << selector) * EntrySize;
        BinaryPrimitives.WriteUInt32BigEndian(file, tables.ContainsKey(CompactOutlines) ? 0x4F54544Fu : 0x00010000u);
        Write16(4, tables.Count);
        Write16(6, searchRange);
        Write16(8, selector);
        Write16(10, (tables.Count * EntrySize) - searchRange);

        var (entry, offset) = (HeaderSize, HeaderSize + (EntrySize * tables.Count));
        var headOffset = 0;
        foreach (var (tag, table) in tables)
        {
            table.CopyTo(file, offset);
            for (var i = 0; i < 4; i++)
            {
                file[entry + i] = (byte)tag[i];
            }

            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(entry + 4), Checksum(file.AsSpan(offset, Padded(table.Length))));
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(entry + 8), (uint)offset);
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(entry + 12), (uint)table.Length);
            headOffset = tag == "head" ? offset : headOffset;
            (entry, offset) = (entry + EntrySize, offset + Padded(table.Length));
        }

        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(headOffset + 8), unchecked(0xB1B0AFBA - Checksum(file)));
        return file;

        void Write16(int position, int value) => BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(position), (ushort)value);
    }

    private static int Padded(int length) => (length + 3) & ~3;

    private static uint Checksum(ReadOnlySpan<byte> content)
    {
        var sum = 0u;
        for (var i = 0; i < content.Length; i += 4)
        {
            sum = unchecked(sum + BinaryPrimitives.ReadUInt32BigEndian(content[i..]));
        }

        return sum;
    }
}
