using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using SkyCD.Plugin.Metadata.MusicBrainz.Configuration;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Metadata.MusicBrainz.Views;

internal sealed class MusicBrainzSettingsView : StackPanel
{
    public MusicBrainzSettingsView()
    {
        VerticalAlignment = VerticalAlignment.Top;
        Bind(SpacingProperty, this.GetResourceObservable("SkySpaceSm"));
        Children.Add(Paragraph(MusicBrainzSettingsText.Heading, "h2"));
        Children.Add(Paragraph(MusicBrainzSettingsText.ApplicableMedia));
        Children.Add(Paragraph(MusicBrainzSettingsText.RequiredMetadata));
        Children.Add(Paragraph(MusicBrainzSettingsText.NetworkUse));
        Children.Add(Paragraph(MusicBrainzSettingsText.Dependency));
    }

    private static TextBlock Paragraph(string key, string? styleClass = null)
    {
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap };
        if (styleClass is not null) text.Classes.Add(styleClass);
        text.Bind(TextBlock.TextProperty, TranslateExtension.CreateBinding(key));
        return text;
    }
}
