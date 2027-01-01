using System.Security.Cryptography;
using EzAccounting.Core;

namespace EzAccounting.Data;

public sealed record StoredAttachment(Ulid Id, string FileName, long Size);

/// <summary>
/// 附件。檔案放在資料庫旁的 <c>Attachments</c>，以內容的 SHA-256 命名並設為唯讀；資料庫只記原檔名與指紋。
/// </summary>
public sealed class AttachmentStore
{
    public const string DirectoryName = "Attachments";

    public const long MaxSize = 50L * 1024 * 1024;

    private readonly LedgerDatabase _database;

    internal AttachmentStore(LedgerDatabase database)
    {
        _database = database;
        FolderPath = Path.Combine(Path.GetDirectoryName(database.Path)!, DirectoryName);
    }

    /// <summary>可以附加的副檔名，小寫、不含點。</summary>
    public static IReadOnlyList<string> Extensions { get; } = ["pdf", "jpg", "jpeg", "png", "heic"];

    public string FolderPath { get; }

    public IReadOnlyList<StoredAttachment> ListForDocument(Ulid documentId) => _database.Read(connection => connection.Query(
        "SELECT id, file_name, byte_size FROM attachment WHERE document_id = $id AND removed_at_utc IS NULL ORDER BY id",
        reader => new StoredAttachment(reader.GetUlid(0), reader.GetString(1), reader.GetInt64(2)), ("$id", documentId)));

    /// <summary>某一期營業稅的收執聯與繳款證明。</summary>
    public IReadOnlyList<StoredAttachment> ListForFiling(AccountingMonth period) => _database.Read(connection => connection.Query(
        "SELECT id, file_name, byte_size FROM attachment WHERE filing_period = $period AND removed_at_utc IS NULL ORDER BY id",
        reader => new StoredAttachment(reader.GetUlid(0), reader.GetString(1), reader.GetInt64(2)), ("$period", period)));

    /// <summary>已經有收執聯或繳款證明的期別。</summary>
    public IReadOnlySet<AccountingMonth> FilingPeriods() => _database.Read(connection => connection.Query(
        "SELECT DISTINCT filing_period FROM attachment WHERE filing_period IS NOT NULL AND removed_at_utc IS NULL",
        reader => AccountingMonth.Parse(reader.GetString(0)))).ToHashSet();

    public void AddToDocument(Ulid documentId, string sourcePath) => Add(documentId, filingPeriod: null, sourcePath);

    public void AddToFiling(AccountingMonth period, string sourcePath) => Add(documentId: null, period, sourcePath);

    /// <summary>複製檔案並登錄。先存檔再寫資料庫，失敗時最多留下沒有人使用的檔案。</summary>
    private void Add(Ulid? documentId, AccountingMonth? filingPeriod, string sourcePath)
    {
        var file = Import(sourcePath);
        _database.Write(connection => connection.Execute(
            """
            INSERT INTO attachment (id, document_id, filing_period, file_name, extension, sha256, byte_size, added_at_utc)
            VALUES ($id, $document, $period, $name, $extension, $hash, $size, $now)
            """,
            ("$id", Ulid.NewUlid()), ("$document", documentId), ("$period", filingPeriod), ("$name", file.Name), ("$extension", file.Extension),
            ("$hash", file.Hash), ("$size", file.Size), ("$now", _database.TimeProvider.UtcText())));
    }

    /// <summary>標示移除，檔案仍保留。</summary>
    public void Remove(Ulid id) => _database.Write(connection => connection.Execute(
        "UPDATE attachment SET removed_at_utc = $now WHERE id = $id", ("$id", id), ("$now", _database.TimeProvider.UtcText())));

    /// <summary>取得檔案路徑，並確認內容和登錄時相同。</summary>
    /// <exception cref="StorageException">檔案不見或內容已改變。</exception>
    public string GetVerifiedPath(Ulid id)
    {
        var (hash, extension) = _database.Read(connection => connection.Query(
            "SELECT sha256, extension FROM attachment WHERE id = $id", reader => (reader.GetString(0), reader.GetString(1)), ("$id", id)))
            .SingleOrDefault();
        if (hash is null)
        {
            throw new StorageException(StorageError.AttachmentMissing, id.ToString());
        }

        var path = Path.Combine(FolderPath, $"{hash}.{extension}");
        if (!File.Exists(path))
        {
            throw new StorageException(StorageError.AttachmentMissing, path);
        }

        return Guard(() => Hash(path)) == hash ? path : throw new StorageException(StorageError.AttachmentChanged, path);
    }

    private (string Name, string Extension, string Hash, long Size) Import(string sourcePath) => Guard(() =>
    {
        var extension = Path.GetExtension(sourcePath).TrimStart('.').ToLowerInvariant();
        var size = new FileInfo(sourcePath).Length;
        if (!Extensions.Contains(extension))
        {
            throw new StorageException(StorageError.AttachmentTypeNotAllowed, extension);
        }

        if (size is 0 or > MaxSize)
        {
            throw new StorageException(StorageError.AttachmentSizeNotAllowed, $"{size}");
        }

        Directory.CreateDirectory(FolderPath);
        var partial = Path.Combine(FolderPath, $"{Ulid.NewUlid()}.partial");
        try
        {
            File.Copy(sourcePath, partial);
            AllowChanges(partial);

            // 以複製後的內容計算，來源檔案在複製途中被改也不會不一致
            var hash = Hash(partial);
            var target = Path.Combine(FolderPath, $"{hash}.{extension}");
            Place(partial, target, hash);
            return (Path.GetFileName(sourcePath), extension, hash, new FileInfo(target).Length);
        }
        finally
        {
            File.Delete(partial);
        }
    });

    /// <summary>把已確認內容的暫存檔移到正式位置並設為唯讀；已經有內容相同的檔案時不動它。</summary>
    internal static void Place(string partial, string target, string hash)
    {
        if (!File.Exists(target) || Hash(target) != hash)
        {
            if (File.Exists(target))
            {
                AllowChanges(target);
            }

            File.Move(partial, target, overwrite: true);
            File.SetAttributes(target, File.GetAttributes(target) | FileAttributes.ReadOnly);
        }
    }

    /// <summary>Windows 不能覆蓋或刪除唯讀的檔案，而且複製檔案時會一起複製唯讀屬性。</summary>
    private static void AllowChanges(string path) => File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);

    internal static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private static T Guard<T>(Func<T> action)
    {
        try
        {
            return action();
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new StorageException(StorageError.AttachmentMissing, exception.Message, exception);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new StorageException(StorageError.AttachmentFailed, exception.Message, exception);
        }
    }
}
