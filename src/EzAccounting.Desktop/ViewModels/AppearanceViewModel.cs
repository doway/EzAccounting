using Avalonia.Styling;
using CommunityToolkit.Mvvm.ComponentModel;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

/// <summary>外觀的選擇，「公司」頁與選單列共用。改變時立即套用到所有視窗並記住。</summary>
public sealed partial class AppearanceViewModel : ObservableObject
{
    private readonly AppearanceSettings _settings;

    /// <summary>建立時就套用上次的選擇，要在視窗出現前建立，否則會先閃過另一種外觀。</summary>
    public AppearanceViewModel(AppearanceSettings settings)
    {
        _settings = settings;
        Selected = settings.Load();
        Apply();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSystem), nameof(IsLight), nameof(IsDark))]
    public partial Appearance Selected { get; private set; }

    /// <summary>沒有記住時的說明；正常時為 null。</summary>
    [ObservableProperty]
    public partial string? Message { get; private set; }

    public bool IsSystem
    {
        get => Selected == Appearance.System;
        set => Select(value, Appearance.System);
    }

    public bool IsLight
    {
        get => Selected == Appearance.Light;
        set => Select(value, Appearance.Light);
    }

    public bool IsDark
    {
        get => Selected == Appearance.Dark;
        set => Select(value, Appearance.Dark);
    }

    /// <param name="isSelected">其他選項被取消選取時為 false，不必處理。</param>
    private void Select(bool isSelected, Appearance appearance)
    {
        if (!isSelected || appearance == Selected)
        {
            return;
        }

        Selected = appearance;
        Apply();
        try
        {
            _settings.Save(appearance);
            Message = null;
        }
        catch (UserErrorException exception)
        {
            Message = exception.Message;
        }
    }

    private void Apply() => Avalonia.Application.Current!.RequestedThemeVariant = Selected switch
    {
        Appearance.Light => ThemeVariant.Light,
        Appearance.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default,
    };
}
