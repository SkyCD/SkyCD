using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace SkyCD.UI.Controls.Wizards;

/// <summary>One step of a <see cref="WizardView"/>.</summary>
/// <remarks>
/// The page is a logical item: the window renders <see cref="Image"/> and <see cref="ImageOverlay"/>
/// in its left panel and <see cref="Header"/> above <see cref="ContentControl.Content"/> on the right.
/// </remarks>
public class WizardPage : ContentControl
{
    public static readonly StyledProperty<string?> StepProperty =
        AvaloniaProperty.Register<WizardPage, string?>(nameof(Step));

    public static readonly StyledProperty<string?> NextStepProperty =
        AvaloniaProperty.Register<WizardPage, string?>(nameof(NextStep));

    public static readonly StyledProperty<IImage?> ImageProperty =
        AvaloniaProperty.Register<WizardPage, IImage?>(nameof(Image));

    public static readonly StyledProperty<object?> ImageOverlayProperty =
        AvaloniaProperty.Register<WizardPage, object?>(nameof(ImageOverlay));

    public static readonly StyledProperty<object?> HeaderProperty =
        AvaloniaProperty.Register<WizardPage, object?>(nameof(Header));

    public static readonly StyledProperty<string?> NextButtonTextProperty =
        AvaloniaProperty.Register<WizardPage, string?>(nameof(NextButtonText));

    public static readonly StyledProperty<string?> BackButtonTextProperty =
        AvaloniaProperty.Register<WizardPage, string?>(nameof(BackButtonText));

    public static readonly StyledProperty<bool> ShowNextButtonProperty =
        AvaloniaProperty.Register<WizardPage, bool>(nameof(ShowNextButton), true);

    public static readonly StyledProperty<bool> ShowBackButtonProperty =
        AvaloniaProperty.Register<WizardPage, bool>(nameof(ShowBackButton), true);

    /// <summary>Identifier other pages navigate to. Defaults to the 1-based position in the wizard.</summary>
    public string? Step
    {
        get => GetValue(StepProperty);
        set => SetValue(StepProperty, value);
    }

    /// <summary>Step reached by Next. Defaults to the page that follows this one, and to finishing the wizard on the last page.</summary>
    public string? NextStep
    {
        get => GetValue(NextStepProperty);
        set => SetValue(NextStepProperty, value);
    }

    public IImage? Image
    {
        get => GetValue(ImageProperty);
        set => SetValue(ImageProperty, value);
    }

    /// <summary>Container drawn on top of <see cref="Image"/> inside the left panel.</summary>
    public object? ImageOverlay
    {
        get => GetValue(ImageOverlayProperty);
        set => SetValue(ImageOverlayProperty, value);
    }

    public object? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public string? NextButtonText
    {
        get => GetValue(NextButtonTextProperty);
        set => SetValue(NextButtonTextProperty, value);
    }

    public string? BackButtonText
    {
        get => GetValue(BackButtonTextProperty);
        set => SetValue(BackButtonTextProperty, value);
    }

    public bool ShowNextButton
    {
        get => GetValue(ShowNextButtonProperty);
        set => SetValue(ShowNextButtonProperty, value);
    }

    public bool ShowBackButton
    {
        get => GetValue(ShowBackButtonProperty);
        set => SetValue(ShowBackButtonProperty, value);
    }
}
