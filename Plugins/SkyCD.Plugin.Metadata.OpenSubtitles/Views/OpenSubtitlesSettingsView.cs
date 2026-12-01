using System;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using SkyCD.Plugin.Metadata.OpenSubtitles.Configuration;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Metadata.OpenSubtitles.Views;

internal sealed class OpenSubtitlesSettingsView : StackPanel
{
    public OpenSubtitlesSettingsView(TextBox apiKey)
    {
        VerticalAlignment = VerticalAlignment.Top;
        Bind(SpacingProperty, this.GetResourceObservable("SkySpaceSm"));

        var label = new TextBlock();
        label.Bind(TextBlock.TextProperty, TranslateExtension.CreateBinding(OpenSubtitlesSettingsText.ApiKey));
        AutomationProperties.SetLabeledBy(apiKey, label);
        Children.Add(label);
        Children.Add(apiKey);
        var instructions = new TextBlock { TextWrapping = TextWrapping.Wrap };
        instructions.Bind(TextBlock.TextProperty, TranslateExtension.CreateBinding(OpenSubtitlesSettingsText.Instructions));
        Children.Add(instructions);
        var link = new HyperlinkButton
        {
            NavigateUri = new Uri("https://www.opensubtitles.com/consumers")
        };
        link.Bind(ContentControl.ContentProperty, TranslateExtension.CreateBinding(OpenSubtitlesSettingsText.ApiConsumers));
        Children.Add(link);
    }
}
