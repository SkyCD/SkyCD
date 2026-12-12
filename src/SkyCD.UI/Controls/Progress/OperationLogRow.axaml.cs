using Avalonia;
using Avalonia.Controls;

namespace SkyCD.UI.Controls.Progress;

/// <summary>Displays the timestamp, severity and message for one log entry.</summary>
public sealed partial class OperationLogRow : UserControl
{
    public static readonly StyledProperty<string?> TimestampProperty =
        AvaloniaProperty.Register<OperationLogRow, string?>(nameof(Timestamp));

    public static readonly StyledProperty<string?> SeverityGlyphProperty =
        AvaloniaProperty.Register<OperationLogRow, string?>(nameof(SeverityGlyph));

    public static readonly StyledProperty<string?> SeverityNameProperty =
        AvaloniaProperty.Register<OperationLogRow, string?>(nameof(SeverityName));

    public static readonly StyledProperty<string?> MessageProperty =
        AvaloniaProperty.Register<OperationLogRow, string?>(nameof(Message));

    public OperationLogRow() => InitializeComponent();

    /// <summary>Compact clock text, without brackets.</summary>
    public string? Timestamp
    {
        get => GetValue(TimestampProperty);
        set => SetValue(TimestampProperty, value);
    }

    public string? SeverityGlyph
    {
        get => GetValue(SeverityGlyphProperty);
        set => SetValue(SeverityGlyphProperty, value);
    }

    /// <summary>Localized severity name for assistive technology.</summary>
    public string? SeverityName
    {
        get => GetValue(SeverityNameProperty);
        set => SetValue(SeverityNameProperty, value);
    }

    public string? Message
    {
        get => GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }
}
