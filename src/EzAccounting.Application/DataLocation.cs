namespace EzAccounting.Application;

/// <summary>資料存放的位置。開發與測試可用環境變數改到別處，避免碰觸正式資料。</summary>
public sealed record DataLocation(string Directory, bool IsCustom)
{
    public const string EnvironmentVariable = "EZACCOUNTING_DATA_DIR";

    public static DataLocation FromEnvironment() => Resolve(Environment.GetEnvironmentVariable(EnvironmentVariable));

    internal static DataLocation Resolve(string? customDirectory) =>
        string.IsNullOrWhiteSpace(customDirectory)
            ? new DataLocation(
                Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify),
                    "EzAccounting"),
                IsCustom: false)
            : new DataLocation(customDirectory, IsCustom: true);
}
