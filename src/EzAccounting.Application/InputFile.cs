namespace EzAccounting.Application;

/// <summary>讀取使用者選擇的檔案。</summary>
internal static class InputFile
{
    private const int MaxSize = 20 * 1024 * 1024;

    /// <param name="name">例如「媒體申報檔」，用於說明。</param>
    public static byte[] Read(string path, string name)
    {
        try
        {
            return new FileInfo(path).Length <= MaxSize ? File.ReadAllBytes(path) : throw new UserErrorException($"檔案太大，不像是{name}。");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new UserErrorException("無法讀取檔案，請確認檔案還在而且可以開啟。", exception);
        }
    }
}
