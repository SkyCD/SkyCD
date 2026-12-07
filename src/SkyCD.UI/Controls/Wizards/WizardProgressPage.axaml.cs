using Avalonia;
using Avalonia.Controls;

namespace SkyCD.UI.Controls.Wizards;

/// <summary>Wizard page that reports the progress of long-running work.</summary>
/// <remarks>Back and Next stay hidden so the caller decides when the work may be left.</remarks>
public partial class WizardProgressPage : WizardPage
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<WizardProgressPage, string?>(nameof(Title));

    public static readonly StyledProperty<string?> StatusTextProperty =
        AvaloniaProperty.Register<WizardProgressPage, string?>(nameof(StatusText));

    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<WizardProgressPage, double>(nameof(Value));

    public static readonly StyledProperty<double> MinimumProperty =
        AvaloniaProperty.Register<WizardProgressPage, double>(nameof(Minimum));

    public static readonly StyledProperty<double> MaximumProperty =
        AvaloniaProperty.Register<WizardProgressPage, double>(nameof(Maximum), 100d);

    public static readonly StyledProperty<bool> IsIndeterminateProperty =
        AvaloniaProperty.Register<WizardProgressPage, bool>(nameof(IsIndeterminate));

    public WizardProgressPage()
    {
        InitializeComponent();
        SyncProgress();
    }

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? StatusText
    {
        get => GetValue(StatusTextProperty);
        set => SetValue(StatusTextProperty, value);
    }

    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double Minimum
    {
        get => GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public double Maximum
    {
        get => GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public bool IsIndeterminate
    {
        get => GetValue(IsIndeterminateProperty);
        set => SetValue(IsIndeterminateProperty, value);
    }

    // The window hosts this page's content in its own tree, so a binding that walks up for the page
    // stops resolving; property changes are pushed into the named controls instead.
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property is { } property &&
            (property == TitleProperty || property == StatusTextProperty || property == ValueProperty ||
             property == MinimumProperty || property == MaximumProperty || property == IsIndeterminateProperty))
        {
            SyncProgress();
        }
    }

    private void SyncProgress()
    {
        if (ProgressHost is null)
        {
            return;
        }

        TitleHost.Text = Title;
        StatusHost.Text = StatusText;
        StatusHost.IsVisible = !string.IsNullOrEmpty(StatusText);
        ProgressHost.Minimum = Minimum;
        ProgressHost.Maximum = Maximum;
        ProgressHost.Value = Value;
        ProgressHost.IsIndeterminate = IsIndeterminate;
    }
}
