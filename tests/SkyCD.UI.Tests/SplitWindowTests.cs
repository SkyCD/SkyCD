using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.PluginHost;
using SkyCD.Plugin.Feature.Split;
using SkyCD.Plugin.Feature.Split.Models;
using SkyCD.Plugin.Feature.Split.ViewModels;
using SkyCD.Plugin.Feature.Split.Views;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.TestSupport;
using SkyCD.UI.Controls.Wizards;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class SplitWindowTests
{
    [AvaloniaTheory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public async Task BothWizardStepsKeepNavigationInsideTheHostWindow(double scaling)
    {
        const string localizationNamespace = "plugins.SkyCD.Plugin.Feature.Split";
        using var workspace = new TestWorkspace();
        var viewModel = new SplitDialogViewModel("catalog", 12, workspace.CreateDirectory("parts"),
            [new SplitFormatOption("json", "JSON", "json", [".json"])], "json",
            (_, _, _) => Task.FromResult(new SplitResult([], 0)))
        {
            EntriesPerPart = "5"
        };
        var editor = new SplitEditor { DataContext = viewModel };
        var owner = new Window();
        LocalizationService.Current.Register(localizationNamespace, new SplitPlugin());
        owner.Show();
        try
        {
            var host = new AvaloniaHostDialogApi(() => owner);
            var showing = host.ShowAsync(new HostWindowRequest("Split", 480, 340, () => editor));
            Dispatcher.UIThread.RunJobs();
            var window = Assert.IsType<Window>(TopLevel.GetTopLevel(editor));
            window.SetRenderScaling(scaling);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(scaling, window.RenderScaling);
            var branding = Assert.Single(editor.GetVisualDescendants().OfType<WizardBrandPanel>());
            Assert.True(branding.Bounds.Width > 0);
            var cancel = Assert.Single(editor.GetVisualDescendants().OfType<Button>(), button => button.IsCancel);
            var firstCancelPosition = cancel.TranslatePoint(default, window);
            var firstAction = Assert.Single(editor.GetVisualDescendants().OfType<Button>(), button =>
                button.IsDefault && button.IsEffectivelyVisible);
            Assert.Same(viewModel.NextCommand, firstAction.Command);

            viewModel.NextCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(viewModel.IsOutputStep);
            Assert.Equal(firstCancelPosition, cancel.TranslatePoint(default, window));
            var visibleActions = editor.GetVisualDescendants().OfType<Button>()
                .Where(button => button.IsEffectivelyVisible &&
                    (button.IsCancel || button.IsDefault || ReferenceEquals(button.Command, viewModel.BackCommand)))
                .ToArray();
            Assert.Equal(3, visibleActions.Length);
            foreach (var button in visibleActions)
            {
                var top = button.TranslatePoint(default, window)!.Value;
                var bottom = button.TranslatePoint(new Point(button.Bounds.Width, button.Bounds.Height), window)!.Value;
                Assert.InRange(top.X, 0, bottom.X);
                Assert.InRange(top.Y, 0, bottom.Y);
                Assert.InRange(bottom.X, top.X, window.ClientSize.Width);
                Assert.InRange(bottom.Y, top.Y, window.ClientSize.Height);
            }

            window.Close();
            await showing.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            owner.Close();
            LocalizationService.Current.Unregister(localizationNamespace);
        }
    }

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
