using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace EzAccounting.Data;

/// <summary>由備份密碼算出的金鑰。保存它就能自動備份，不必保存密碼。</summary>
public sealed record BackupKey(byte[] Salt, int Iterations, byte[] Secret)
{
    internal const int SaltSize = 16;

    public static BackupKey Create(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        return new BackupKey(salt, BackupFormat.DefaultIterations, Derive(password, salt, BackupFormat.DefaultIterations));
    }

    /// <summary>先統一 Unicode 的寫法，不同電腦輸入的同一個密碼才會得到相同的金鑰。</summary>
    internal static byte[] Derive(string password, byte[] salt, int iterations) => Rfc2898DeriveBytes.Pbkdf2(
        password.Normalize(NormalizationForm.FormC), salt, iterations, HashAlgorithmName.SHA256, BackupFormat.KeySize);
}

/// <summary>加密備份檔的格式，見 specs/007-backup-restore/data-model.md。</summary>
internal static class BackupFormat
{
    public const int DefaultIterations = 600_000;
    public const int KeySize = 32;
    public const int NonceSize = 12;
    public const int TagSize = 16;
    public const int BlockSize = 1024 * 1024;
    public const int SealedBlockSize = BlockSize + TagSize;

    /// <summary>金鑰以外的檔頭，也參與驗證。</summary>
    public const int PrefixSize = 8 + 1 + BackupKey.SaltSize + 4 + NonceSize;
    public const int HeaderSize = PrefixSize + KeySize + TagSize;

    public const byte Version = 1;

    public static ReadOnlySpan<byte> Magic => "EZBACKUP"u8;

    /// <summary>區塊編號與是否為最後一塊都放進 nonce，區塊被對調或截斷時驗證就會失敗。</summary>
    public static void WriteBlockNonce(Span<byte> nonce, long index, bool isLast)
    {
        nonce.Clear();
        nonce[0] = isLast ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteInt64BigEndian(nonce[4..], index);
    }
}

/// <summary>邊寫邊加密。必須呼叫 <see cref="Complete"/>，沒有最後一塊的檔案會被當成不完整。</summary>
internal sealed class EncryptingStream : Stream
{
    private readonly Stream _target;
    private readonly AesGcm _cipher;
    private readonly byte[] _plain = new byte[BackupFormat.BlockSize];
    private readonly byte[] _sealed = new byte[BackupFormat.SealedBlockSize];
    private int _count;
    private long _index;

    public EncryptingStream(Stream target, BackupKey key)
    {
        _target = target;
        var header = new byte[BackupFormat.HeaderSize];
        BackupFormat.Magic.CopyTo(header);
        header[8] = BackupFormat.Version;
        key.Salt.CopyTo(header, 9);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(25), key.Iterations);
        var nonce = header.AsSpan(29, BackupFormat.NonceSize);
        RandomNumberGenerator.Fill(nonce);

        // 每個檔案用自己的隨機金鑰，區塊編號當 nonce 就不會重複
        var fileKey = RandomNumberGenerator.GetBytes(BackupFormat.KeySize);
        using (var wrap = new AesGcm(key.Secret, BackupFormat.TagSize))
        {
            wrap.Encrypt(
                nonce, fileKey, header.AsSpan(BackupFormat.PrefixSize, BackupFormat.KeySize),
                header.AsSpan(BackupFormat.PrefixSize + BackupFormat.KeySize), header.AsSpan(0, BackupFormat.PrefixSize));
        }

        _cipher = new AesGcm(fileKey, BackupFormat.TagSize);
        target.Write(header);
    }

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        while (buffer.Length > 0)
        {
            if (_count == _plain.Length)
            {
                Seal(isLast: false);
            }

            var length = Math.Min(buffer.Length, _plain.Length - _count);
            buffer[..length].CopyTo(_plain.AsSpan(_count));
            _count += length;
            buffer = buffer[length..];
        }
    }

    public void Complete() => Seal(isLast: true);

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cipher.Dispose();
        }

        base.Dispose(disposing);
    }

    private void Seal(bool isLast)
    {
        Span<byte> nonce = stackalloc byte[BackupFormat.NonceSize];
        BackupFormat.WriteBlockNonce(nonce, _index++, isLast);
        _cipher.Encrypt(nonce, _plain.AsSpan(0, _count), _sealed.AsSpan(0, _count), _sealed.AsSpan(_count, BackupFormat.TagSize));
        _target.Write(_sealed, 0, _count + BackupFormat.TagSize);
        _count = 0;
    }
}

/// <summary>讀取加密的備份，可以跳到任何位置，不必先把內容解密到磁碟。</summary>
internal sealed class DecryptingStream : Stream
{
    private readonly Stream _source;
    private readonly AesGcm _cipher;
    private readonly long _blockCount;
    private readonly byte[] _sealed = new byte[BackupFormat.SealedBlockSize];
    private readonly byte[] _plain = new byte[BackupFormat.BlockSize];
    private long _current = -1;
    private int _currentLength;

    /// <param name="derive">由檔案內的鹽與次數取得金鑰。</param>
    /// <exception cref="StorageException">不是可以解開的備份檔，或金鑰不符。</exception>
    public DecryptingStream(Stream source, Func<byte[], int, byte[]> derive)
    {
        _source = source;
        var header = new byte[BackupFormat.HeaderSize];
        var sealedLength = source.Length - BackupFormat.HeaderSize;
        if (sealedLength < BackupFormat.TagSize)
        {
            throw new StorageException(StorageError.BackupDamaged, $"檔案只有 {source.Length} 個位元組");
        }

        source.Position = 0;
        source.ReadExactly(header);
        if (!header.AsSpan(0, 8).SequenceEqual(BackupFormat.Magic))
        {
            throw new StorageException(StorageError.BackupInvalid, "檔頭不符");
        }

        if (header[8] != BackupFormat.Version)
        {
            throw new StorageException(header[8] > BackupFormat.Version ? StorageError.BackupNewer : StorageError.BackupDamaged, $"加密格式 {header[8]}");
        }

        // 次數來自檔案，太大時會讓程式像當掉一樣
        var iterations = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(25));
        if (iterations is < 100_000 or > 10_000_000)
        {
            throw new StorageException(StorageError.BackupDamaged, $"次數 {iterations}");
        }

        var fileKey = new byte[BackupFormat.KeySize];
        using (var wrap = new AesGcm(derive(header[9..25], iterations), BackupFormat.TagSize))
        {
            try
            {
                wrap.Decrypt(
                    header.AsSpan(29, BackupFormat.NonceSize), header.AsSpan(BackupFormat.PrefixSize, BackupFormat.KeySize),
                    header.AsSpan(BackupFormat.PrefixSize + BackupFormat.KeySize), fileKey, header.AsSpan(0, BackupFormat.PrefixSize));
            }
            catch (CryptographicException exception)
            {
                throw new StorageException(StorageError.BackupPasswordWrong, exception.Message, exception);
            }
        }

        _cipher = new AesGcm(fileKey, BackupFormat.TagSize);
        _blockCount = (sealedLength + BackupFormat.SealedBlockSize - 1) / BackupFormat.SealedBlockSize;
        Length = sealedLength - (_blockCount * BackupFormat.TagSize);
    }

    public override bool CanRead => true;

    public override bool CanSeek => true;

    public override bool CanWrite => false;

    public override long Length { get; }

    public override long Position { get; set; }

    /// <summary>確認每一塊都沒有被改變。只讀部分內容時不會發現其他地方的損毀。</summary>
    public void Verify()
    {
        for (var index = 0L; index < _blockCount; index++)
        {
            Load(index);
        }
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        if (Position >= Length || buffer.Length == 0)
        {
            return 0;
        }

        Load(Position / BackupFormat.BlockSize);
        var start = (int)(Position % BackupFormat.BlockSize);
        var length = Math.Min(buffer.Length, _currentLength - start);
        _plain.AsSpan(start, length).CopyTo(buffer);
        Position += length;
        return length;
    }

    public override long Seek(long offset, SeekOrigin origin) => Position = offset + origin switch
    {
        SeekOrigin.Begin => 0,
        SeekOrigin.Current => Position,
        _ => Length,
    };

    public override void Flush()
    {
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cipher.Dispose();
            _source.Dispose();
        }

        base.Dispose(disposing);
    }

    private void Load(long index)
    {
        if (index == _current)
        {
            return;
        }

        _current = -1;
        _source.Position = BackupFormat.HeaderSize + (index * BackupFormat.SealedBlockSize);
        var length = _source.ReadAtLeast(_sealed, _sealed.Length, throwOnEndOfStream: false) - BackupFormat.TagSize;
        if (length < 0)
        {
            throw new StorageException(StorageError.BackupDamaged, $"第 {index} 塊不完整");
        }

        Span<byte> nonce = stackalloc byte[BackupFormat.NonceSize];
        BackupFormat.WriteBlockNonce(nonce, index, isLast: index == _blockCount - 1);
        try
        {
            _cipher.Decrypt(nonce, _sealed.AsSpan(0, length), _sealed.AsSpan(length, BackupFormat.TagSize), _plain.AsSpan(0, length));
        }
        catch (CryptographicException exception)
        {
            throw new StorageException(StorageError.BackupDamaged, $"第 {index} 塊驗證失敗", exception);
        }

        (_current, _currentLength) = (index, length);
    }
}
