using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SkyCD.Documents;
using SkyCD.Presentation.MediaCache;
using SkyCD.UI.Localization;

namespace SkyCD.App.Views;

public sealed partial class MissingDataWindow : Window
{
    private readonly CatalogDocument[] files;
    private readonly MissingDataEditor editor;
    private readonly AiDescriptionService? descriptions;
    private readonly Dictionary<string, TextBox> inputs = new(StringComparer.OrdinalIgnoreCase);
    private int step;
    private int pluginCompleted;
    private bool busy;
    private bool pluginAttempted;
    private string pluginStatus = string.Empty;

    public MissingDataWindow(CatalogDocument[] files, MissingDataEditor editor, AiDescriptionService? descriptions)
    {
        this.files = files;
        this.editor = editor;
        this.descriptions = descriptions;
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
        StepProgress.Maximum = LastStep;
        StepProgress.Value = step == 1 && !busy ? 2 : step;
        BackButton.IsEnabled = !busy && step > 0;
        NextButton.IsEnabled = !busy;
        CloseButton.IsEnabled = !busy;
        CloseButton.IsVisible = step != LastStep;
        CloseButton.Content = Text(CurrentFile is null ? UiKeys.Cancel : UiKeys.Close);
        NextButton.Content = Text(step == LastStep ? UiKeys.MissingDataFinish : UiKeys.MissingDataNext);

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
                var input = new TextBox { AcceptsReturn = field.Equals("Description", StringComparison.OrdinalIgnoreCase) };
                var label = new Label
                {
                    Content = new TextBlock { Text = labelText, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                    Target = input
                };
                AutomationProperties.SetName(input, labelText);
                Form.Children.Add(label);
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
        if (descriptions?.GetProviderInfo().IsEnabled != true)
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
            var progress = new Progress<AiDescriptionBatchProgress>(value =>
            {
                if (busy)
                {
                    pluginCompleted = Math.Max(pluginCompleted, value.Completed);
                    StepProgress.Value = 1d + (double)pluginCompleted / value.Total;
                }
            });
            var result = await Task.Run(() => descriptions.GenerateBatchAsync(ids, regenerate: true, progress,
                CancellationToken.None, fillMissingData: true));
            pluginStatus = result.FailedCount == 0
                ? Text(UiKeys.MissingDataAutomaticDone)
                : Format(UiKeys.MissingDataAutomaticResult, result.FailedCount);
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
