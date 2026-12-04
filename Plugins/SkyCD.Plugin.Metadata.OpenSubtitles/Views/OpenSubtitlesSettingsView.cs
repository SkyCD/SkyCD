using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using SkyCD.Plugin.Metadata.OpenSubtitles.Configuration;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.UI.Configuration;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Metadata.OpenSubtitles.Views;

internal sealed class OpenSubtitlesSettingsView : StackPanel, IDeferredPluginSettings
{
    private readonly OpenSubtitlesSettings settings;
    private readonly IHostDialogApi? dialogApi;
    private readonly Func<string?, CancellationToken, Task<string>> testKey;
    private readonly TextBox apiKey;
    private readonly Button test;
    private readonly TextBlock status;
    private readonly Arc spinner;
    private readonly RotateTransform spinnerAngle = new();
    private readonly DispatcherTimer spinnerTimer;
    private IDisposable? testContentBinding;
    private IDisposable? testNameBinding;
    private IDisposable? statusBinding;
    private CancellationTokenSource? activeTest;
    private string? preparedKey;
    private bool pageClosed;

    public OpenSubtitlesSettingsView(OpenSubtitlesSettings settings, IHostDialogApi? dialogApi = null,
        Func<string?, CancellationToken, Task<string>>? testKey = null)
    {
        this.settings = settings;
        this.dialogApi = dialogApi;
        this.testKey = testKey ?? OpenSubtitlesKeyTest.RunAsync;
        apiKey = new TextBox { Text = settings.ReadKey(), PasswordChar = '●' };
        VerticalAlignment = VerticalAlignment.Top;
        Bind(SpacingProperty, this.GetResourceObservable("SkySpaceSm"));

        var label = new TextBlock();
        label.Bind(TextBlock.TextProperty, TranslateExtension.CreateBinding(OpenSubtitlesSettingsText.ApiKey));
        AutomationProperties.SetLabeledBy(apiKey, label);
        test = new Button
        {
            Name = "OpenSubtitlesTestButton",
            Classes = { "text-action" },
            VerticalAlignment = VerticalAlignment.Center
        };
        BindTestContent(OpenSubtitlesSettingsText.TestProvider);
        BindTestName(OpenSubtitlesSettingsText.TestProvider);
        var keyRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Children = { apiKey, test }
        };
        Grid.SetColumn(test, 1);
        keyRow.Bind(Grid.ColumnSpacingProperty, keyRow.GetResourceObservable("SkySpaceSm"));
        var field = new StackPanel { Children = { label, keyRow } };
        field.Bind(SpacingProperty, field.GetResourceObservable("SkySpaceXxs"));

        var usage = new TextBlock { TextWrapping = TextWrapping.Wrap };
        usage.Bind(TextBlock.TextProperty, TranslateExtension.CreateBinding(OpenSubtitlesSettingsText.TestUsage));
        status = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        spinner = new Arc
        {
            Name = "OpenSubtitlesTestSpinner",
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
        spinnerTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        spinnerTimer.Tick += (_, _) => spinnerAngle.Angle = (spinnerAngle.Angle + 30) % 360;

        var instructions = new TextBlock { TextWrapping = TextWrapping.Wrap };
        instructions.Bind(TextBlock.TextProperty, TranslateExtension.CreateBinding(OpenSubtitlesSettingsText.Instructions));
        var link = new HyperlinkButton
        {
            NavigateUri = new Uri("https://www.opensubtitles.com/en/consumers")
        };
        link.Bind(ContentControl.ContentProperty, TranslateExtension.CreateBinding(OpenSubtitlesSettingsText.ApiConsumers));

        Children.Add(field);
        Children.Add(usage);
        Children.Add(status);
        Children.Add(instructions);
        Children.Add(link);

        test.Click += TestClicked;
        DetachedFromVisualTree += (_, _) =>
        {
            pageClosed = true;
            spinnerTimer.Stop();
            activeTest?.Cancel();
        };
    }

    internal void PrepareSettings() => preparedKey = apiKey.Text?.Trim() ?? string.Empty;

    public string? CommitPreparedSettings()
    {
        if (preparedKey is null) return null;

        try
        {
            settings.WriteKey(preparedKey);
            preparedKey = null;
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return LocalizationService.Current.Get(OpenSubtitlesSettingsText.SaveFailed);
        }
    }

    private async void TestClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (activeTest is not null) return;

        using var lifetime = new CancellationTokenSource();
        activeTest = lifetime;
        SetTesting(true);
        ShowStatus(null);
        string? resultKey = null;
        try
        {
            resultKey = await testKey(apiKey.Text?.Trim(), lifetime.Token);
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
    }

    private void BindTestContent(string key)
    {
        testContentBinding?.Dispose();
        testContentBinding = test.Bind(ContentControl.ContentProperty, TranslateExtension.CreateBinding(key));
    }

    private void BindTestName(string key)
    {
        testNameBinding?.Dispose();
        testNameBinding = test.Bind(AutomationProperties.NameProperty, TranslateExtension.CreateBinding(key));
    }

    private void ShowStatus(string? textKey)
    {
        statusBinding?.Dispose();
        status.IsVisible = textKey is not null;
        statusBinding = textKey is null ? null :
            status.Bind(TextBlock.TextProperty, TranslateExtension.CreateBinding(textKey));
    }

    private void SetTesting(bool testing)
    {
        test.IsEnabled = apiKey.IsEnabled = !testing;
        spinnerTimer.Stop();
        if (testing)
        {
            testContentBinding?.Dispose();
            testContentBinding = null;
            test.Content = spinner;
            BindTestName(OpenSubtitlesSettingsText.TestRunning);
            spinnerTimer.Start();
            return;
        }

        test.Content = null;
        BindTestContent(OpenSubtitlesSettingsText.TestProvider);
        BindTestName(OpenSubtitlesSettingsText.TestProvider);
    }

    private async Task ShowResultAsync(string resultKey)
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
                LocalizationService.Current.Get(OpenSubtitlesSettingsText.TestResultTitle),
                LocalizationService.Current.Get(resultKey),
                QuestionButtons.Ok));
        }
        catch (Exception)
        {
            // A host that cannot show the dialog still gets the inline message.
            ShowStatus(resultKey);
        }
    }
}
