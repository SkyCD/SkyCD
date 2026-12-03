using System;
using System.IO;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using SkyCD.Plugin.Metadata.OpenSubtitles.Configuration;
using SkyCD.UI.Configuration;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Metadata.OpenSubtitles.Views;

internal sealed class OpenSubtitlesSettingsView : StackPanel, IDeferredPluginSettings
{
    private readonly OpenSubtitlesSettings settings;
    private readonly TextBox apiKey;
    private string? preparedKey;

    public OpenSubtitlesSettingsView(OpenSubtitlesSettings settings)
    {
        this.settings = settings;
        apiKey = new TextBox { Text = settings.ReadKey(), PasswordChar = '●' };
        VerticalAlignment = VerticalAlignment.Top;
        Bind(SpacingProperty, this.GetResourceObservable("SkySpaceSm"));

        var label = new TextBlock();
        label.Bind(TextBlock.TextProperty, TranslateExtension.CreateBinding(OpenSubtitlesSettingsText.ApiKey));
        AutomationProperties.SetLabeledBy(apiKey, label);
        var field = new StackPanel { Children = { label, apiKey } };
        field.Bind(SpacingProperty, field.GetResourceObservable("SkySpaceXxs"));
        Children.Add(field);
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

    internal void PrepareSettings() => preparedKey = apiKey.Text?.Trim() ?? string.Empty;

    public string? CommitPreparedSettings()
    {
        if (preparedKey is null) return null;

        try
        {
            settings.WriteKey(preparedKey);
            preparedKey = null;
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return LocalizationService.Current.Get(OpenSubtitlesSettingsText.SaveFailed);
        }
    }
}
