using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using SkyCD.SDK.Capabilities.Configuration;

namespace SkyCD.Plugin.Feature.Translation.Configuration;

public sealed class TranslationsPage : IPluginConfigurationCapability
{
    public IReadOnlyList<PluginConfigurationDescriptor> Configurations { get; } =
        [new("translations", "Translations")];

    public Task<PluginConfigurationPage> CreatePageAsync(PluginConfigurationRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var selected = TranslationBackend.FromSettings(request.CurrentSettings);
        return Task.FromResult(new PluginConfigurationPage(() =>
        {
            var picker = new ComboBox { ItemsSource = TranslationBackend.All, SelectedItem = selected };
            var details = new TextBlock { TextWrapping = TextWrapping.Wrap };
            void UpdateDetails() => details.Text = $"{selected.Setup} Set {selected.KeyVariable} for SkyCD.";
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
