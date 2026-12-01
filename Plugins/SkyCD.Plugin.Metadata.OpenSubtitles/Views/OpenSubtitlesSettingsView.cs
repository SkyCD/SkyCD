using System;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace SkyCD.Plugin.Metadata.OpenSubtitles.Views;

internal sealed class OpenSubtitlesSettingsView : StackPanel
{
    public OpenSubtitlesSettingsView(TextBox apiKey)
    {
        VerticalAlignment = VerticalAlignment.Top;
        Bind(SpacingProperty, this.GetResourceObservable("SkySpaceSm"));

        var label = new TextBlock { Text = "OpenSubtitles API key" };
        AutomationProperties.SetLabeledBy(apiKey, label);
        Children.Add(label);
        Children.Add(apiKey);
        Children.Add(new TextBlock
        {
            Text = "Sign in or create an OpenSubtitles account, then create an API consumer. Copy its API key, paste it above, and click Save.",
            TextWrapping = TextWrapping.Wrap
        });
        Children.Add(new HyperlinkButton
        {
            Content = "OpenSubtitles API Consumers",
            NavigateUri = new Uri("https://www.opensubtitles.com/consumers")
        });
    }
}
