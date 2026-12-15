using SkyCD.SDK.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Automation;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Feature.GenDesc.Localization;
using SkyCD.Plugin.Feature.GenDesc.Models;
using SkyCD.Plugin.Feature.GenDesc.ViewModels;
using SkyCD.Plugin.Feature.GenDesc.Views;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Feature.GenDesc.Configuration;

/// <summary>
/// Contributes the two GenDesc template pages to Options: info files and torrent-site post descriptions.
/// Accepting an Options page saves its templates to the template store.
/// </summary>
public sealed class GenDescConfigurationPlugin(ITranslationService? translationService = null) : IPluginConfigurationCapability, IMimeTypeRegistryConsumer
{
    private string GetText(string key) => translationService?.Get(key) ?? GenDescKeys.Text.Get(key);

    private string FormatText(string key, params object[] arguments) =>
        translationService?.Format(key, arguments) ?? GenDescKeys.Text.Format(key, arguments);

    private IMimeTypeRegistry? mimeTypes;

    public void InitializeMimeTypeRegistry(IMimeTypeRegistry registry) => mimeTypes = registry;
    internal const string InfoFilesConfigurationId = "gendesc-info-files";
    internal const string PostDescriptionsConfigurationId = "gendesc-post-descriptions";

    internal const string AutomaticTranslatorSetting = "automaticTranslator";
    internal const string AutomaticTranslatorConfigurationId = "gendesc-automatic-translator";

    /// <inheritdoc />
    public IReadOnlyList<PluginConfigurationDescriptor> Configurations =>
    [
        new(InfoFilesConfigurationId, GetText(GenDescKeys.InfoFilesTitle),
            GetText(GenDescKeys.OptionsGroup), 50),
        new(PostDescriptionsConfigurationId, GetText(GenDescKeys.PostDescriptionsTitle),
            GetText(GenDescKeys.OptionsGroup), 51),
        new(AutomaticTranslatorConfigurationId, GetText("window.options.automatic_translator.title"),
            GetText(GenDescKeys.OptionsGroup), 52)
    ];

    /// <summary>Overrides the user template directory in tests; production uses the shared default.</summary>
    internal string? TemplateDirectory { get; set; }

    /// <inheritdoc />
    public async Task<PluginConfigurationPage> CreatePageAsync(PluginConfigurationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (request.ConfigurationId == AutomaticTranslatorConfigurationId)
        {
            return CreateTranslationPage(request.CurrentSettings);
        }

        // Prepare the draft off the UI thread. The host still creates the control on the UI thread.
        var viewModel = await Task.Run(() => CreateTemplatesViewModel(request.ConfigurationId), cancellationToken)
            .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return new PluginConfigurationPage(
            () => viewModel is null
                ? new ConfigurationMessageView { Text = $"Unsupported configuration '{request.ConfigurationId}'." }
                : new GenDescTemplatesView { DataContext = viewModel },
            token =>
            {
                token.ThrowIfCancellationRequested();
                var saved = viewModel?.SaveDrafts() == true;
                return Task.FromResult(new PluginConfigurationResult
                {
                    Success = saved,
                    Error = viewModel is null
                        ? $"Unsupported configuration '{request.ConfigurationId}'."
                        : saved ? null : viewModel.ErrorText,
                    Settings = request.CurrentSettings
                });
            });
    }

    private PluginConfigurationPage CreateTranslationPage(IReadOnlyDictionary<string, string?> currentSettings)
    {
        var draft = new Dictionary<string, string?>(currentSettings, StringComparer.OrdinalIgnoreCase);
        var selectedId = draft.GetValueOrDefault(AutomaticTranslatorSetting);
        var choices = new List<TranslatorChoice> { new(null, GetText("window.options.automatic_translator.default")) };
        choices.AddRange((translationService?.ConfiguredAutomaticTranslators ?? [])
            .Select(service => new TranslatorChoice(service.Id, service.Name)));
        if (selectedId is not null && choices.All(choice => choice.Id != selectedId))
        {
            choices.Add(new TranslatorChoice(selectedId,
                FormatText("window.options.automatic_translator.unavailable", selectedId)));
        }

        GenDescTranslationView? view = null;
        return new PluginConfigurationPage(() =>
        {
            view = new GenDescTranslationView();
            var label = GetText("window.options.automatic_translator.title");
            view.TranslatorLabel.Text = label;
            AutomationProperties.SetName(view.TranslatorPicker, label);
            view.TranslatorPicker.ItemsSource = choices;
            view.TranslatorPicker.SelectedItem = choices.First(choice => choice.Id == selectedId);
            return view;
        }, token =>
        {
            token.ThrowIfCancellationRequested();
            if (view?.TranslatorPicker.SelectedItem is TranslatorChoice selected)
            {
                draft[AutomaticTranslatorSetting] = selected.Id;
            }

            return Task.FromResult(new PluginConfigurationResult { Success = true, Settings = draft });
        });
    }

    private sealed record TranslatorChoice(string? Id, string Name);

    /// <summary>Creates the template editor for the given configuration id, or null for an unknown id.</summary>
    internal GenDescTemplatesViewModel? CreateTemplatesViewModel(string configurationId) =>
        TemplateKind(configurationId) is { } kind
            ? new GenDescTemplatesViewModel(kind, TemplateDirectory, mimeTypes)
            : null;

    private static string? TemplateKind(string configurationId) =>
        configurationId.Equals(InfoFilesConfigurationId, StringComparison.OrdinalIgnoreCase) ? TemplateInfo.NfoKind
        : configurationId.Equals(PostDescriptionsConfigurationId, StringComparison.OrdinalIgnoreCase)
            ? TemplateInfo.DescriptionKind
            : null;
}
