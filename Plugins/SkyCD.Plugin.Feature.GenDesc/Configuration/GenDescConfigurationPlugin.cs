using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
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
public sealed class GenDescConfigurationPlugin(ITranslationProvider? translations = null) : IPluginConfigurationCapability, IMimeTypeRegistryConsumer
{
    private readonly ITranslationProvider text = translations ?? new ScopedTranslationProvider(GenDescKeys.Text);

    private IMimeTypeRegistry? mimeTypes;

    public void InitializeMimeTypeRegistry(IMimeTypeRegistry registry) => mimeTypes = registry;
    internal const string InfoFilesConfigurationId = "gendesc-info-files";
    internal const string PostDescriptionsConfigurationId = "gendesc-post-descriptions";

    /// <inheritdoc />
    public IReadOnlyList<PluginConfigurationDescriptor> Configurations =>
    [
        new(InfoFilesConfigurationId, text.Get(GenDescKeys.InfoFilesTitle),
            text.Get(GenDescKeys.OptionsGroup), 50),
        new(PostDescriptionsConfigurationId, text.Get(GenDescKeys.PostDescriptionsTitle),
            text.Get(GenDescKeys.OptionsGroup), 51)
    ];

    /// <summary>Overrides the user template directory in tests; production uses the shared default.</summary>
    internal string? TemplateDirectory { get; set; }

    /// <inheritdoc />
    public async Task<PluginConfigurationPage> CreatePageAsync(PluginConfigurationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        // Prepare the draft off the UI thread. The host still creates the control on the UI thread.
        var viewModel = await Task.Run(() => CreateTemplatesViewModel(request.ConfigurationId), cancellationToken)
            .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return new PluginConfigurationPage(
            () => viewModel is null
                ? new TextBlock
                {
                    Text = $"Unsupported configuration '{request.ConfigurationId}'.",
                    TextWrapping = TextWrapping.Wrap
                }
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
