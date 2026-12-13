using Avalonia.Markup.Xaml;

namespace SkyCD.UI.Styles;

public partial class SkyCdTheme : Avalonia.Styling.Styles
{
    public SkyCdTheme() => AvaloniaXamlLoader.Load(this);
}
