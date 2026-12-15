using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Automation;
using SkyCD.Plugin.Feature.GenDesc.Rendering;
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
public sealed class GenDescConfigurationPlugin(ITranslationProvider? translations = null, ITranslationService? translationService = null) : IPluginConfigurationCapability, IMimeTypeRegistryConsumer
{
    private readonly ITranslationProvider text = translations ?? new ScopedTranslationProvider(GenDescKeys.Text);

    private IMimeTypeRegistry? mimeTypes;

    public void InitializeMimeTypeRegistry(IMimeTypeRegistry registry) => mimeTypes = registry;
    internal const string InfoFilesConfigurationId = "gendesc-info-files";
    internal const string PostDescriptionsConfigurationId = "gendesc-post-descriptions";

    internal const string AutomaticTranslatorConfigurationId = "gendesc-automatic-translator";

    /// <inheritdoc />
    public IReadOnlyList<PluginConfigurationDescriptor> Configurations =>
    [
        new(InfoFilesConfigurationId, text.Get(GenDescKeys.InfoFilesTitle),
            text.Get(GenDescKeys.OptionsGroup), 50),
        new(PostDescriptionsConfigurationId, text.Get(GenDescKeys.PostDescriptionsTitle),
            text.Get(GenDescKeys.OptionsGroup), 51),
        new(AutomaticTranslatorConfigurationId, text.Get("window.options.automatic_translator.title"),
            text.Get(GenDescKeys.OptionsGroup), 52)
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
        var selectedId = draft.GetValueOrDefault(GenDescAutomaticTranslator.Setting);
        var choices = new List<TranslatorChoice> { new(null, text.Get("window.options.automatic_translator.default")) };
        choices.AddRange((translationService?.ConfiguredAutomaticTranslators ?? [])
            .Select(service => new TranslatorChoice(service.Id, service.Name)));
        if (selectedId is not null && choices.All(choice => choice.Id != selectedId))
        {
            choices.Add(new TranslatorChoice(selectedId,
                text.Format("window.options.automatic_translator.unavailable", selectedId)));
        }

        GenDescTranslationView? view = null;
        return new PluginConfigurationPage(() =>
        {
            view = new GenDescTranslationView();
            var label = text.Get("window.options.automatic_translator.title");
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
                draft[GenDescAutomaticTranslator.Setting] = selected.Id;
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
