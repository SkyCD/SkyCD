using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Automation;
using Avalonia.Controls;
using SkyCD.Plugin.Metadata.Ai.Models;

namespace SkyCD.Plugin.Metadata.Ai.Views;

public sealed partial class DescriptionSettingsView : UserControl
{
    public DescriptionSettingsView()
    {
        InitializeComponent();
    }

    internal DescriptionSettingsView(ServiceChoice[] choices, IReadOnlyDictionary<string, string?> draft,
        Func<string, string> translate) : this()
    {
        var settings = DescriptionSettings.From(draft);
        Service.ItemsSource = choices;
        Service.SelectedItem = choices.FirstOrDefault(choice => choice.Id == settings.ServiceId) ?? choices[0];
        Language.Text = settings.Language;
        Prompt.Text = settings.Prompt;
        FileName.IsChecked = settings.Context.Filename;
        Metadata.IsChecked = settings.Context.Metadata;
        ContentText.IsChecked = settings.Context.Text;
        Images.IsChecked = settings.Context.Images;
        Audio.IsChecked = settings.Context.Audio;
        MetadataOnly.IsChecked = settings.AllowMetadataOnly;

        ServiceLabel.Text = translate("window.options.service");
        LocationHint.Text = translate("window.options.location_hint");
        LanguageLabel.Text = translate("window.options.language");
        PromptLabel.Text = translate("window.options.prompt");
        SourcesLabel.Text = translate("window.options.sources");
        FileName.Content = translate("window.options.filename");
        Metadata.Content = translate("window.options.metadata");
        ContentText.Content = translate("window.options.text");
        Images.Content = translate("window.options.images");
        Audio.Content = translate("window.options.audio");
        MetadataOnlyLabel.Text = translate("window.options.allow_metadata_only");
        AutomationProperties.SetLabeledBy(Service, ServiceLabel);
        AutomationProperties.SetLabeledBy(Language, LanguageLabel);
        AutomationProperties.SetLabeledBy(Prompt, PromptLabel);
        AutomationProperties.SetLabeledBy(MetadataOnly, MetadataOnlyLabel);
    }

    internal void Update(IDictionary<string, string?> draft)
    {
        draft["service"] = (Service.SelectedItem as ServiceChoice)?.Id;
        draft["language"] = Language.Text;
        draft["prompt"] = Prompt.Text;
        draft["filename"] = FileName.IsChecked.ToString();
        draft["metadata"] = Metadata.IsChecked.ToString();
        draft["text"] = ContentText.IsChecked.ToString();
        draft["images"] = Images.IsChecked.ToString();
        draft["audio"] = Audio.IsChecked.ToString();
        draft["allow-metadata-only"] = MetadataOnly.IsChecked.ToString();
    }
}

internal sealed record ServiceChoice(string Id, string Name)
{
    public override string ToString() => Name;
}
