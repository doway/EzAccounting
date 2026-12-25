namespace EzAccounting.Application;

/// <summary>寫出使用者要的檔案。</summary>
internal static class OutputFile
{
    /// <summary>先寫到暫存檔再換名，中途失敗時不會留下只有一半的檔案，也不會弄壞原有的檔案。</summary>
    public static void Replace(string path, byte[] content)
    {
        var temporary = path + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, content);
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }
}
