using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace SkyCD.UI.Icons;

/// <summary>
/// Shows provider brand artwork that follows the active theme. Brands whose marketing colors lose
/// contrast on dark surfaces switch to their monochrome mark instead (issue #2420).
/// </summary>
public sealed class ProviderBrandIcon : Image
{
    public static readonly StyledProperty<string?> BrandProperty =
        AvaloniaProperty.Register<ProviderBrandIcon, string?>(nameof(Brand));

    public ProviderBrandIcon()
    {
        Stretch = Stretch.Uniform;
        VerticalAlignment = VerticalAlignment.Center;
        ActualThemeVariantChanged += (_, _) => UpdateSource();
    }

    public string? Brand
    {
        get => GetValue(BrandProperty);
        set => SetValue(BrandProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BrandProperty)
        {
            UpdateSource();
        }
    }

    private void UpdateSource() =>
        Source = ProviderBrandIcons.TryCreate(Brand, ActualThemeVariant == ThemeVariant.Dark);
}
