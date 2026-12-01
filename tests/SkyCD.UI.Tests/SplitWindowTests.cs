using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using SkyCD.App.PluginHost;
using SkyCD.Plugin.Feature.Split.Models;
using SkyCD.Plugin.Feature.Split.ViewModels;
using SkyCD.Plugin.Feature.Split.Views;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class SplitWindowTests
{
    [AvaloniaFact]
    public async Task ClosingTheBusyWindowCancelsAndKeepsItOpenUntilCleanupFinishes()
    {
        using var workspace = new TestWorkspace();
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishCleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var viewModel = new SplitDialogViewModel("catalog", 1, workspace.CreateDirectory("parts"),
            [new SplitFormatOption("json", "JSON", "json", [".json"])], "json",
            async (_, _, cancellationToken) =>
            {
                started.SetResult(cancellationToken);
                await finishCleanup.Task;
                cancellationToken.ThrowIfCancellationRequested();
                return new SplitResult([], 0);
            });
        var editor = new SplitEditor { DataContext = viewModel };
        var attached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        editor.AttachedToVisualTree += (_, _) => attached.TrySetResult();
        var owner = new Window();
        owner.Show();
        try
        {
            var host = new AvaloniaHostDialogApi(() => owner);
            var dialog = host.ShowAsync(new HostWindowRequest("Split", 600, 400, () => editor));
            await attached.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var window = Assert.IsType<Window>(TopLevel.GetTopLevel(editor));
            var split = viewModel.SplitCommand.ExecuteAsync(null);
            try
            {
                var cancellationToken = await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

                window.Close();

                Assert.True(cancellationToken.IsCancellationRequested);
                Assert.True(window.IsVisible);
                Assert.False(dialog.IsCompleted);
            }
            finally
            {
                finishCleanup.SetResult();
                await split;
            }

            Assert.False(viewModel.IsBusy);
            Assert.True(window.IsVisible);
            window.Close();
            await dialog.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            owner.Close();
        }
    }
}
