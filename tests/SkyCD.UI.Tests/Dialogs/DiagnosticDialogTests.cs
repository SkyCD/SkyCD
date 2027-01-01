using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Plugins;
using SkyCD.TestSupport;
using SkyCD.UI.Controls.Progress;
using SkyCD.UI.Dialogs;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class DiagnosticDialogTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiagnosticSaveHandlesCancellationSuccessAndWriteFailure(bool pluginReport)
    {
        using var workspace = new TestWorkspace();
        var openedUrls = new List<string>();
        var localization = LocalizationService.Current;
        using var output = new MemoryStream(Encoding.UTF8.GetBytes(new string('x', 8192)));
        var progress = new AddingProgressDialogViewModel();
        Window window = pluginReport
            ? CreatePluginWindow(workspace.Root, openedUrls)
            : new AddingProgressWindow(_ => null) { DataContext = progress };
        TaskCompletionSource<IStorageFile?> picker = new();
        FilePickerSaveOptions? options = null;
        var provider = FilePickerTests.CreateProxy<IStorageProvider>((method, args) =>
        {
            Assert.Equal(nameof(IStorageProvider.SaveFilePickerAsync), method.Name);
            options = Assert.IsType<FilePickerSaveOptions>(args![0]);
            return picker.Task;
        });
        typeof(TopLevel).GetField("_storageProvider", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(window, provider);

        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var saveLabel = pluginReport ? "Save diagnostics ZIP…" : localization.Get(AppUiKeys.ScanIssuesSaveAsText);
            if (window is AddingProgressWindow adding)
            {
                var originalLog = Assert.Single(adding.GetVisualDescendants().OfType<OperationLogViewer>());
                var originalProgress = Assert.Single(adding.GetVisualDescendants().OfType<ProgressBar>());
                var exportButton = adding.FindControl<Button>("SaveScanIssues")!;
                Assert.False(exportButton.IsEffectivelyVisible);
                adding.CompleteOperation(
                    progress: progress,
                    scanIssues: [
                        new(Severity: ScanIssueSeverity.Warning, ItemPath: "disc/file.txt", Message: "Cannot read file"),
                        new(Severity: ScanIssueSeverity.Error, ItemPath: null, Message: "Scan stopped")
                    ]);
                Dispatcher.UIThread.RunJobs();
                Assert.True(progress.IsCloseMode);
                Assert.True(adding.IsVisible);
                Assert.Empty(adding.GetVisualDescendants().OfType<TabControl>());
                Assert.Same(originalLog, Assert.Single(adding.GetVisualDescendants().OfType<OperationLogViewer>()));
                Assert.Same(originalProgress, Assert.Single(adding.GetVisualDescendants().OfType<ProgressBar>()));
                Assert.True(exportButton.IsEffectivelyVisible);

                var close = FindButton(adding, localization.Get(UiKeys.Close));
                var exportOrigin = exportButton.TranslatePoint(default, adding)!.Value;
                var closeOrigin = close.TranslatePoint(default, adding)!.Value;
                Assert.Equal(closeOrigin.Y + close.Bounds.Height / 2,
                    exportOrigin.Y + exportButton.Bounds.Height / 2, precision: 1);
                Assert.True(exportOrigin.X + exportButton.Bounds.Width < closeOrigin.X);
            }
            else
            {
                Assert.Equal(new[] { "Open GitHub issue form…", saveLabel, "Don't send" },
                    window.FindControl<WrapPanel>("Actions")!.Children.OfType<Button>()
                        .Where(button => button.IsEffectivelyVisible).Select(button => button.Content));
            }

            var save = FindButton(window, saveLabel);
            var feedback = window.FindControl<TextBlock>(pluginReport ? "Feedback" : "ExportFeedback")!;
            Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(feedback));

            Click(save);
            Assert.False(save.IsEffectivelyEnabled);
            Assert.Equal(pluginReport ? "zip" : "txt", options?.DefaultExtension);
            picker.SetResult(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(save.IsEffectivelyEnabled);
            Assert.True(string.IsNullOrEmpty(feedback.Text));

            picker = new();
            Click(save);
            var fileDisposed = false;
            picker.SetResult(FilePickerTests.CreateProxy<IStorageFile>((method, _) =>
            {
                if (method.Name == nameof(IStorageFile.OpenWriteAsync))
                {
                    return Task.FromResult<Stream>(output);
                }

                Assert.Equal(nameof(IDisposable.Dispose), method.Name);
                fileDisposed = true;
                return null;
            }));
            Dispatcher.UIThread.RunJobs();
            Assert.True(save.IsEffectivelyEnabled);
            Assert.True(fileDisposed);
            Assert.Equal(pluginReport ? "Diagnostics saved." : localization.Get(AppUiKeys.ScanIssuesSaved),
                feedback.Text);

            if (pluginReport)
            {
                using var archive = new ZipArchive(new MemoryStream(output.ToArray()));
                var entry = Assert.Single(archive.Entries);
                Assert.Equal("report.json", entry.FullName);
                using var reader = new StreamReader(entry.Open());
                using var report = JsonDocument.Parse(await reader.ReadToEndAsync());
                var exported = report.RootElement.EnumerateArray().Select(field => (
                    Label: field.GetProperty("Label").GetString(),
                    Value: field.GetProperty("Value").GetString()));
                var preview = Assert.Single(window.GetVisualDescendants().OfType<OperationLogViewer>());
                var displayed = preview.GetVisualDescendants().OfType<SelectableTextBlock>()
                    .Select(value => (
                        Label: Assert.IsType<TextBlock>(AutomationProperties.GetLabeledBy(value)).Text,
                        Value: value.Text));
                Assert.Equal(displayed, exported);
            }
            else
            {
                Assert.Equal(
                    $"[{localization.Get(AppUiKeys.ScanIssueWarning)}] disc/file.txt — Cannot read file{Environment.NewLine}" +
                    $"[{localization.Get(AppUiKeys.ScanIssueError)}] Scan stopped{Environment.NewLine}",
                    Encoding.UTF8.GetString(output.ToArray()));
            }

            picker = new();
            Click(save);
            picker.SetResult(FilePickerTests.CreateProxy<IStorageFile>((method, _) => method.Name switch
            {
                nameof(IStorageFile.OpenWriteAsync) => Task.FromResult<Stream>(new FailingOutputStream()),
                nameof(IDisposable.Dispose) => null,
                _ => throw new NotSupportedException(method.Name)
            }));
            Dispatcher.UIThread.RunJobs();
            Assert.True(save.IsEffectivelyEnabled);
            Assert.Equal(pluginReport ? "Could not save diagnostics. You can retry or close this dialog." :
                localization.Get(AppUiKeys.ScanIssuesSaveFailed), feedback.Text);
            Assert.Empty(openedUrls);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void PluginReportOpensGitHubDraftOnlyOnExplicitReview()
    {
        using var workspace = new TestWorkspace();
        var openedUrls = new List<string>();
        var window = CreatePluginWindow(workspace.Root, openedUrls);
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var preview = Assert.Single(window.GetVisualDescendants().OfType<OperationLogViewer>());
            Assert.True(Assert.Single(preview.GetVisualDescendants().OfType<ScrollViewer>()).Focus());
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.Empty(openedUrls);

            Assert.Empty(window.GetVisualDescendants().OfType<CheckBox>());

            Click(FindButton(window, "Open GitHub issue form…"));
            var draft = Assert.Single(openedUrls);
            Assert.StartsWith("https://github.com/SkyCD/SkyCD/issues/new?", draft);
            var body = Uri.UnescapeDataString(draft[(draft.IndexOf("&body=", StringComparison.Ordinal) + 6)..]);
            const string openingFence = "```json\n";
            var jsonStart = body.IndexOf(openingFence, StringComparison.Ordinal) + openingFence.Length;
            var jsonEnd = body.LastIndexOf("\n```", StringComparison.Ordinal);
            AssertReportPreview(window, body[jsonStart..jsonEnd]);

            Click(FindButton(window, "Don't send"));
            Assert.False(window.IsVisible);
            Assert.Single(openedUrls);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ReportPreparationFailureLeavesOnlyDismissal()
    {
        using var workspace = new TestWorkspace();
        var blockedDirectory = workspace.CreateFile("diagnostics", "This path already exists as a file.");
        var openedUrls = new List<string>();
        var window = CreatePluginWindow(blockedDirectory, openedUrls);
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var actions = window.FindControl<WrapPanel>("Actions")!.Children.OfType<Button>()
                .Where(button => button.IsEffectivelyVisible);
            var close = Assert.Single(actions);
            Assert.Equal("Don't send", close.Content);
            Assert.Contains("Could not prepare diagnostics", window.FindControl<TextBlock>("Feedback")!.Text);
            Click(close);
            Assert.False(window.IsVisible);
            Assert.Empty(openedUrls);
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertReportPreview(Window window, string json)
    {
        Assert.DoesNotContain("private-test-value", json);
        using var document = JsonDocument.Parse(json);
        var report = document.RootElement;
        var failure = report.GetProperty("Failure");
        Assert.False(report.TryGetProperty("FollowFixes", out _));

        var localization = LocalizationService.Current;
        var values = window.GetVisualDescendants().OfType<OperationLogViewer>().Single()
            .GetVisualDescendants().OfType<SelectableTextBlock>()
            .ToDictionary(value => Assert.IsType<TextBlock>(AutomationProperties.GetLabeledBy(value)).Text!,
                value => value.Text);
        Assert.Equal(report.EnumerateObject().Count() - 1 + failure.EnumerateObject().Count(), values.Count);
        Assert.All(values.Values, value => Assert.DoesNotContain("private-test-value", value));
        AssertField(AppUiKeys.PluginReportName, failure.GetProperty("PluginName").GetString());
        AssertField(AppUiKeys.PluginVersionLabel, failure.GetProperty("PluginVersion").GetString());
        AssertField(AppUiKeys.PluginReportOperation, failure.GetProperty("Operation").GetString());
        AssertField(AppUiKeys.PluginReportErrorType, failure.GetProperty("ExceptionType").GetString());
        AssertField(AppUiKeys.PluginReportHostVersion, report.GetProperty("HostVersion").GetString());
        AssertField(AppUiKeys.PluginReportId, report.GetProperty("ReportId").GetString());
        AssertField(AppUiKeys.PluginReportInstallationId, report.GetProperty("InstallationId").GetString());
        AssertField(AppUiKeys.PluginIdentityLabel, failure.GetProperty("PluginId").GetString());
        AssertField(AppUiKeys.PluginReportIdentityHash, failure.GetProperty("PluginIdentity").GetString());
        AssertField(AppUiKeys.PluginReportFingerprint, failure.GetProperty("Fingerprint").GetString());
        AssertField(AppUiKeys.PluginReportFormatVersion, report.GetProperty("SchemaVersion").GetInt32().ToString());

        void AssertField(string key, string? expected) => Assert.Equal(expected, values[localization.Get(key)]);
    }

    private static DiagnosticDialog CreatePluginWindow(string directory, List<string> openedUrls)
    {
        var window = PluginErrorDialog.Create(
            failure: PluginFailure.Create(
                pluginType: typeof(DiagnosticDialogTests),
                operation: "menu",
                exception: new IOException("private-test-value")),
            duringStartup: false,
            diagnosticsDirectory: directory);
        Func<Uri, Task<bool>> launcher = uri =>
        {
            openedUrls.Add(uri.AbsoluteUri);
            return Task.FromResult(true);
        };
        typeof(DiagnosticDialog).GetProperty("LaunchUriAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(window, launcher);
        return window;
    }

    private static Button FindButton(Window window, string label) =>
        window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, label));

    private static void Click(Button button)
    {
        var peer = ControlAutomationPeer.CreatePeerForElement(button);
        Assert.IsAssignableFrom<IInvokeProvider>(peer.GetProvider<IInvokeProvider>()).Invoke();
        Dispatcher.UIThread.RunJobs();
    }

    private sealed class FailingOutputStream : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count) =>
            throw new IOException("Test write failure");

        public override void Write(ReadOnlySpan<byte> buffer) =>
            throw new IOException("Test write failure");

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, System.Threading.CancellationToken cancellationToken = default) =>
            ValueTask.FromException(new IOException("Test write failure"));
    }
}
