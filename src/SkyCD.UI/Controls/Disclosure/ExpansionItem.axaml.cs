using Avalonia;
using Avalonia.Controls;

namespace SkyCD.UI.Controls.Disclosure;

/// <summary>A full-row disclosure with a rotating chevron and optional action tooltip.</summary>
public partial class ExpansionItem : Expander
{
    public static readonly StyledProperty<string?> ToggleToolTipProperty =
        AvaloniaProperty.Register<ExpansionItem, string?>(nameof(ToggleToolTip));

    public ExpansionItem()
    {
        InitializeComponent();
    }

    public string? ToggleToolTip
    {
        get => GetValue(ToggleToolTipProperty);
        set => SetValue(ToggleToolTipProperty, value);
    }
}
