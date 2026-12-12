using System;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using IconPacks.Avalonia;
using IconPacks.Avalonia.Lucide;

namespace SkyCD.UI.Controls.SearchTextBox;

/// <summary>
/// A <see cref="TextBox"/> for search and filter inputs with a leading magnifier
/// and a high-contrast placeholder.
/// </summary>
public sealed class SearchTextBox : TextBox
{
    // Inherit the TextBox look (implicit style and theme template): without this the control
    // would neither take the shared input padding nor realize any template to host the icon.
    protected override Type StyleKeyOverride => typeof(TextBox);

    public SearchTextBox()
    {
        Classes.Add("search");
        VerticalContentAlignment = VerticalAlignment.Center;
        this.Bind(PlaceholderForegroundProperty, new DynamicResourceExtension("ThemeForegroundBrush"));
        var icon = new PackIconControl
        {
            Kind = PackIconLucideKind.Search,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        icon.Bind(Layoutable.WidthProperty, new DynamicResourceExtension("SkySearchIconSize"));
        icon.Bind(Layoutable.HeightProperty, new DynamicResourceExtension("SkySearchIconSize"));
        icon.Bind(Layoutable.MarginProperty, new DynamicResourceExtension("SkySearchIconMargin"));
        icon.Bind(PackIconControl.ForegroundProperty, new DynamicResourceExtension("ThemeForegroundBrush"));
        InnerLeftContent = icon;
    }
}
