using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Markup.Xaml.MarkupExtensions;

namespace SkyCD.UI.Controls.Inputs;

/// <summary>A standard text box with a label and an anchored tooltip.</summary>
public sealed class LabeledTextBox : TextBox
{
    public static readonly StyledProperty<string?> LabelProperty =
        LabeledInput.LabelProperty.AddOwner<LabeledTextBox>();

    public static readonly StyledProperty<string?> TooltipProperty =
        LabeledInput.TooltipProperty.AddOwner<LabeledTextBox>();

    public static readonly StyledProperty<LabeledTextBoxState> StateProperty =
        LabeledInput.StateProperty.AddOwner<LabeledTextBox>();

    public static IValueConverter ErrorStateFromTooltip => LabeledInput.ErrorStateFromTooltip;

    static LabeledTextBox()
    {
        TemplateProperty.OverrideMetadata<LabeledTextBox>(
            new StyledPropertyMetadata<IControlTemplate?>(coerce: (_, template) =>
                template is null or LabeledTemplate ? template : new LabeledTemplate(template)));
    }

    public LabeledTextBox()
    {
        this.Bind(AutomationProperties.NameProperty, this.GetObservable(LabelProperty), BindingPriority.Style);
        this.Bind(AutomationProperties.HelpTextProperty, this.GetObservable(TooltipProperty), BindingPriority.Style);
    }

    protected override Type StyleKeyOverride => typeof(TextBox);

    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public string? Tooltip
    {
        get => GetValue(TooltipProperty);
        set => SetValue(TooltipProperty, value);
    }

    public LabeledTextBoxState State
    {
        get => GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == StateProperty)
        {
            Classes.Set("invalid", State == LabeledTextBoxState.Error);
            Classes.Set("warning", State == LabeledTextBoxState.Warning);
        }
    }

    // Preserve the active theme's editor and namescope, including the parts TextBox uses for input.
    private sealed class LabeledTemplate(IControlTemplate template) : IControlTemplate
    {
        public TemplateResult<Control>? Build(TemplatedControl param)
        {
            if (param is not LabeledTextBox owner || template.Build(param) is not { } result)
            {
                return null;
            }

            var (editor, nameScope) = result;
            var header = new LabeledInput { PopupAnchorControl = editor };
            header.Bind(LabeledInput.LabelProperty, owner.GetObservable(LabelProperty));
            header.Bind(LabeledInput.TooltipProperty, owner.GetObservable(TooltipProperty));
            header.Bind(LabeledInput.StateProperty, owner.GetObservable(StateProperty));

            var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
            grid.Bind(Grid.RowSpacingProperty, new DynamicResourceExtension("SkySpaceXs"));
            Grid.SetRow(editor, 1);
            grid.Children.Add(header);
            grid.Children.Add(editor);
            return new TemplateResult<Control>(grid, nameScope);
        }
    }
}
