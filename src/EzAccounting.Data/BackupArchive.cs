using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace EzAccounting.Data;

/// <summary>備份檔內的說明。只用來核對與提供人閱讀，還原時的內容以資料庫為準。</summary>
internal sealed record BackupManifest(
    int Format, string AppVersion, string Company, DateTimeOffset CreatedAt, BackupFile Database,
    IReadOnlyList<BackupFile> Attachments, IReadOnlyList<BackupFile> Missing);

/// <param name="Name">備份檔內的名稱。</param>
/// <param name="OriginalName">附件登錄時的檔名，沒有本程式時用來找檔案。</param>
internal sealed record BackupFile(string Name, string Sha256, long Size, string? OriginalName = null);

/// <summary>
/// 備份檔：一個 ZIP，內含說明、資料庫與附件；設定密碼時整個 ZIP 再加密。格式見 specs/007-backup-restore/data-model.md。
/// </summary>
internal static class BackupArchive
{
    public const string ManifestName = "manifest.json";

    private const int Format = 1;
    private const long MaxManifestSize = 64L * 1024 * 1024;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>寫到新的檔案並重新讀取核對。失敗時由呼叫端刪除檔案。</summary>
    /// <param name="databasePath">資料庫的副本，不是使用中的資料庫。</param>
    /// <returns>內容不見或已被改變、所以沒有放進備份的附件。</returns>
    public static IReadOnlyList<string> Write(
        string databasePath, string databaseHash, string attachmentFolder, string targetPath, BackupKey? key, string appVersion, DateTimeOffset now)
    {
        var (company, all) = ReadContent(databasePath);
        var sources = all.ToLookup(file => IsIntact(attachmentFolder, file));
        var manifest = new BackupManifest(
            Format, appVersion, company, now.ToUniversalTime(),
            new BackupFile(DatabaseInitializer.FileName, databaseHash, new FileInfo(databasePath).Length), [.. sources[true]], [.. sources[false]]);

        using (var file = new FileStream(targetPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            if (key is null)
            {
                WriteZip(file);
            }
            else
            {
                using var encrypting = new EncryptingStream(file, key);
                WriteZip(encrypting);
                encrypting.Complete();
            }

            file.Flush(flushToDisk: true);
        }

        Verify(targetPath, key);
        return [.. manifest.Missing.Select(file => file.OriginalName!)];

        void WriteZip(Stream target)
        {
            using var archive = new ZipArchive(target, ZipArchiveMode.Create, leaveOpen: true);
            using (var entry = archive.CreateEntry(ManifestName).Open())
            {
                JsonSerializer.Serialize(entry, manifest, Json);
            }

            AddFile(archive, manifest.Database.Name, databasePath, CompressionLevel.Optimal);
            foreach (var file in manifest.Attachments)
            {
                // PDF 與照片已經壓縮過，再壓縮只會變慢
                AddFile(archive, file.Name, Path.Combine(attachmentFolder, Path.GetFileName(file.Name)), CompressionLevel.NoCompression);
            }
        }
    }

    public static bool IsEncrypted(string path)
    {
        using var file = File.OpenRead(path);
        return HeaderOf(file).AsSpan().StartsWith(BackupFormat.Magic);
    }

    /// <summary>核對並取出資料庫與附件。</summary>
    /// <param name="databasePath">取出的資料庫要存放的位置。</param>
    /// <returns>說明；檔案本身就是 SQLite 資料庫時為 null。</returns>
    /// <exception cref="StorageException">不是備份檔、內容不符或密碼錯誤。</exception>
    public static BackupManifest? ExtractDatabase(string path, string? password, string databasePath)
    {
        using (var file = File.OpenRead(path))
        {
            if (HeaderOf(file).AsSpan().SequenceEqual("SQLite format 3\0"u8))
            {
                file.Position = 0;
                using var copy = new FileStream(databasePath, FileMode.CreateNew, FileAccess.Write);
                file.CopyTo(copy);

                // 直接選到還沒寫完就中斷的資料庫時，要連同復原用的檔案才完整
                if (File.Exists(path + "-journal"))
                {
                    File.Copy(path + "-journal", databasePath + "-journal");
                }

                return null;
            }
        }

        using var archive = Open(path, (salt, iterations) => BackupKey.Derive(password ?? "", salt, iterations));
        var manifest = ReadManifest(archive);
        using var target = new FileStream(databasePath, FileMode.CreateNew, FileAccess.Write);
        CopyVerified(archive, manifest.Database, target);
        return manifest;
    }

    /// <summary>取出一批附件。備份檔中沒有的略過。</summary>
    /// <returns>已取出的檔名。</returns>
    public static IReadOnlySet<string> ExtractAttachments(string path, string? password, IEnumerable<BackupFile> files, string targetFolder)
    {
        using var archive = Open(path, (salt, iterations) => BackupKey.Derive(password ?? "", salt, iterations));
        var extracted = new HashSet<string>();
        foreach (var file in files.Where(file => archive.GetEntry(file.Name) is not null))
        {
            using var target = new FileStream(Path.Combine(targetFolder, Path.GetFileName(file.Name)), FileMode.CreateNew, FileAccess.Write);
            CopyVerified(archive, file, target);
            extracted.Add(file.Name);
        }

        return extracted;
    }

    /// <summary>資料庫登錄過的每一個附件，包含已標示移除的；內容相同的只列一次。</summary>
    public static (string Company, IReadOnlyList<BackupFile> Attachments) ReadContent(string databasePath)
    {
        using var connection = DatabaseConnection.Open(databasePath, SqliteOpenMode.ReadOnly, TimeSpan.FromSeconds(10));
        return (
            CompanyStore.Find(connection)?.Name ?? "",
            connection.Query(
                "SELECT sha256, extension, byte_size, min(file_name) FROM attachment GROUP BY sha256, extension, byte_size ORDER BY sha256, extension",
                reader => new BackupFile(
                    $"{AttachmentStore.DirectoryName}/{reader.GetString(0)}.{reader.GetString(1)}", reader.GetString(0), reader.GetInt64(2), reader.GetString(3))));
    }

    public static bool IsIntact(string attachmentFolder, BackupFile file)
    {
        var path = Path.Combine(attachmentFolder, Path.GetFileName(file.Name));
        try
        {
            return File.Exists(path) && AttachmentStore.Hash(path) == file.Sha256;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // 讀不出來和不見一樣：一個壞掉的附件不應該讓其他資料都沒有備份
            return false;
        }
    }

    private static void Verify(string path, BackupKey? key)
    {
        using var archive = Open(path, (_, _) => key!.Secret);
        var manifest = ReadManifest(archive);
        foreach (var file in manifest.Attachments.Append(manifest.Database))
        {
            CopyVerified(archive, file, Stream.Null);
        }
    }

    private static ZipArchive Open(string path, Func<byte[], int, byte[]> derive)
    {
        Stream stream = File.OpenRead(path);
        try
        {
            var header = HeaderOf(stream).AsSpan();
            if (header.StartsWith(BackupFormat.Magic))
            {
                var decrypting = new DecryptingStream(stream, derive);
                stream = decrypting;
                decrypting.Verify();
            }
            else if (!header.StartsWith("PK\u0003\u0004"u8))
            {
                throw new StorageException(StorageError.BackupInvalid, "檔頭不符");
            }

            stream.Position = 0;
            return new ZipArchive(stream, ZipArchiveMode.Read);
        }
        catch (InvalidDataException exception)
        {
            stream.Dispose();
            throw new StorageException(StorageError.BackupDamaged, exception.Message, exception);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private static byte[] HeaderOf(Stream stream)
    {
        var header = new byte[16];
        stream.Position = 0;
        var length = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        return header[..length];
    }

    private static BackupManifest ReadManifest(ZipArchive archive)
    {
        var entry = archive.GetEntry(ManifestName) ?? throw new StorageException(StorageError.BackupInvalid, "沒有說明檔");
        try
        {
            using var content = new MemoryStream();
            using (var stream = entry.Open())
            {
                CopyLimited(stream, content, MaxManifestSize);
            }

            content.Position = 0;
            var manifest = JsonSerializer.Deserialize<BackupManifest>(content, Json);
            if (manifest is { Format: > Format })
            {
                throw new StorageException(StorageError.BackupNewer, $"備份格式 {manifest.Format}");
            }

            return manifest is { Format: Format, Database: { Name: DatabaseInitializer.FileName, Sha256: not null }, Attachments: not null, Missing: not null }
                ? manifest
                : throw new StorageException(StorageError.BackupDamaged, "說明檔不完整");
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException)
        {
            throw new StorageException(StorageError.BackupDamaged, exception.Message, exception);
        }
    }

    private static void AddFile(ZipArchive archive, string name, string path, CompressionLevel compression)
    {
        using var source = File.OpenRead(path);
        using var target = archive.CreateEntry(name, compression).Open();
        source.CopyTo(target);
    }

    /// <summary>ZIP 函式庫不會檢查內容是否改變，一定要自己核對指紋。</summary>
    private static void CopyVerified(ZipArchive archive, BackupFile file, Stream target)
    {
        var entry = archive.GetEntry(file.Name) ?? throw new StorageException(StorageError.BackupDamaged, $"缺少 {file.Name}");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        try
        {
            using var source = entry.Open();
            CopyLimited(source, target, file.Size, hash);
        }
        catch (InvalidDataException exception)
        {
            throw new StorageException(StorageError.BackupDamaged, $"{file.Name}：{exception.Message}", exception);
        }

        if (Convert.ToHexStringLower(hash.GetHashAndReset()) != file.Sha256)
        {
            throw new StorageException(StorageError.BackupDamaged, $"{file.Name} 的內容不符");
        }
    }

    /// <summary>檔案中記錄的大小不可信，超過預期就停止，避免寫滿磁碟。</summary>
    private static void CopyLimited(Stream source, Stream target, long limit, IncrementalHash? hash = null)
    {
        var buffer = new byte[81920];
        for (var total = 0L; source.Read(buffer) is > 0 and var length;)
        {
            total += length;
            if (total > limit)
            {
                throw new StorageException(StorageError.BackupDamaged, $"內容超過 {limit} 個位元組");
            }

            hash?.AppendData(buffer, 0, length);
            target.Write(buffer, 0, length);
        }
    }
}
