using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Data;
using Avalonia.VisualTree;

namespace SkyCD.UI.Controls.Inputs;

/// <summary>A text field with a top-left label and inline validation feedback.</summary>
public partial class LabeledTextBox : UserControl
{
    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<LabeledTextBox, string?>(nameof(Label));

    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<LabeledTextBox, string?>(nameof(Text), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string?> ErrorProperty =
        AvaloniaProperty.Register<LabeledTextBox, string?>(nameof(Error));

    public static readonly StyledProperty<string?> WarningProperty =
        AvaloniaProperty.Register<LabeledTextBox, string?>(nameof(Warning));

    public static readonly StyledProperty<Control?> EditorProperty =
        AvaloniaProperty.Register<LabeledTextBox, Control?>(nameof(Editor));

    public static readonly StyledProperty<Control?> ActionProperty =
        AvaloniaProperty.Register<LabeledTextBox, Control?>(nameof(Action));

    public static readonly DirectProperty<LabeledTextBox, string?> FeedbackProperty =
        AvaloniaProperty.RegisterDirect<LabeledTextBox, string?>(nameof(Feedback), field => field.Feedback);

    public static readonly DirectProperty<LabeledTextBox, bool> IsWarningProperty =
        AvaloniaProperty.RegisterDirect<LabeledTextBox, bool>(nameof(IsWarning), field => field.IsWarning);

    private string? feedback;
    private bool isWarning;
    private bool inViewport;
    private IDisposable? nameBinding;
    private IDisposable? helpBinding;

    public LabeledTextBox()
    {
        InitializeComponent();

        var editor = new TextBox();
        editor.Bind(TextBox.TextProperty, new Binding(nameof(Text)) { Source = this, Mode = BindingMode.TwoWay });
        SetCurrentValue(EditorProperty, editor);

        FeedbackPopup.CustomPopupPlacementCallback = PositionFeedback;
        EffectiveViewportChanged += (_, args) =>
        {
            inViewport = args.EffectiveViewport.Intersects(new Rect(Bounds.Size));
            UpdateFeedbackPopup();
        };
        LayoutUpdated += (_, _) => UpdateFeedbackPopup();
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

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string? Error
    {
        get => GetValue(ErrorProperty);
        set => SetValue(ErrorProperty, value);
    }

    public string? Warning
    {
        get => GetValue(WarningProperty);
        set => SetValue(WarningProperty, value);
    }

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

    public string? Feedback => feedback;

    public bool IsWarning => isWarning;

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
            helpBinding = Editor?.Bind(AutomationProperties.HelpTextProperty, this.GetObservable(FeedbackProperty), BindingPriority.Style);
            UpdateEditorClasses();
            UpdateFeedbackPopup();
        }

        if (change.Property == ErrorProperty || change.Property == WarningProperty)
        {
            var hasError = !string.IsNullOrEmpty(Error);
            SetAndRaise(FeedbackProperty, ref feedback, hasError ? Error : Warning);
            SetAndRaise(IsWarningProperty, ref isWarning, !hasError && !string.IsNullOrEmpty(Warning));
            UpdateEditorClasses();
            UpdateFeedbackPopup();
        }
    }

    private void PositionFeedback(CustomPopupPlacement placement)
    {
        var labelEnd = FieldLabel.Bounds.Right + FieldLabel.Margin.Right;
        var editor = EditorHost.Bounds;
        var horizontalOffset = Math.Max(0, labelEnd + placement.PopupSize.Width - editor.Right);

        placement.Anchor = PopupAnchor.TopRight;
        placement.Gravity = PopupGravity.TopLeft;
        placement.ConstraintAdjustment = PopupPositionerConstraintAdjustment.None;
        placement.Offset = new(horizontalOffset, FieldLabel.Bounds.Bottom - editor.Top);
    }

    private void UpdateFeedbackPopup()
    {
        if (FeedbackPopup is { } popup)
        {
            popup.IsOpen = Editor is not null && inViewport && IsEffectivelyVisible &&
                           this.IsAttachedToVisualTree() && !string.IsNullOrEmpty(Feedback);
        }
    }

    private void UpdateEditorClasses()
    {
        Editor?.Classes.Set("invalid", !string.IsNullOrEmpty(Error));
        Editor?.Classes.Set("warning", IsWarning);
    }
}
