using Avalonia;
using Avalonia.Controls;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

/// <summary>操作手冊與教學影片的連結。主畫面、「開始使用」與「關於」共用，網址只寫在這裡。</summary>
public partial class HelpLinks : StackPanel
{
    public static readonly StyledProperty<HostSystem> HostProperty =
        AvaloniaProperty.Register<HelpLinks, HostSystem>(nameof(Host), CurrentSystem.Host);

    public HelpLinks()
    {
        InitializeComponent();
        ShowVideo();
    }

    /// <summary>兩種系統各有一支教學影片。</summary>
    public HostSystem Host
    {
        get => GetValue(HostProperty);
        set => SetValue(HostProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == HostProperty)
        {
            ShowVideo();
        }
    }

    private void ShowVideo() => VideoLink.NavigateUri = new Uri(Host == HostSystem.Windows
        ? "https://www.youtube.com/watch?v=6Z5QsY2J8ao"
        : "https://www.youtube.com/watch?v=O2FMokQhqU4");
}
