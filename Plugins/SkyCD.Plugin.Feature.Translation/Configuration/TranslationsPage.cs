using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using SkyCD.SDK.Capabilities.AiText;
using SkyCD.SDK.Capabilities.Configuration;

namespace SkyCD.Plugin.Feature.Translation.Configuration;

public sealed class TranslationsPage : IPluginConfigurationCapability, IAiTextGenerationConsumer
{
    private IAiTextGenerationApi? aiText;

    public void InitializeAiTextGeneration(IAiTextGenerationApi api) => aiText = api;

    public IReadOnlyList<PluginConfigurationDescriptor> Configurations { get; } =
        [new("translations", "Translations")];

    public Task<PluginConfigurationPage> CreatePageAsync(PluginConfigurationRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var selected = TranslationBackend.FromSettings(request.CurrentSettings);
        return Task.FromResult(new PluginConfigurationPage(() =>
        {
            var backends = TranslationBackend.All.Concat((aiText?.GetTargets() ?? []).Select(target =>
                new TranslationBackend(TranslationBackend.AiPrefix + target.Id, target.DisplayName, "",
                    target.ProcessingDestination))).ToList();
            var available = backends.Find(backend => backend.Id == selected.Id);
            if (available is null)
            {
                backends.Add(selected);
            }
            else
            {
                selected = available;
            }

            var picker = new ComboBox { ItemsSource = backends, SelectedItem = selected };
            var details = new TextBlock { TextWrapping = TextWrapping.Wrap };
            void UpdateDetails() => details.Text = string.IsNullOrEmpty(selected.KeyVariable)
                ? selected.Setup
                : $"{selected.Setup} Set {selected.KeyVariable} for SkyCD.";
            picker.SelectionChanged += (_, _) =>
            {
                if (picker.SelectedItem is TranslationBackend backend)
                {
                    selected = backend;
                    UpdateDetails();
                }
            };
            UpdateDetails();
            var panel = new StackPanel
            {
                Children = { new TextBlock { Text = "Provider" }, picker, details }
            };
            panel.Bind(StackPanel.SpacingProperty, panel.GetResourceObservable("SkySpaceSm"));
            return panel;
        }, token =>
        {
            token.ThrowIfCancellationRequested();
            var settings = new Dictionary<string, string?>(request.CurrentSettings, StringComparer.OrdinalIgnoreCase)
            {
                [TranslationBackend.Setting] = selected.Id
            };
            return Task.FromResult(new PluginConfigurationResult { Success = true, Settings = settings });
        }));
    }
}
