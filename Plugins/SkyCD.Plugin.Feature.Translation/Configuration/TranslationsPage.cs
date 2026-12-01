using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using IconPacks.Avalonia;
using IconPacks.Avalonia.Lucide;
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
        var settings = new Dictionary<string, string?>(request.CurrentSettings, StringComparer.OrdinalIgnoreCase);
        var selected = TranslationBackend.FromSettings(settings);
        Action? saveFields = null;
        return Task.FromResult(new PluginConfigurationPage(() =>
        {
            var backends = TranslationBackend.All.Concat((aiText?.GetTargets() ?? []).Select(target =>
                new TranslationBackend(TranslationBackend.AiPrefix + target.Id, target.DisplayName,
                    PackIconLucideKind.Bot, target.ProcessingDestination))).ToList();
            var available = backends.Find(backend => backend.Id == selected.Id);
            if (available is null)
            {
                backends.Add(selected);
            }
            else
            {
                selected = available;
            }

            var picker = new ComboBox
            {
                ItemsSource = backends,
                SelectedItem = selected,
                ItemTemplate = new FuncDataTemplate<TranslationBackend>((backend, _) =>
                {
                    if (backend is null) return null;
                    var icon = new PackIconControl { Kind = backend.Icon, VerticalAlignment = VerticalAlignment.Center };
                    icon.Bind(Layoutable.WidthProperty, icon.GetResourceObservable("SkyIconSize"));
                    icon.Bind(Layoutable.HeightProperty, icon.GetResourceObservable("SkyIconSize"));
                    var row = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Children = { icon, new TextBlock { Text = backend.Name, VerticalAlignment = VerticalAlignment.Center } }
                    };
                    row.Bind(StackPanel.SpacingProperty, row.GetResourceObservable("SkySpaceSm"));
                    return row;
                })
            };
            AutomationProperties.SetName(picker, "Provider");

            var details = new TextBlock { TextWrapping = TextWrapping.Wrap };
            var keyLabel = new TextBlock { Text = "API key" };
            var key = new TextBox { PasswordChar = '●' };
            AutomationProperties.SetName(key, "API key");
            var regionLabel = new TextBlock { Text = "Region" };
            var region = new TextBox { Text = settings.GetValueOrDefault(TranslationBackend.RegionSetting) };
            AutomationProperties.SetName(region, "Region");

            void UpdateFields()
            {
                details.Text = selected.Setup;
                details.IsVisible = !string.IsNullOrWhiteSpace(selected.Setup);
                keyLabel.IsVisible = key.IsVisible = selected.ApiKeySetting is not null;
                key.Text = selected.ApiKeySetting is { } setting ? settings.GetValueOrDefault(setting) : null;
                regionLabel.IsVisible = region.IsVisible = selected.Id == "azure";
            }

            void SaveFields()
            {
                if (selected.ApiKeySetting is { } setting)
                {
                    settings[setting] = key.Text?.Trim();
                }

                if (selected.Id == "azure")
                {
                    settings[TranslationBackend.RegionSetting] = region.Text?.Trim();
                }
            }

            picker.SelectionChanged += (_, _) =>
            {
                if (picker.SelectedItem is TranslationBackend backend)
                {
                    SaveFields();
                    selected = backend;
                    UpdateFields();
                }
            };

            UpdateFields();
            saveFields = SaveFields;
            var panel = new StackPanel
            {
                Children = { new TextBlock { Text = "Provider" }, picker, details, keyLabel, key, regionLabel, region }
            };
            panel.Bind(StackPanel.SpacingProperty, panel.GetResourceObservable("SkySpaceSm"));
            return panel;
        }, token =>
        {
            token.ThrowIfCancellationRequested();
            saveFields?.Invoke();
            settings[TranslationBackend.Setting] = selected.Id;
            return Task.FromResult(new PluginConfigurationResult
            {
                Success = true,
                Settings = new Dictionary<string, string?>(settings, StringComparer.OrdinalIgnoreCase)
            });
        }));
    }
}
