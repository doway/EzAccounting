using Avalonia;
using Avalonia.Controls;

namespace EzAccounting.Desktop;

/// <summary>分錄表：科目、借方、貸方。</summary>
public partial class LinesView : UserControl
{
    public static readonly StyledProperty<IReadOnlyList<LineDisplay>?> LinesProperty =
        AvaloniaProperty.Register<LinesView, IReadOnlyList<LineDisplay>?>(nameof(Lines));

    public LinesView() => InitializeComponent();

    public IReadOnlyList<LineDisplay>? Lines
    {
        get => GetValue(LinesProperty);
        set => SetValue(LinesProperty, value);
    }
}
