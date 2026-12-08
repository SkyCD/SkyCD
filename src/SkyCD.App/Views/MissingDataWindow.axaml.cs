using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SkyCD.Documents;
using SkyCD.Presentation.MediaCache;
using SkyCD.UI.Controls.Inputs;
using SkyCD.UI.Localization;

namespace SkyCD.App.Views;

public sealed partial class MissingDataWindow : Window
{
    private readonly CatalogDocument[] files;
    private readonly MissingDataEditor editor;
    private readonly AiDescriptionService? descriptions;
    private readonly CatalogMetadataWorkflow? metadata;
    private readonly Dictionary<string, TextBox> inputs = new(StringComparer.OrdinalIgnoreCase);
    private int step;
    private bool busy;
    private bool pluginAttempted;
    private string pluginStatus = string.Empty;

    public MissingDataWindow(CatalogDocument[] files, MissingDataEditor editor, AiDescriptionService? descriptions,
        CatalogMetadataWorkflow? metadata = null)
    {
        this.files = files;
        this.editor = editor;
        this.descriptions = descriptions;
        this.metadata = metadata;
        InitializeComponent();
        Closing += (_, args) => args.Cancel = busy || !SaveCurrent();
        RenderStep();
    }

    private int LastStep => files.Length + 2;
    private CatalogDocument? CurrentFile => step > 1 && step < LastStep ? files[step - 2] : null;

    private void RenderStep()
    {
        PageScroll.Offset = default;
        Form.Children.Clear();
        inputs.Clear();
        SaveError.IsVisible = false;
        StepText.Text = Format(UiKeys.MissingDataStep, step + 1, LastStep + 1);
        StepRing.Maximum = LastStep;
        StepRing.Value = step == 1 && !busy ? 2 : step;
        BackButton.IsEnabled = !busy && step > 0;
        NextButton.IsEnabled = !busy;
        CloseButton.IsEnabled = !busy;
        CloseButton.IsVisible = step != LastStep;
        CloseButton.Content = Text(CurrentFile is null ? UiKeys.Cancel : UiKeys.Close);
        NextButton.Content = Text(step == LastStep ? UiKeys.MissingDataFinish : UiKeys.Next);

        if (step == 0)
        {
            Heading.Text = Text(UiKeys.MissingDataWelcome);
            Instructions.Text = Format(UiKeys.MissingDataIntro, files.Length);
        }
        else if (step == 1)
        {
            Heading.Text = Text(UiKeys.MissingDataAutomatic);
            Instructions.Text = pluginStatus;
        }
        else if (CurrentFile is { } file)
        {
            Heading.Text = file.Name;
            var fields = editor.GetMissingFields(file.Id);
            Instructions.Text = fields.Count == 0 ? Text(UiKeys.MissingDataNoFields) : string.Empty;
            foreach (var field in fields)
            {
                var labelText = MediaMetadataValueFormatter.ResolveLabel(field);
                var input = new LabeledTextBox { Label = labelText, AcceptsReturn = field.Equals("Description", StringComparison.OrdinalIgnoreCase) };
                Form.Children.Add(input);
                inputs.Add(field, input);
            }
        }
        else
        {
            Heading.Text = Text(UiKeys.MissingDataComplete);
            var remaining = files.Count(file => editor.GetMissingFields(file.Id).Count > 0);
            Instructions.Text = remaining == 0
                ? Text(UiKeys.MissingDataSaved)
                : Format(UiKeys.MissingDataRemaining, remaining);
        }

        Instructions.IsVisible = !string.IsNullOrEmpty(Instructions.Text);
    }

    private async void OnNext(object? sender, RoutedEventArgs e)
    {
        if (!SaveCurrent())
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

    private void OnBack(object? sender, RoutedEventArgs e)
    {
        if (SaveCurrent())
        {
            step--;
            RenderStep();
        }
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close();

    private bool SaveCurrent()
    {
        if (CurrentFile is not { } file || inputs.Count == 0)
        {
            return true;
        }

        try
        {
            editor.Save(file.Id, inputs.ToDictionary(pair => pair.Key, pair => pair.Value.Text));
            return true;
        }
        catch (Exception)
        {
            SaveError.IsVisible = true;
            return false;
        }
    }

    private async Task RunPluginsAsync()
    {
        pluginAttempted = true;
        var canEnrich = metadata?.IsAvailable == true;
        var canDescribe = descriptions?.GetProviderInfo().IsEnabled == true;
        if (!canEnrich && !canDescribe)
        {
            pluginStatus = Text(UiKeys.MissingDataUnavailable);
            RenderStep();
            return;
        }

        busy = true;
        pluginStatus = Text(UiKeys.MissingDataRunning);
        RenderStep();
        try
        {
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
                ? Text(UiKeys.MissingDataAutomaticDone)
                : Format(UiKeys.MissingDataAutomaticResult, failed);
        }
        catch (Exception)
        {
            pluginStatus = Text(UiKeys.MissingDataUnavailable);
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
