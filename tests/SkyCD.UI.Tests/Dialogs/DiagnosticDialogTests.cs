using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.Scanning;
using SkyCD.SDK.Plugins;
using SkyCD.TestSupport;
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
        var window = pluginReport
            ? (Window)CreatePluginWindow(workspace.Root, openedUrls)
            : new ScanIssuesWindow([
                new(ScanIssueSeverity.Warning, "disc/file.txt", "Cannot read file"),
                new(ScanIssueSeverity.Error, null, "Scan stopped")
            ]);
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
            var save = FindButton(window, pluginReport ? "Save diagnostics ZIP…" :
                localization.Get(AppUiKeys.ScanIssuesSaveAsText));
            var feedback = window.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Name == "Feedback");
            Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(feedback));

            Click(save);
            Assert.False(save.IsEnabled);
            Assert.Equal(pluginReport ? "zip" : "txt", options?.DefaultExtension);
            picker.SetResult(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(save.IsEnabled);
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
            Assert.True(save.IsEnabled);
            Assert.True(fileDisposed);
            Assert.Equal(pluginReport ? "Diagnostics saved." : localization.Get(AppUiKeys.ScanIssuesSaved),
                feedback.Text);

            if (pluginReport)
            {
                var preview = Assert.Single(window.GetVisualDescendants().OfType<TextBox>());
                using var archive = new ZipArchive(new MemoryStream(output.ToArray()));
                var entry = Assert.Single(archive.Entries);
                Assert.Equal("report.json", entry.FullName);
                using var reader = new StreamReader(entry.Open());
                Assert.Equal(preview.Text, await reader.ReadToEndAsync());
                Assert.DoesNotContain("private-test-value", preview.Text);
            }
            else
            {
                var list = Assert.Single(window.GetVisualDescendants().OfType<ListBox>());
                Assert.Equal(window.Title, AutomationProperties.GetName(list));
                Assert.Equal(SelectionMode.Multiple, list.SelectionMode);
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
            Assert.True(save.IsEnabled);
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
            var preview = Assert.Single(window.GetVisualDescendants().OfType<TextBox>());
            Assert.True(preview.IsReadOnly);
            Assert.True(preview.Focus());
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.Empty(openedUrls);

            var follow = Assert.Single(window.GetVisualDescendants().OfType<CheckBox>());
            follow.IsChecked = true;
            Assert.Contains("\"FollowFixes\": true", preview.Text);
            Assert.Empty(openedUrls);

            Click(FindButton(window, "Review on GitHub…"));
            var draft = Assert.Single(openedUrls);
            Assert.StartsWith("https://github.com/SkyCD/SkyCD/issues/new?", draft);
            Assert.Contains(preview.Text!, Uri.UnescapeDataString(draft));
            Assert.DoesNotContain("private-test-value", draft);

            Click(FindButton(window, "Don't send"));
            Assert.False(window.IsVisible);
            Assert.Single(openedUrls);
        }
        finally
        {
            window.Close();
        }
    }

    private static PluginErrorWindow CreatePluginWindow(string directory, List<string> openedUrls) =>
        new(PluginFailure.Create(typeof(DiagnosticDialogTests), "menu", new IOException("private-test-value")),
            false, directory, openedUrls.Add);

    private static Button FindButton(Window window, string label) =>
        window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, label));

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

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
