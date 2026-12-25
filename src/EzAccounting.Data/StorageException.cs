namespace EzAccounting.Data;

public enum StorageError
{
    Busy,
    DiskFull,
    AccessDenied,
    Corrupt,
    BackupFailed,
    AttachmentMissing,
    AttachmentChanged,
    AttachmentTypeNotAllowed,
    AttachmentSizeNotAllowed,
    AttachmentFailed,
    BackupFolderMissing,
    BackupWriteFailed,
    BackupUnreadable,
    BackupInvalid,
    BackupDamaged,
    BackupPasswordWrong,
    BackupNewer,
    BackupEmpty,
    RestoreFailed,
    Unexpected,
}

/// <summary>和會計規則無關的存取失敗，例如磁碟空間不足。發生時整個操作都不生效。</summary>
public sealed class StorageException(StorageError error, string message, Exception? inner = null) : Exception(message, inner)
{
    public StorageError Error { get; } = error;
}
