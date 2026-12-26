using System.Buffers.Binary;
using EzAccounting.Data;

namespace EzAccounting.Tests.Data;

public sealed class BackupEncryptionTests
{
    private static readonly BackupKey Key = new([.. Enumerable.Range(1, 16).Select(value => (byte)value)], 100_000, [.. Enumerable.Range(1, 32).Select(value => (byte)value)]);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(BackupFormat.BlockSize - 1)]
    [InlineData(BackupFormat.BlockSize)]
    [InlineData(BackupFormat.BlockSize + 1)]
    [InlineData((2 * BackupFormat.BlockSize) + 5)]
    public void 解密後和原本相同(int size)
    {
        var content = Content(size);

        using var stream = Open(Encrypt(content));

        stream.Verify();
        Assert.Equal(size, stream.Length);
        Assert.Equal(content, ReadAll(stream));
    }

    [Fact]
    public void 可以從任何位置開始讀()
    {
        var content = Content((2 * BackupFormat.BlockSize) + 100);
        using var stream = Open(Encrypt(content));

        foreach (var start in new[] { content.Length - 10, 5, BackupFormat.BlockSize - 3, 2 * BackupFormat.BlockSize, content.Length })
        {
            stream.Seek(start, SeekOrigin.Begin);
            var buffer = new byte[Math.Min(10, content.Length - start)];
            stream.ReadExactly(buffer);
            Assert.Equal(content.AsSpan(start, buffer.Length).ToArray(), buffer);
        }
    }

    [Fact]
    public void 任何一個位元組改變都會被拒絕()
    {
        var file = Encrypt(Content(300));
        for (var i = 0; i < file.Length; i++)
        {
            var changed = (byte[])file.Clone();
            changed[i] ^= 1;
            Assert.True(IsRejected(changed), $"第 {i} 個位元組改變後沒有被發現");
        }
    }

    [Fact]
    public void 任何長度的截斷與多出的內容都會被拒絕()
    {
        var file = Encrypt(Content(300));

        Assert.All(Enumerable.Range(0, file.Length), length => Assert.True(IsRejected(file[..length]), $"只剩 {length} 個位元組"));
        Assert.True(IsRejected([.. file, 0]));
    }

    /// <summary>每一塊本身都是完整的，但順序或數量不對。</summary>
    [Fact]
    public void 區塊對調或少一塊都會被拒絕()
    {
        var file = Encrypt(Content(3 * BackupFormat.BlockSize));
        var header = file[..BackupFormat.HeaderSize];
        var blocks = file[BackupFormat.HeaderSize..].Chunk(BackupFormat.SealedBlockSize).ToList();
        Assert.Equal(3, blocks.Count);

        Assert.True(IsRejected([.. header, .. blocks[1], .. blocks[0], .. blocks[2]]));
        Assert.True(IsRejected([.. header, .. blocks[0], .. blocks[1]]));
        Assert.True(IsRejected([.. header, .. blocks[0], .. blocks[2]]));
        Assert.False(IsRejected([.. header, .. blocks[0], .. blocks[1], .. blocks[2]]));
    }

    [Fact]
    public void 相同內容每次加密的結果都不同()
    {
        var content = Content(300);
        Assert.NotEqual(Encrypt(content)[BackupFormat.HeaderSize..], Encrypt(content)[BackupFormat.HeaderSize..]);
    }

    /// <summary>檔案要求的計算次數太大時不可照做，否則程式會像當掉一樣。</summary>
    [Fact]
    public void 不合理的計算次數不會執行()
    {
        var file = Encrypt(Content(10));
        BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(25), int.MaxValue);

        var exception = Assert.Throws<StorageException>(() => new DecryptingStream(new MemoryStream(file), (_, _) => throw new InvalidOperationException("不應該計算")));

        Assert.Equal(StorageError.BackupDamaged, exception.Error);
    }

    [Fact]
    public void 較新的加密格式說明要更新()
    {
        var file = Encrypt(Content(10));
        file[8]++;

        Assert.Equal(StorageError.BackupNewer, Assert.Throws<StorageException>(() => Open(file)).Error);
    }

    /// <summary>é 有兩種 Unicode 寫法，看起來相同。</summary>
    [Fact]
    public void 不同電腦輸入的同一個密碼得到相同的金鑰()
    {
        var salt = new byte[16];
        Assert.Equal(BackupKey.Derive("caf\u00e9密碼", salt, 1_000), BackupKey.Derive("cafe\u0301密碼", salt, 1_000));
    }

    private static byte[] Content(int size)
    {
        var content = new byte[size];
        new Random(20261225).NextBytes(content);
        return content;
    }

    private static byte[] Encrypt(byte[] content)
    {
        using var target = new MemoryStream();
        using (var stream = new EncryptingStream(target, Key))
        {
            stream.Write(content);
            stream.Complete();
        }

        return target.ToArray();
    }

    /// <summary>鹽或次數被改變時，由密碼算出的金鑰就會不同。</summary>
    private static DecryptingStream Open(byte[] file) => new(
        new MemoryStream(file), (salt, iterations) => salt.AsSpan().SequenceEqual(Key.Salt) && iterations == Key.Iterations ? Key.Secret : new byte[32]);

    private static bool IsRejected(byte[] file)
    {
        try
        {
            using var stream = Open(file);
            stream.Verify();
            return false;
        }
        catch (StorageException)
        {
            return true;
        }
    }

    private static byte[] ReadAll(Stream stream)
    {
        using var target = new MemoryStream();
        stream.Position = 0;
        stream.CopyTo(target);
        return target.ToArray();
    }
}
