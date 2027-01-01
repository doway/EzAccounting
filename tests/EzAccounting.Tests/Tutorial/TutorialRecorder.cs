using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using EzAccounting.Application;
using EzAccounting.Tests.Desktop;

namespace EzAccounting.Tests.Tutorial;

/// <summary>
/// 依教學腳本操作真正的介面，並逐步記錄畫面、游標與標示位置。
/// 設定 <c>EZACCOUNTING_TUTORIAL_DIR</c> 時才會存成檔案，由 <c>docs/tutorial/compose.py</c> 合成影片；
/// 平常執行測試時只確認每個步驟都能完成，介面改動而腳本沒有跟著改時會失敗。
/// </summary>
public abstract class TutorialRecorder(string now, HostSystem host) : WindowTest(now)
{
    private const double FrameScale = 2;
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>教學影片用淺色；宣傳短片的畫面用深色，錄製時另外指定。</summary>
    private static ThemeVariant Theme { get; } =
        Environment.GetEnvironmentVariable("EZACCOUNTING_TUTORIAL_THEME") == "dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private readonly string? _output = Environment.GetEnvironmentVariable("EZACCOUNTING_TUTORIAL_DIR") is { Length: > 0 } directory ? directory : null;
    private readonly List<TutorialStep> _steps = [];
    private string _chapterDirectory = "";
    private TutorialChapter? _chapter;
    private TutorialStep? _step;
    private Window? _window;
    private Window? _main;
    private byte[]? _lastFrame;
    private int _frameCount;
    private double _time;
    private Point _cursor = new(520, 330);

    /// <summary>彈窗後面的主視窗畫面；操作主視窗時為 null。</summary>
    private (string File, Size Size)? _backdrop;

    /// <summary>
    /// 關帳後的訊息會顯示備份的完整位置。錄製時可以用 <c>EZACCOUNTING_TUTORIAL_DATA</c> 指定和實際使用時相同形式的位置，
    /// 影片才不會出現測試用的暫存資料夾；已經有檔案的資料夾不可使用，避免動到真正的帳務資料。
    /// </summary>
    protected override string DataDirectory => _dataDirectory ?? base.DataDirectory;

    private readonly string? _dataDirectory = NewDataDirectory(Environment.GetEnvironmentVariable("EZACCOUNTING_TUTORIAL_DATA"));

    private static string? NewDataDirectory(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        return Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any()
            ? throw new InvalidOperationException($"「{path}」已經有檔案，不可用來錄製。")
            : Directory.CreateDirectory(path).FullName;
    }

    /// <summary>錄製哪一種系統的版本；畫面與說明依它改變。</summary>
    protected HostSystem Host => host;

    protected Window Current => _window ?? throw new InvalidOperationException("還沒有指定要錄製的視窗。");

    /// <summary>之後的步驟都操作這個視窗；彈窗關閉後要切換回來。</summary>
    /// <param name="over">彈窗後面的主視窗。</param>
    protected void Use(Window window, Window? over = null)
    {
        _backdrop = null;
        if (over is not null && _output is not null)
        {
            Settle(over);
            _frameCount++;
            using var frame = over.CaptureRenderedFrame()!;
            using var file = File.Create(Path.Combine(_chapterDirectory, FrameName()));
            frame.Save(file, new PngBitmapEncoderOptions());
            _backdrop = (FrameName(), over.ClientSize);
        }

        (_window, _main) = (window, over ?? window);
        window.RequestedThemeVariant = Theme;
        window.SetRenderScaling(FrameScale);

        // 下拉清單預設是另一個視窗，擷取不到；改成畫在主視窗裡
        if (window.Styles.Count == 0)
        {
            window.Styles.Add(new Style(selector => selector.OfType<ComboBox>().Template().OfType<Popup>())
            {
                Setters = { new Avalonia.Styling.Setter(Popup.ShouldUseOverlayLayerProperty, true) },
            });
        }
    }

    protected void Chapter(int number, string title, params string[] sections)
    {
        FinishChapter();
        _chapter = new TutorialChapter(number, title, sections, _steps, host == HostSystem.Windows ? "windows" : null);
        if (_output is not null)
        {
            _chapterDirectory = Path.Combine(_output, string.Create(CultureInfo.InvariantCulture, $"chapter{number:00}"));
            if (Directory.Exists(_chapterDirectory))
            {
                Directory.Delete(_chapterDirectory, recursive: true);
            }

            Directory.CreateDirectory(_chapterDirectory);
        }
    }

    protected void FinishChapter()
    {
        if (_chapter is not null && _output is not null)
        {
            File.WriteAllText(Path.Combine(_chapterDirectory, "timeline.json"), JsonSerializer.Serialize(_chapter, Json));
        }

        _steps.Clear();
        (_chapter, _step, _lastFrame, _frameCount) = (null, null, null, 0);
    }

    /// <summary>一句旁白與這段期間的操作。</summary>
    /// <param name="section">章節裡的段落，從 1 開始。</param>
    /// <param name="caption">字幕，也是旁白的內容。</param>
    /// <param name="actions">依序執行；省略時只停留在目前的畫面。</param>
    protected async Task Say(int section, string caption, Func<Task>? actions = null)
    {
        _step = new TutorialStep(section, caption, []);
        _steps.Add(_step);
        _time = 0;
        if (_window is not null)
        {
            await CaptureAsync();
        }

        if (actions is not null)
        {
            await actions();
        }

        _step.Length = Math.Round(_time, 3);
    }

    /// <summary>沒有程式畫面時顯示的說明卡。</summary>
    protected Task Card(int section, string caption, TutorialCard card)
    {
        _step = new TutorialStep(section, caption, []) { Card = card };
        _steps.Add(_step);
        return Task.CompletedTask;
    }

    /// <summary>系統的檔案視窗不屬於本程式，擷取不到，所以用示意圖表示。</summary>
    protected async Task PickFile(string title, string button, string selected, params string[] items)
    {
        Add(new TutorialEvent("dialog") { Title = title, Button = button, Selected = selected, Items = items });
        await PauseAsync(2.2);
        Add(new TutorialEvent("dialogEnd"));
        await PauseAsync(0.3);
    }

    protected Task PauseAsync(double seconds)
    {
        _time += seconds;
        return Task.CompletedTask;
    }

    protected async Task MoveTo(Control control)
    {
        control.BringIntoView();
        await CaptureAsync();
        MoveCursor(Center(control));
    }

    /// <summary>用框線標示一個或數個控制項，這一步結束時消失。</summary>
    protected Task Highlight(params Control[] controls)
    {
        Add(new TutorialEvent("highlight") { Rect = Bounds(controls) });
        return PauseAsync(0.6);
    }

    protected async Task Press(Control control)
    {
        await MoveTo(control);
        Add(new TutorialEvent("highlight") { Rect = Bounds(control) });
        await PauseAsync(0.35);
        Add(new TutorialEvent("click") { X = _cursor.X, Y = _cursor.Y });
        await PauseAsync(0.12);
        var point = _cursor - Origin;
        Current.MouseMove(point);
        Current.MouseDown(point, MouseButton.Left);
        Current.MouseUp(point, MouseButton.Left);
        if (!Current.IsVisible && _main is not null)
        {
            Use(_main);         // 按下的是彈窗的「關閉」
        }

        await CaptureAsync();
        await PauseAsync(0.5);
    }

    protected Task Press(string name) => Press(Find<Button>(Current, name));

    /// <summary>標示按下會開啟系統檔案視窗的按鈕。測試環境沒有檔案視窗，所以不真的按，接著用 <see cref="PickFile"/> 示意。</summary>
    protected async Task PressToPickFile(string name)
    {
        var button = Find<Button>(Current, name);
        Assert.True(button.IsEffectivelyEnabled);
        await MoveTo(button);
        Add(new TutorialEvent("highlight") { Rect = Bounds(button) });
        await PauseAsync(0.35);
        Add(new TutorialEvent("click") { X = _cursor.X, Y = _cursor.Y });
        await PauseAsync(0.5);
    }

    protected async Task Enter(TextBox box, string text)
    {
        await Press(box);
        box.SelectAll();
        // 太長的內容分段輸入，避免畫面停在打字太久
        var size = Math.Max(1, text.Length / 14);
        for (var start = 0; start < text.Length; start += size)
        {
            Current.KeyTextInput(text.Substring(start, Math.Min(size, text.Length - start)));
            await CaptureAsync(settleMilliseconds: 0);
            await PauseAsync(0.075);
        }

        Assert.Equal(text, box.Text);
        await PauseAsync(0.25);
    }

    protected Task Enter(string name, string text) => Enter(Find<TextBox>(Current, name), text);

    protected Task EnterDate(string name, string date) => EnterDate(Find<CalendarDatePicker>(Current, name), date);

    protected async Task EnterDate(CalendarDatePicker picker, string date)
    {
        await Enter(picker.GetVisualDescendants().OfType<TextBox>().First(), date);
        Current.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await CaptureAsync();
        Assert.Equal(date, picker.SelectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    }

    /// <summary>打開下拉清單，再點選顯示文字相符的項目。</summary>
    protected async Task Pick<T>(ComboBox box, Func<T, bool> match)
    {
        await Press(box);
        Assert.True(box.IsDropDownOpen);
        var item = box.ItemsSource!.Cast<object>().First(value => value is T typed && match(typed));
        box.ScrollIntoView(item);
        await CaptureAsync();
        var container = box.ContainerFromItem(item);
        Assert.NotNull(container);
        await PauseAsync(0.35);
        MoveCursor(Center(container));
        Add(new TutorialEvent("click") { X = _cursor.X, Y = _cursor.Y });
        await PauseAsync(0.15);
        box.SelectedItem = item;
        box.IsDropDownOpen = false;
        await CaptureAsync();
        await PauseAsync(0.45);
    }

    protected Task Pick<T>(string name, Func<T, bool> match) => Pick(Find<ComboBox>(Current, name), match);

    /// <summary>點選清單裡的一列。</summary>
    protected async Task PickRow(ListBox list, object item)
    {
        list.ScrollIntoView(item);
        await CaptureAsync();
        await Press(list.ContainerFromItem(item)!);
        Assert.Equal(item, list.SelectedItem);
    }

    /// <summary>切換左側的頁面。</summary>
    protected Task OpenPage(string title)
    {
        var list = Find<ListBox>(Current, "PageList");
        return PickRow(list, list.ItemsSource!.Cast<EzAccounting.Desktop.PageViewModel>().Single(page => page.Title == title));
    }

    protected async Task ScrollTo(Control control)
    {
        if (control.FindAncestorOfType<ScrollViewer>() is not { } scroll)
        {
            return;
        }

        var target = Math.Clamp(
            scroll.Offset.Y + control.TranslatePoint(default, scroll)!.Value.Y - 24, 0, Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height));
        var start = scroll.Offset.Y;
        const int Frames = 12;
        for (var frame = 1; frame <= Frames; frame++)
        {
            var progress = 1 - Math.Pow(1 - (double)frame / Frames, 3);
            scroll.Offset = scroll.Offset.WithY(start + (target - start) * progress);
            await CaptureAsync(settleMilliseconds: 0);
            await PauseAsync(0.05);
        }

        await PauseAsync(0.3);
    }

    /// <summary>把目前的畫面記到時間軸；和上一張相同時略過。</summary>
    protected async Task CaptureAsync(int settleMilliseconds = 160)
    {
        Settle(Current);
        if (_output is null || _step is null)
        {
            return;
        }

        // 等按鈕、展開等動畫跑完，否則會拍到一半的顏色
        for (var waited = 0; waited < settleMilliseconds; waited += 40)
        {
            await Task.Delay(40);
            Settle(Current);
        }

        using var frame = Current.CaptureRenderedFrame()!;
        using var stream = new MemoryStream();
        frame.Save(stream, new PngBitmapEncoderOptions());
        var bytes = stream.ToArray();
        if (_lastFrame is null || !bytes.AsSpan().SequenceEqual(_lastFrame))
        {
            _lastFrame = bytes;
            _frameCount++;
            File.WriteAllBytes(Path.Combine(_chapterDirectory, FrameName()), bytes);
        }

        if (_step.Events.LastOrDefault(item => item.Kind == "frame")?.File != FrameName())
        {
            var size = _backdrop?.Size ?? Current.ClientSize;
            Add(new TutorialEvent("frame")
            {
                File = FrameName(), Width = size.Width, Height = size.Height, Window = _backdrop is null ? Current.Title : null, Backdrop = _backdrop?.File,
                Rect = _backdrop is null ? null : [Origin.X, Origin.Y, Current.ClientSize.Width, Current.ClientSize.Height], Title = _backdrop is null ? null : Current.Title,
            });
        }
    }

    private string FrameName() => string.Create(CultureInfo.InvariantCulture, $"{_frameCount:0000}.png");

    private void MoveCursor(Point target)
    {
        var distance = Math.Sqrt(Math.Pow(target.X - _cursor.X, 2) + Math.Pow(target.Y - _cursor.Y, 2));
        if (distance < 2)
        {
            return;
        }

        var seconds = Math.Clamp(distance / 900, 0.3, 0.9);
        Add(new TutorialEvent("move") { X = target.X, Y = target.Y, Seconds = Math.Round(seconds, 3) });
        _cursor = target;
        _time += seconds;
    }

    private void Add(TutorialEvent item)
    {
        item.At = Math.Round(_time, 3);
        _step?.Events.Add(item);
    }

    /// <summary>彈窗左上角在主視窗裡的位置。</summary>
    private Point Origin => _backdrop is not { } backdrop ? default
        : new Point(Math.Round((backdrop.Size.Width - Current.ClientSize.Width) / 2), Math.Round((backdrop.Size.Height - Current.ClientSize.Height) / 2));

    private Point Center(Control control) => control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), Current)!.Value + Origin;

    private double[] Bounds(params Control[] controls)
    {
        Settle(Current);
        var rects = controls.Select(control => new Rect(control.TranslatePoint(default, Current)!.Value, control.Bounds.Size)).ToList();
        var all = rects.Aggregate((left, right) => left.Union(right)).Intersect(new Rect(Current.ClientSize)).Translate(Origin);
        return [Math.Round(all.X, 1), Math.Round(all.Y, 1), Math.Round(all.Width, 1), Math.Round(all.Height, 1)];
    }
}

/// <param name="Platform">視窗外框的樣子；省略時是 Mac。</param>
public sealed record TutorialChapter(int Number, string Title, IReadOnlyList<string> Sections, IReadOnlyList<TutorialStep> Steps, string? Platform);

public sealed record TutorialStep(int Section, string Caption, List<TutorialEvent> Events)
{
    public double Length { get; set; }

    public TutorialCard? Card { get; init; }
}

/// <param name="Heading">標題。</param>
/// <param name="Lines">逐條說明。</param>
/// <param name="Notice">例如「依官方說明整理，未實際操作」。</param>
public sealed record TutorialCard(string Heading, IReadOnlyList<string> Lines, string? Notice = null)
{
    /// <summary>流程圖的節點，由左到右。</summary>
    public IReadOnlyList<string>? Flow { get; init; }

    /// <summary>目前說明到流程圖的哪一個節點，從 0 開始。</summary>
    public int? Active { get; init; }
}

public sealed record TutorialEvent(string Kind)
{
    public double At { get; set; }

    public string? File { get; init; }

    public string? Window { get; init; }

    /// <summary>彈窗後面的主視窗畫面，彈窗的位置在 <see cref="Rect"/>。</summary>
    public string? Backdrop { get; init; }

    public double? Width { get; init; }

    public double? Height { get; init; }

    public double? X { get; init; }

    public double? Y { get; init; }

    public double? Seconds { get; init; }

    public double[]? Rect { get; init; }

    public string? Title { get; init; }

    public string? Button { get; init; }

    public string? Selected { get; init; }

    public IReadOnlyList<string>? Items { get; init; }
}
