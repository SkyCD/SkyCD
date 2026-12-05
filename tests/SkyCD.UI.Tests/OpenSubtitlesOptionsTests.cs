using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.Plugin.Metadata.OpenSubtitles.Configuration;
using SkyCD.Plugin.Metadata.OpenSubtitles.Views;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.SDK.Localization;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

[Trait("HostPlugin", "SkyCD.Plugin.Metadata.OpenSubtitles")]
public sealed class OpenSubtitlesOptionsTests
{
    private const string LocalizationNamespace = "plugins.skycd.metadata-opensubtitles";

    [AvaloniaFact]
    public void KeySetupShowsLocalizedStepsAndAnOfficialLink()
    {
        using var host = ShowPage(new RecordingDialogApi(), (_, _) => Task.FromResult(OpenSubtitlesSettingsText.TestSucceeded));

        var localization = LocalizationService.Current;
        var instructions = localization.Get(OpenSubtitlesSettingsText.Instructions);
        var text = Assert.Single(host.Window.GetVisualDescendants().OfType<TextBlock>(),
            candidate => candidate.Text == instructions);
        Assert.True(text.IsEffectivelyVisible);
        Assert.Equal(4, instructions.Split('\n').Length);

        var link = Assert.Single(host.Window.GetVisualDescendants().OfType<HyperlinkButton>());
        Assert.True(link.IsEffectivelyVisible);
        Assert.True(link.Focusable);
        Assert.Equal(localization.Get(OpenSubtitlesSettingsText.ApiConsumers), link.Content);
        Assert.Equal(link.Content, Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(link).GetName());
        Assert.Equal(new Uri("https://www.opensubtitles.com/en/consumers"), link.NavigateUri);
    }

    [AvaloniaFact]
    public void TestUsesTheEnteredKeyAndShowsASpinnerUntilTheResultDialogAppears()
    {
        var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialogs = new RecordingDialogApi();
        var calls = 0;
        string? testedKey = null;
        using var host = ShowPage(dialogs, (key, _) =>
        {
            Interlocked.Increment(ref calls);
            testedKey = key;
            return completion.Task;
        });
        host.KeyBox.Text = "  secret-key  ";
        var button = host.Button;

        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PumpUntil(() => Volatile.Read(ref calls) > 0, "the OpenSubtitles test never started");

        Assert.Equal("secret-key", testedKey);
        Assert.IsType<Arc>(button.Content);
        Assert.False(button.IsEnabled);
        Assert.Equal(LocalizationService.Current.Get(OpenSubtitlesSettingsText.TestRunning),
            AutomationProperties.GetName(button));

        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, Volatile.Read(ref calls));

        completion.SetResult(OpenSubtitlesSettingsText.TestSucceeded);
        PumpUntil(() => dialogs.Questions.Count > 0, "the result dialog never appeared");

        var question = Assert.Single(dialogs.Questions);
        Assert.Equal(LocalizationService.Current.Get(OpenSubtitlesSettingsText.TestResultTitle), question.Title);
        Assert.Equal(LocalizationService.Current.Get(OpenSubtitlesSettingsText.TestSucceeded), question.Question);
        Assert.Equal(QuestionButtons.Ok, question.Buttons);
        PumpUntil(() => button.Content is not Arc && button.IsEnabled, "the test button was not restored");
    }

    [AvaloniaFact]
    public void FailedTestReportsAnActionableDialog()
    {
        var dialogs = new RecordingDialogApi();
        using var host = ShowPage(dialogs, (_, _) => Task.FromResult(OpenSubtitlesSettingsText.TestFailed));

        host.Button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PumpUntil(() => dialogs.Questions.Count > 0, "the failure dialog never appeared");

        var question = Assert.Single(dialogs.Questions);
        Assert.Equal(LocalizationService.Current.Get(OpenSubtitlesSettingsText.TestResultTitle), question.Title);
        Assert.Equal(LocalizationService.Current.Get(OpenSubtitlesSettingsText.TestFailed), question.Question);
        PumpUntil(() => host.Button.Content is not Arc && host.Button.IsEnabled,
            "the test button was not restored");
    }

    [AvaloniaFact]
    public void MissingKeyReportsAnActionableDialog()
    {
        var dialogs = new RecordingDialogApi();
        using var host = ShowPage(dialogs, (_, _) => Task.FromResult(OpenSubtitlesSettingsText.TestMissingKey));

        host.Button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PumpUntil(() => dialogs.Questions.Count > 0, "the missing key dialog never appeared");

        Assert.Equal(LocalizationService.Current.Get(OpenSubtitlesSettingsText.TestMissingKey),
            Assert.Single(dialogs.Questions).Question);
        PumpUntil(() => host.Button.Content is not Arc && host.Button.IsEnabled,
            "the test button was not restored");
    }

    [AvaloniaFact]
    public void ClosingThePageCancelsTheTestWithoutShowingAResult()
    {
        var dialogs = new RecordingDialogApi();
        var host = ShowPage(dialogs, async (_, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return OpenSubtitlesSettingsText.TestSucceeded;
        });
        var button = host.Button;

        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PumpUntil(() => button.Content is Arc, "the OpenSubtitles test never started");

        host.Dispose();
        PumpUntil(() => button.Content is not Arc && button.IsEnabled, "the test button was not restored");
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(dialogs.Questions);
    }

    private static PageHost ShowPage(RecordingDialogApi dialogs,
        Func<string?, CancellationToken, Task<string>> testKey)
    {
        LocalizationService.Current.Register(LocalizationNamespace,
            new CatalogProvider(OpenSubtitlesSettingsText.Catalogs));
        var view = new OpenSubtitlesSettingsView(
            new OpenSubtitlesSettings(System.IO.Path.Combine(System.IO.Path.GetTempPath(),
                "skycd-opensubtitles-" + Guid.NewGuid().ToString("N") + ".key")),
            dialogs,
            testKey);
        var window = new Window { Content = view, Width = 520, Height = 360 };
        window.Show();
        window.UpdateLayout();
        var button = Assert.Single(view.GetVisualDescendants().OfType<Button>(),
            candidate => candidate.Name == "OpenSubtitlesTestButton");
        var keyBox = Assert.Single(view.GetVisualDescendants().OfType<TextBox>());
        return new PageHost(window, button, keyBox);
    }

    private sealed class PageHost(Window window, Button button, TextBox keyBox) : IDisposable
    {
        public Window Window { get; } = window;

        public Button Button { get; } = button;

        public TextBox KeyBox { get; } = keyBox;

        public void Dispose() => Window.Close();
    }

    private static void PumpUntil(Func<bool> condition, string message)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                Assert.Fail(message);
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }

        Dispatcher.UIThread.RunJobs();
    }

    private sealed class RecordingDialogApi : IHostDialogApi
    {
        public List<QuestionRequest> Questions { get; } = new();

        public Task<QuestionResult> AskAsync(QuestionRequest request)
        {
            Questions.Add(request);
            return Task.FromResult(QuestionResult.Ok);
        }

        public Task ShowAsync(HostWindowRequest request) => Task.CompletedTask;
    }

    private sealed class CatalogProvider(IReadOnlyDictionary<string, string> catalogs) : ITranslationProvider
    {
        public IReadOnlyDictionary<string, string> GetTranslations() => catalogs;
    }
}
