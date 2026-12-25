namespace EzAccounting.Data;

/// <summary>資料庫無法就緒的原因。每一種在應用服務層都有對應的中文說明。</summary>
public enum DatabaseStartupError
{
    AccessDenied,
    DiskFull,
    Corrupt,
    NotThisApplication,
    NewerVersion,
    ScriptChanged,
    Busy,
    BackupFailed,
    MigrationFailed,
}

public sealed class DatabaseStartupException(DatabaseStartupError error, string detail, Exception? inner = null)
    : Exception(detail, inner)
{
    public DatabaseStartupError Error { get; } = error;
}
