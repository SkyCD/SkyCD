using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Metadata;
using Avalonia.VisualTree;

namespace SkyCD.UI.Controls.Inputs;

/// <summary>A text field with a top-left label and an anchored tooltip.</summary>
public partial class LabeledInput : UserControl
{
    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<LabeledInput, string?>(nameof(Label));

    public static readonly StyledProperty<string?> TooltipProperty =
        AvaloniaProperty.Register<LabeledInput, string?>(nameof(Tooltip));

    public static readonly StyledProperty<LabeledTextBoxState> StateProperty =
        AvaloniaProperty.Register<LabeledInput, LabeledTextBoxState>(nameof(State), LabeledTextBoxState.Normal);

    public static readonly StyledProperty<Control?> EditorProperty =
        AvaloniaProperty.Register<LabeledInput, Control?>(nameof(Editor));

    public static readonly StyledProperty<Control?> ActionProperty =
        AvaloniaProperty.Register<LabeledInput, Control?>(nameof(Action));

    public static IValueConverter ErrorStateFromTooltip { get; } =
        new FuncValueConverter<string, LabeledTextBoxState>(
            tooltip => string.IsNullOrEmpty(tooltip) ? LabeledTextBoxState.Normal : LabeledTextBoxState.Error);

    private bool inViewport;
    private IDisposable? nameBinding;
    private IDisposable? helpBinding;

    public LabeledInput()
    {
        InitializeComponent();

        FeedbackPopup.CustomPopupPlacementCallback = PositionFeedback;
        FeedbackCallout.Classes.Add("normal");
        EffectiveViewportChanged += (_, args) =>
        {
            inViewport = args.EffectiveViewport.Intersects(new Rect(Bounds.Size));
            UpdateFeedbackPopup();
        };
        LayoutUpdated += (_, _) => UpdateFeedbackPopup();
        AttachedToVisualTree += (_, _) =>
        {
            // Wizard pages can attach visually before their presenters join a logical tree.
            if (EditorHost.Child is null && EditorHost.Content is Control)
            {
                EditorHost.UpdateChild();
            }
        };
        DetachedFromVisualTree += (_, _) =>
        {
            inViewport = false;
            FeedbackPopup.IsOpen = false;
        };
    }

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

    [Content]
    public Control? Editor
    {
        get => GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }

    public Control? Action
    {
        get => GetValue(ActionProperty);
        set => SetValue(ActionProperty, value);
    }

    internal Control? PopupAnchorControl
    {
        get => FeedbackPopup.PlacementTarget;
        set => FeedbackPopup.PlacementTarget = value;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == EditorProperty)
        {
            nameBinding?.Dispose();
            helpBinding?.Dispose();
            if (change.OldValue is Control previous)
            {
                previous.Classes.Remove("invalid");
                previous.Classes.Remove("warning");
            }

            nameBinding = Editor?.Bind(AutomationProperties.NameProperty, this.GetObservable(LabelProperty), BindingPriority.Style);
            helpBinding = Editor?.Bind(AutomationProperties.HelpTextProperty, this.GetObservable(TooltipProperty), BindingPriority.Style);
        }

        if (change.Property == EditorProperty || change.Property == StateProperty)
        {
            UpdateStateClasses();
        }

        if (change.Property == EditorProperty || change.Property == TooltipProperty)
        {
            UpdateFeedbackPopup();
        }
    }

    private void PositionFeedback(CustomPopupPlacement placement)
    {
        var labelEnd = new Point(FieldLabel.Bounds.Width + FieldLabel.Margin.Right, FieldLabel.Bounds.Height);
        var target = placement.Target;
        var labelEndInTarget = FieldLabel.TranslatePoint(labelEnd, target) ?? default;
        var horizontalOffset = Math.Max(0, labelEndInTarget.X + placement.PopupSize.Width - target.Bounds.Width);

        placement.Anchor = PopupAnchor.TopRight;
        placement.Gravity = PopupGravity.TopLeft;
        placement.ConstraintAdjustment = PopupPositionerConstraintAdjustment.None;
        placement.Offset = new(horizontalOffset, labelEndInTarget.Y);
    }

    private void UpdateFeedbackPopup()
    {
        if (FeedbackPopup is { } popup)
        {
            popup.IsOpen = (Editor is not null || PopupAnchorControl != EditorHost) && inViewport && IsEffectivelyVisible &&
                           this.IsAttachedToVisualTree() && !string.IsNullOrEmpty(Tooltip);
        }
    }

    private void UpdateStateClasses()
    {
        Editor?.Classes.Set("invalid", State == LabeledTextBoxState.Error);
        Editor?.Classes.Set("warning", State == LabeledTextBoxState.Warning);
        FeedbackCallout?.Classes.Set("warning", State == LabeledTextBoxState.Warning);
        FeedbackCallout?.Classes.Set("normal", State == LabeledTextBoxState.Normal);
    }
}
