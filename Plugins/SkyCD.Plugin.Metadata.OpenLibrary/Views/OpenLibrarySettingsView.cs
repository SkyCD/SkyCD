using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using SkyCD.Plugin.Metadata.OpenLibrary.Configuration;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Metadata.OpenLibrary.Views;

internal sealed class OpenLibrarySettingsView : StackPanel
{
    public OpenLibrarySettingsView()
    {
        VerticalAlignment = VerticalAlignment.Top;
        Bind(SpacingProperty, this.GetResourceObservable("SkySpaceSm"));
        Children.Add(Paragraph(OpenLibrarySettingsText.Heading, "h2"));
        Children.Add(Paragraph(OpenLibrarySettingsText.ApplicableMedia));
        Children.Add(Paragraph(OpenLibrarySettingsText.RequiredMetadata));
        Children.Add(Paragraph(OpenLibrarySettingsText.NetworkUse));
        Children.Add(Paragraph(OpenLibrarySettingsText.Dependency));
    }

    private static TextBlock Paragraph(string key, string? styleClass = null)
    {
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap };
        if (styleClass is not null) text.Classes.Add(styleClass);
        text.Bind(TextBlock.TextProperty, TranslateExtension.CreateBinding(key));
        return text;
    }
}
