using Avalonia;
using Avalonia.Controls;
using Avalonia.Metadata;

namespace SkyCD.UI.Controls.Inputs;

/// <summary>Displays a label above a vertical group of radio buttons.</summary>
public sealed partial class RadioChoiceGroup : UserControl
{
    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<RadioChoiceGroup, string?>(nameof(Label));

    public RadioChoiceGroup()
    {
        InitializeComponent();
    }

    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    /// <summary>Add radio buttons with their default GroupName to scope selection to this control.</summary>
    [Content]
    public Avalonia.Controls.Controls Options => OptionsPanel.Children;
}
