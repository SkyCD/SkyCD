using Avalonia.Markup.Xaml;

namespace SkyCD.UI.Styles;

/// <summary>Theme and design resources for SkyCD controls in an Avalonia application.</summary>
public partial class SkyCdTheme : Avalonia.Styling.Styles
{
    public SkyCdTheme()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
