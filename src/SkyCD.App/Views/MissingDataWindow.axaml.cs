using SkyCD.Presentation.Localization;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Interactivity;
using SkyCD.Documents;
using SkyCD.Plugin.Host.Media;
using SkyCD.Presentation.MediaCache;
using SkyCD.UI.Controls.Inputs;
using SkyCD.UI.Components.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.App.Views;

public sealed partial class MissingDataWindow : Window
{
    private readonly CatalogDocument[] files;
    private readonly MissingDataEditor editor;
    private readonly AiDescriptionService? descriptions;
    private readonly CatalogMetadataWorkflow? metadata;
    private readonly Dictionary<string, TextBox> inputs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IReadOnlyList<MetadataProviderMatch>> matches = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TextBox> providerInputs = new(StringComparer.OrdinalIgnoreCase);
    private readonly MediaExtensionManager? sources;
    private bool savedForClose;
    private int step;
    private bool busy;
    private bool pluginAttempted;
    private string pluginStatus = string.Empty;

    public MissingDataWindow(CatalogDocument[] files, MissingDataEditor editor, AiDescriptionService? descriptions,
        CatalogMetadataWorkflow? metadata = null, MediaExtensionManager? sources = null)
    {
        this.files = files;
        this.editor = editor;
        this.descriptions = descriptions;
        this.metadata = metadata;
        this.sources = sources;
        InitializeComponent();
        Closing += OnWindowClosing;
        RenderStep();
    }

    private int LastStep => files.Length + 2;
    private CatalogDocument? CurrentFile => step > 1 && step < LastStep ? files[step - 2] : null;

    private void RenderStep()
    {
        PageScroll.Offset = default;
        Form.Children.Clear();
        inputs.Clear();
        providerInputs.Clear();
        SaveError.IsVisible = false;
        StepText.Text = Format(AppUiKeys.MissingDataStep, step + 1, LastStep + 1);
        StepRing.Maximum = LastStep;
        StepRing.Value = step == 1 && !busy ? 2 : step;
        BackButton.IsEnabled = !busy && step > 0;
        NextButton.IsEnabled = !busy;
        CloseButton.IsEnabled = !busy;
        CloseButton.IsVisible = step != LastStep;
        CloseButton.Content = Text(CurrentFile is null ? UiKeys.Cancel : UiKeys.Close);
        NextButton.Content = Text(step == LastStep ? AppUiKeys.MissingDataFinish : UiKeys.Next);

        if (step == 0)
        {
            Heading.Text = Text(AppUiKeys.MissingDataWelcome);
            Instructions.Text = Format(AppUiKeys.MissingDataIntro, files.Length);
        }
        else if (step == 1)
        {
            Heading.Text = Text(AppUiKeys.MissingDataAutomatic);
            Instructions.Text = pluginStatus;
        }
        else if (CurrentFile is { } file)
        {
            Heading.Text = file.Name;
            var fields = editor.GetMissingFields(file.Id);
            var pending = matches.GetValueOrDefault(file.Id) ?? [];
            var providerFields = pending.Where(match => editor.IsProviderIdMissing(file.Id, match.Provider)).ToArray();
            Instructions.Text = providerFields.Length > 0 ? Text(AppUiKeys.MissingDataProviderInstructions)
                : fields.Count == 0 ? Text(AppUiKeys.MissingDataNoFields) : string.Empty;
            foreach (var match in providerFields)
                AddProviderInput(match);
            foreach (var field in fields.Where(field => !providerInputs.ContainsKey(field)))
            {
                var labelText = MediaMetadataValueFormatter.ResolveLabel(field);
                var input = new LabeledTextBox { Label = labelText, AcceptsReturn = field.Equals("Description", StringComparison.OrdinalIgnoreCase) };
                Form.Children.Add(input);
                inputs.Add(field, input);
            }
        }
        else
        {
            Heading.Text = Text(AppUiKeys.MissingDataComplete);
            var remaining = files.Count(file => editor.GetMissingFields(file.Id).Count > 0);
            Instructions.Text = remaining == 0
                ? Text(AppUiKeys.MissingDataSaved)
                : Format(AppUiKeys.MissingDataRemaining, remaining);
        }

        Instructions.IsVisible = !string.IsNullOrEmpty(Instructions.Text);
    }

    private async void OnNext(object? sender, RoutedEventArgs e)
    {
        if (busy || !await SaveCurrentAsync())
        {
            return;
        }

        if (step == LastStep)
        {
            Close();
            return;
        }

        step++;
        if (step == 1 && !pluginAttempted)
        {
            await RunPluginsAsync();
        }
        else
        {
            RenderStep();
        }
    }

    private async void OnBack(object? sender, RoutedEventArgs e)
    {
        if (!busy && await SaveCurrentAsync())
        {
            step--;
            RenderStep();
        }
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close();

    private async void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (savedForClose || (!busy && CurrentFile is null)) return;

        e.Cancel = true;
        if (busy) return;

        var save = SaveCurrentAsync();
        if (save.IsCompletedSuccessfully)
        {
            e.Cancel = !save.Result;
            return;
        }

        if (await save)
        {
            savedForClose = true;
            Close();
        }
    }

    private void AddProviderInput(MetadataProviderMatch match)
    {
        var input = new LabeledTextBox { Label = Format(AppUiKeys.MissingDataProviderId, match.Provider.DisplayName) };
        if (match.Candidates.Count > 0)
        {
            var picker = new LabeledSelect
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Classes = { "wrap-options" },
                PlaceholderText = Format(AppUiKeys.MissingDataProviderCandidate, match.Provider.DisplayName),
                Options = match.Candidates.Select(candidate => new SelectOption(
                    string.IsNullOrEmpty(candidate.Details)
                        ? $"{candidate.Title} ({candidate.ProviderId})"
                        : $"{candidate.Title} ({candidate.Details}, {candidate.ProviderId})",
                    candidate.ProviderId)).ToArray()
            };
            Avalonia.Automation.AutomationProperties.SetName(picker, picker.PlaceholderText);
            picker.PropertyChanged += (_, change) =>
            {
                if (change.Property == LabeledSelect.SelectedValueProperty && picker.SelectedValue is string id)
                {
                    input.Text = id;
                }
            };
            Form.Children.Add(picker);
        }
        Form.Children.Add(input);
        providerInputs.Add(match.Provider.ProviderIdProperty, input);
    }

    private async Task<bool> SaveCurrentAsync()
    {
        if (CurrentFile is not { } file) return true;

        try
        {
            editor.Save(file.Id, inputs.ToDictionary(pair => pair.Key, pair => pair.Value.Text));
            if (sources is not null && providerInputs.Count > 0)
            {
                var saved = editor.SaveProviderIds(file.Id, sources.Suggestions.Providers,
                    providerInputs.ToDictionary(pair => pair.Key, pair => pair.Value.Text));
                if (saved.Count > 0)
                {
                    SetBusy(true);
                    await editor.FetchProviderMetadataAsync(file.Id, sources, saved, CancellationToken.None);
                }
            }
            return true;
        }
        catch (Exception)
        {
            SaveError.IsVisible = true;
            return false;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void SetBusy(bool value)
    {
        busy = value;
        Form.IsEnabled = !value;
        NextButton.IsEnabled = !value;
        BackButton.IsEnabled = !value && step > 0;
        CloseButton.IsEnabled = !value;
    }

    private async Task RunPluginsAsync()
    {
        pluginAttempted = true;
        var canEnrich = metadata?.IsAvailable == true;
        var canDescribe = descriptions?.GetProviderInfo().IsEnabled == true;
        if (!canEnrich && !canDescribe && sources is not { Suggestions.Providers.Count: > 0 })
        {
            pluginStatus = Text(AppUiKeys.MissingDataUnavailable);
            RenderStep();
            return;
        }

        busy = true;
        pluginStatus = Text(AppUiKeys.MissingDataRunning);
        RenderStep();
        try
        {
            if (sources is { Suggestions.Providers.Count: > 0 })
            {
                foreach (var file in files)
                {
                    var found = await editor.SuggestMetadataAsync(file.Id, sources.Suggestions, CancellationToken.None);
                    matches[file.Id] = found;
                    var automatic = found.Where(match => match.AutomaticMatch is not null)
                        .ToDictionary(match => match.Provider.ProviderIdProperty, match => match.AutomaticMatch?.ProviderId);
                    editor.SaveProviderIds(file.Id, sources.Suggestions.Providers, automatic);
                    await editor.FetchProviderMetadataAsync(file.Id, sources, sources.Suggestions.Providers, CancellationToken.None);
                }
            }

            var ids = files.Where(file => editor.GetMissingFields(file.Id).Count > 0)
                .Select(file => file.Id).ToArray();
            var completed = 0;
            var failed = 0;
            IProgress<int> progress = new Progress<int>(count =>
            {
                if (busy)
                {
                    StepRing.Value = Math.Max(StepRing.Value, 1d + (double)count / ids.Length);
                }
            });
            await Parallel.ForEachAsync(ids, new ParallelOptions { MaxDegreeOfParallelism = 2 },
                async (id, cancellationToken) =>
                {
                    try
                    {
                        if (canEnrich)
                        {
                            await metadata!.EnrichAsync(id, cancellationToken, preserveMissingFacts: true);
                        }
                        if (canDescribe)
                        {
                            await descriptions!.GenerateAsync(id, regenerate: true, cancellationToken,
                                fillMissingData: true);
                        }
                    }
                    catch (Exception)
                    {
                        Interlocked.Increment(ref failed);
                    }
                    progress.Report(Interlocked.Increment(ref completed));
                });
            pluginStatus = failed == 0
                ? Text(AppUiKeys.MissingDataAutomaticDone)
                : Format(AppUiKeys.MissingDataAutomaticResult, failed);
        }
        catch (Exception)
        {
            pluginStatus = Text(AppUiKeys.MissingDataUnavailable);
        }
        finally
        {
            busy = false;
            RenderStep();
        }
    }

    private static string Text(string key) => LocalizationService.Current.Get(key);

    private static string Format(string key, params object[] arguments) =>
        string.Format(System.Globalization.CultureInfo.CurrentCulture, Text(key), arguments);
}
