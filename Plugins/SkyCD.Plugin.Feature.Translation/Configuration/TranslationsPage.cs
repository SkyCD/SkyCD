using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using IconPacks.Avalonia;
using IconPacks.Avalonia.Lucide;
using SkyCD.SDK.Capabilities.AiText;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.SDK.Localization;
using SkyCD.UI.Icons;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Feature.Translation.Configuration;

public sealed class TranslationsPage : IPluginConfigurationCapability, IAiTextGenerationConsumer,
    IHostDialogConsumer, ILocalizationPluginCapability
{
    private IAiTextGenerationApi? aiText;
    private IHostDialogApi? dialogApi;

    public void InitializeAiTextGeneration(IAiTextGenerationApi api) => aiText = api;

    public void InitializeDialogApi(IHostDialogApi api) => dialogApi = api;

    public IReadOnlyList<PluginConfigurationDescriptor> Configurations =>
        [new("translations", LocalizationService.Current.Get(TranslationSettingsText.Title))];

    public IReadOnlyDictionary<string, string> GetTranslations() => TranslationSettingsText.Catalogs;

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
                    Control icon = ProviderBrandIcons.TryCreate(backend.Brand) is not null
                        ? new ProviderBrandIcon { Brand = backend.Brand }
                        : new PackIconControl { Kind = backend.Icon, VerticalAlignment = VerticalAlignment.Center };
                    icon.Bind(Layoutable.WidthProperty, icon.GetResourceObservable("SkyIconSize"));
                    icon.Bind(Layoutable.HeightProperty, icon.GetResourceObservable("SkyIconSize"));
                    var name = new TextBlock { Text = backend.Name, VerticalAlignment = VerticalAlignment.Center };
                    if (backend.NameKey is { } nameKey)
                        name.Bind(TextBlock.TextProperty, TranslateExtension.CreateBinding(nameKey));
                    var row = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Children = { icon, name }
                    };
                    row.Bind(StackPanel.SpacingProperty, row.GetResourceObservable("SkySpaceSm"));
                    return row;
                })
            };
            var providerLabel = LocalizedLabel(TranslationSettingsText.Provider);
            AutomationProperties.SetLabeledBy(picker, providerLabel);

            var details = new TextBlock { TextWrapping = TextWrapping.Wrap };
            var setupLinkText = new TextBlock { TextDecorations = TextDecorations.Underline };
            setupLinkText.Bind(TextBlock.ForegroundProperty, setupLinkText.GetResourceObservable("ThemeForegroundBrush"));
            var setupLink = new HyperlinkButton
            {
                IsVisible = false,
                HorizontalAlignment = HorizontalAlignment.Left,
                Content = setupLinkText
            };
            var keyLabel = LocalizedLabel(TranslationSettingsText.ApiKey);
            var key = new TextBox { PasswordChar = '●' };
            AutomationProperties.SetLabeledBy(key, keyLabel);
            var regionLabel = LocalizedLabel(TranslationSettingsText.Region);
            var region = new TextBox { Text = settings.GetValueOrDefault(TranslationBackend.RegionSetting) };
            AutomationProperties.SetLabeledBy(region, regionLabel);
            var test = new Button
            {
                Name = "TranslationTestButton",
                Classes = { "text-action" },
                VerticalAlignment = VerticalAlignment.Center
            };
            IDisposable? testContentBinding = null;
            IDisposable? testNameBinding = null;
            void BindTestContent(string key)
            {
                testContentBinding?.Dispose();
                testContentBinding = test.Bind(ContentControl.ContentProperty,
                    TranslateExtension.CreateBinding(key));
            }

            void BindTestName(string key)
            {
                testNameBinding?.Dispose();
                testNameBinding = test.Bind(AutomationProperties.NameProperty,
                    TranslateExtension.CreateBinding(key));
            }

            BindTestContent(TranslationSettingsText.TestProvider);
            BindTestName(TranslationSettingsText.TestProvider);
            var keyRow = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                Children = { key, test }
            };
            Grid.SetColumn(test, 1);
            keyRow.Bind(Grid.ColumnSpacingProperty, keyRow.GetResourceObservable("SkySpaceSm"));
            var keyField = new StackPanel { Children = { keyLabel, keyRow } };
            keyField.Bind(StackPanel.SpacingProperty, keyField.GetResourceObservable("SkySpaceXxs"));
            var usage = LocalizedLabel(TranslationSettingsText.TestUsage);
            usage.TextWrapping = TextWrapping.Wrap;
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false };
            AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
            var spinnerAngle = new RotateTransform();
            var spinner = new Arc
            {
                Name = "TranslationTestSpinner",
                StartAngle = 0,
                SweepAngle = 270,
                StrokeThickness = 2,
                StrokeLineCap = PenLineCap.Round,
                RenderTransform = spinnerAngle,
                RenderTransformOrigin = RelativePoint.Center,
                IsHitTestVisible = false
            };
            spinner.Bind(Shape.StrokeProperty, spinner.GetResourceObservable("ThemeForegroundBrush"));
            spinner.Bind(Layoutable.WidthProperty, spinner.GetResourceObservable("SkyIconSize"));
            spinner.Bind(Layoutable.HeightProperty, spinner.GetResourceObservable("SkyIconSize"));
            var spinnerTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            spinnerTimer.Tick += (_, _) => spinnerAngle.Angle = (spinnerAngle.Angle + 30) % 360;
            IDisposable? statusBinding = null;
            IDisposable? detailsBinding = null;
            IDisposable? setupLinkBinding = null;
            IDisposable? setupLinkNameBinding = null;
            CancellationTokenSource? activeTest = null;
            var pageClosed = false;

            void ShowStatus(string? textKey)
            {
                statusBinding?.Dispose();
                status.IsVisible = textKey is not null;
                statusBinding = textKey is null ? null :
                    status.Bind(TextBlock.TextProperty, TranslateExtension.CreateBinding(textKey));
            }

            void SetTesting(bool testing)
            {
                test.IsEnabled = picker.IsEnabled = key.IsEnabled = region.IsEnabled = !testing;
                spinnerTimer.Stop();
                if (testing)
                {
                    testContentBinding?.Dispose();
                    testContentBinding = null;
                    test.Content = spinner;
                    BindTestName(TranslationSettingsText.TestRunning);
                    spinnerTimer.Start();
                    return;
                }

                test.Content = null;
                BindTestContent(TranslationSettingsText.TestProvider);
                BindTestName(TranslationSettingsText.TestProvider);
            }

            async Task ShowResultAsync(string resultKey)
            {
                ShowStatus(null);
                if (dialogApi is null)
                {
                    ShowStatus(resultKey);
                    return;
                }

                try
                {
                    await dialogApi.AskAsync(new QuestionRequest(
                        LocalizationService.Current.Get(TranslationSettingsText.TestResultTitle),
                        LocalizationService.Current.Get(resultKey),
                        QuestionButtons.Ok));
                }
                catch (Exception)
                {
                    // A host that cannot show the dialog still gets the inline message.
                    ShowStatus(resultKey);
                }
            }

            void UpdateFields()
            {
                detailsBinding?.Dispose();
                detailsBinding = null;
                details.Text = selected.Setup;
                if (selected.SetupKey is { } setupKey)
                    detailsBinding = details.Bind(TextBlock.TextProperty, TranslateExtension.CreateBinding(setupKey));
                details.IsVisible = selected.SetupKey is not null || !string.IsNullOrWhiteSpace(selected.Setup);

                setupLinkBinding?.Dispose();
                setupLinkBinding = null;
                setupLinkNameBinding?.Dispose();
                setupLinkNameBinding = null;
                setupLink.NavigateUri = selected.SetupUrl is { } setupUrl ? new Uri(setupUrl) : null;
                setupLink.IsVisible = selected.SetupLinkKey is not null;
                if (selected.SetupLinkKey is { } setupLinkKey)
                {
                    setupLinkBinding = setupLinkText.Bind(TextBlock.TextProperty,
                        TranslateExtension.CreateBinding(setupLinkKey));
                    setupLinkNameBinding = setupLink.Bind(AutomationProperties.NameProperty,
                        TranslateExtension.CreateBinding(setupLinkKey));
                }
                else
                {
                    setupLinkText.Text = null;
                    AutomationProperties.SetName(setupLink, null);
                }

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
                    ShowStatus(null);
                    SaveFields();
                    selected = backend;
                    UpdateFields();
                }
            };

            key.PropertyChanged += (_, args) =>
            {
                if (args.Property == TextBox.TextProperty && activeTest is null)
                    ShowStatus(null);
            };
            region.PropertyChanged += (_, args) =>
            {
                if (args.Property == TextBox.TextProperty && activeTest is null)
                    ShowStatus(null);
            };
            test.Click += async (_, _) =>
            {
                if (activeTest is not null) return;

                SaveFields();
                var snapshot = new Dictionary<string, string?>(settings, StringComparer.OrdinalIgnoreCase)
                {
                    [TranslationBackend.Setting] = selected.Id
                };
                using var lifetime = new CancellationTokenSource();
                activeTest = lifetime;
                SetTesting(true);
                ShowStatus(null);
                string? resultKey = null;
                try
                {
                    resultKey = await TranslationProviderTest.RunAsync(snapshot, aiText, lifetime.Token);
                }
                catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
                {
                }
                finally
                {
                    activeTest = null;
                    SetTesting(false);
                }

                if (resultKey is not null && !lifetime.IsCancellationRequested && !pageClosed)
                    await ShowResultAsync(resultKey);
            };

            UpdateFields();
            saveFields = SaveFields;
            var panel = new StackPanel
            {
                Children = { Field(providerLabel, picker), details, setupLink, keyField, Field(regionLabel, region), usage, status }
            };
            panel.DetachedFromVisualTree += (_, _) =>
            {
                pageClosed = true;
                spinnerTimer.Stop();
                activeTest?.Cancel();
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

    private static StackPanel Field(TextBlock label, Control editor)
    {
        var field = new StackPanel { Children = { label, editor } };
        field.Bind(StackPanel.SpacingProperty, field.GetResourceObservable("SkySpaceXxs"));
        field.Bind(Control.IsVisibleProperty, label.GetObservable(Control.IsVisibleProperty));
        return field;
    }

    private static TextBlock LocalizedLabel(string key)
    {
        var label = new TextBlock();
        label.Bind(TextBlock.TextProperty, TranslateExtension.CreateBinding(key));
        return label;
    }
}
