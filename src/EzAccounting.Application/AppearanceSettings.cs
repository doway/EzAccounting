using System.Text.Json;
using System.Text.Json.Serialization;

namespace EzAccounting.Application;

public enum Appearance
{
    /// <summary>跟隨系統。</summary>
    System,
    Light,
    Dark,
}

/// <summary>這台電腦的外觀設定，存在資料資料夾，不放進備份。不需要資料庫，視窗出現前就能讀取。</summary>
public sealed class AppearanceSettings
{
    private const string FileName = "appearance.json";

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    private readonly string _path;

    internal AppearanceSettings(DataLocation location) => _path = Path.Combine(location.Directory, FileName);

    /// <summary>還沒選過，或讀不出來時跟隨系統：外觀不對比無法開啟程式好。</summary>
    public Appearance Load()
    {
        try
        {
            return JsonSerializer.Deserialize<Settings>(File.ReadAllBytes(_path), Json)?.Appearance ?? Appearance.System;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return Appearance.System;
        }
    }

    public void Save(Appearance appearance)
    {
        try
        {
            OutputFile.Replace(_path, JsonSerializer.SerializeToUtf8Bytes(new Settings(appearance), Json));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new UserErrorException("外觀已經改變，但沒有記住，下次開啟時會恢復。請確認磁碟空間足夠、資料夾可以寫入。", exception);
        }
    }

    private sealed record Settings(Appearance Appearance);
}
