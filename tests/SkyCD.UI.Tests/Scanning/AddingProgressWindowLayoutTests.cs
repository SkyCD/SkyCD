using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Notify.NET.Abstractions;
using SkyCD.App.Views;
using SkyCD.Presentation.Operations;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.Progress;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

/// <summary>
/// Issue #907: the add-to-list progress window shows the classic Analysing Volume sections
/// together: stat blocks, one progress bar, an always-visible error log and
/// a footer with status, analysis time and Cancel.
/// </summary>
public sealed class AddingProgressWindowLayoutTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProgressWindow_ReportsToShellAndReleasesItOnFinishOrClose(bool finishBeforeClosing)
    {
        var shellProgress = new RecordingTaskbarProgress();
        var viewModel = CreateViewModel();
        viewModel.ReportOverall(null);
        viewModel.FlushPendingReports();
        var window = new AddingProgressWindow(_ => shellProgress) { DataContext = viewModel };

        Assert.Null(shellProgress.State);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            Assert.Equal(TaskbarProgressState.Indeterminate, shellProgress.State);

            viewModel.ReportOverall(42);
            viewModel.FlushPendingReports();

            Assert.Equal(TaskbarProgressState.Normal, shellProgress.State);
            Assert.Equal((42UL, 100UL), shellProgress.Progress);

            if (finishBeforeClosing)
            {
                window.ClearTaskbarProgress();
                viewModel.ReportOverall(null);
                viewModel.FlushPendingReports();

                Assert.Equal(TaskbarProgressState.None, shellProgress.State);
            }
        }
        finally
        {
            viewModel.FinishCancellation();
            window.Close();
        }

        Assert.Equal(TaskbarProgressState.None, shellProgress.State);
        Assert.Equal(1, shellProgress.DisposeCount);
    }

    [AvaloniaFact]
    public async Task ProgressWindow_ExposesProgressAndSeverityWithLocalizedAnnouncements()
    {
        var viewModel = CreateViewModel();
        var window = new AddingProgressWindow { DataContext = viewModel };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            var progressBar = Assert.Single(window.GetVisualDescendants().OfType<ProgressBar>());
            Assert.Equal(LocalizationService.Current.Get(UiKeys.Progress), AutomationProperties.GetName(progressBar));
            Assert.Equal(viewModel.StageCaptionText, AutomationProperties.GetHelpText(progressBar));

            var liveCaption = Assert.Single(
                window.GetVisualDescendants().OfType<TextBlock>(),
                text => text.IsEffectivelyVisible &&
                    AutomationProperties.GetLiveSetting(text) == Avalonia.Automation.AutomationLiveSetting.Polite);
            Assert.Equal(Avalonia.Automation.AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(liveCaption));

            viewModel.ReportStage("Reading source", overallPercentage: 4);
            viewModel.FlushPendingReports();
            Assert.Equal(
                LocalizationService.Current.Format(AppUiKeys.ProgressStageAnnouncement, "Reading source"),
                viewModel.ProgressAnnouncement);

            viewModel.ReportOverall(9);
            viewModel.FlushPendingReports();
            Assert.Equal(
                LocalizationService.Current.Format(AppUiKeys.ProgressStageAnnouncement, "Reading source"),
                viewModel.ProgressAnnouncement);

            viewModel.ReportOverall(20);
            viewModel.FlushPendingReports();
            Assert.Equal(
                LocalizationService.Current.Format(AppUiKeys.ProgressPercentAnnouncement, "Reading source", 20),
                viewModel.ProgressAnnouncement);

            viewModel.ReportError("Could not read item");
            viewModel.FlushPendingReports();
            var errorEntry = Assert.Single(viewModel.LogEntries, entry => entry.Level == OperationLogLevel.Error);
            Assert.Equal(LocalizationService.Current.Get(AppUiKeys.LogLevelError), errorEntry.LevelAutomationName);
            Assert.Equal(
                LocalizationService.Current.Format(AppUiKeys.ProgressSeverityAnnouncement, "Reading source", 1, 0),
                viewModel.ProgressAnnouncement);

            viewModel.ReportWarning("Metadata was incomplete");
            viewModel.FlushPendingReports();
            Assert.Equal(
                LocalizationService.Current.Format(AppUiKeys.ProgressSeverityAnnouncement, "Reading source", 1, 0),
                viewModel.ProgressAnnouncement);

            await Task.Delay(TimeSpan.FromSeconds(2.1));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(
                LocalizationService.Current.Format(AppUiKeys.ProgressSeverityAnnouncement, "Reading source", 1, 1),
                viewModel.ProgressAnnouncement);
            Assert.Equal(viewModel.ProgressAnnouncement,
                ControlAutomationPeer.CreatePeerForElement(liveCaption).GetName());
        }
        finally
        {
            viewModel.FinishCancellation();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ProgressWindow_ShowsStatsAndLogWithoutTabs()
    {
        var viewModel = CreateViewModel();
        viewModel.ReportItem("/source/example.bin");
        viewModel.FlushPendingReports();
        var window = new AddingProgressWindow { DataContext = viewModel };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            Assert.Empty(window.GetVisualDescendants().OfType<TabControl>());

            var texts = window.GetVisualDescendants().OfType<TextBlock>()
                .Select(text => text.Text)
                .ToArray();
            Assert.DoesNotContain(LocalizationService.Current.Get(AppUiKeys.Filtering), texts);
            Assert.Contains(LocalizationService.Current.Get(AppUiKeys.VolumeStatistics), texts);
            Assert.Contains(LocalizationService.Current.Get(AppUiKeys.ScanStatistics), texts);
            Assert.Contains(LocalizationService.Current.Get(AppUiKeys.ErrorLog), texts);
            Assert.Contains(LocalizationService.Current.Get(AppUiKeys.AnalysisTime), texts);
            Assert.Contains(viewModel.ProgressAnnouncement, texts);

            var root = Assert.IsType<Grid>(window.Content);
            Assert.Empty(root.ColumnDefinitions);

            var statValues = window.GetVisualDescendants().OfType<TextBlock>()
                .Where(text => text.Classes.Contains("stat-value"))
                .ToList();
            Assert.Equal(8, statValues.Count);
            Assert.All(statValues, value => Assert.Equal(HorizontalAlignment.Right, value.HorizontalAlignment));
            Assert.Contains(statValues, value => value.Text == "1");

            var logViewer = FindLogScrollViewer(window);
            Assert.NotNull(logViewer);
            Assert.True(logViewer!.IsVisible);
            var filteringLabel = LocalizationService.Current.Get(AppUiKeys.Filtering);
            Assert.Contains(logViewer.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text == $"{filteringLabel}: /source/example.bin");

            Assert.Single(window.GetVisualDescendants().OfType<ProgressBar>());
        }
        finally
        {
            viewModel.FinishCancellation();
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task LogActions_CopyFullTextAndClearVisibleEntries()
    {
        var viewModel = CreateViewModel();
        viewModel.ReportLog(OperationLogLevel.Error, "Could not read item", details: "First line\nAdditional details");
        viewModel.FlushPendingReports();
        var window = new AddingProgressWindow { DataContext = viewModel };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            var viewer = window.FindControl<OperationLogViewer>("OperationLog")!;
            var errorRow = Assert.Single(viewer.GetVisualDescendants().OfType<OperationLogRow>(),
                row => row.SeverityName == LocalizationService.Current.Get(AppUiKeys.LogLevelError));
            Assert.DoesNotContain("Additional details", errorRow.Message!);

            ClickLogAction(UiKeys.CopyLog);
            var clipboard = Assert.IsAssignableFrom<IClipboard>(window.Clipboard);
            var copied = await clipboard.TryGetTextAsync();
            Assert.Equal(viewModel.GetFullLogText(), copied);
            Assert.Contains("Additional details", copied);

            ClickLogAction(UiKeys.ClearLog);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(viewModel.LogEntries);
            Assert.Empty(viewer.GetVisualDescendants().OfType<OperationLogRow>());

            void ClickLogAction(string key)
            {
                var button = Assert.Single(viewer.GetVisualDescendants().OfType<Button>(),
                    button => Equals(button.Content, LocalizationService.Current.Get(key)));
                var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
            }
        }
        finally
        {
            viewModel.FinishCancellation();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void CancelButton_IsEnabledOnlyWhileCancellable()
    {
        var viewModel = new AddingProgressDialogViewModel { CanCancel = true };
        var window = new AddingProgressWindow { DataContext = viewModel };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            var cancel = FindCancelButton(window);
            Assert.True(cancel.IsEnabled);

            viewModel.CanCancel = false;
            Dispatcher.UIThread.RunJobs();

            Assert.False(cancel.IsEnabled);
        }
        finally
        {
            viewModel.FinishCancellation();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void CloseMode_ShowsCloseInsteadOfCancelAndStaysEnabled()
    {
        var viewModel = new AddingProgressDialogViewModel { CanCancel = true };
        var window = new AddingProgressWindow { DataContext = viewModel };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            var button = FindDismissButton(window);
            Assert.Equal(LocalizationService.Current.Get(UiKeys.Cancel), button.Content);
            Assert.True(button.IsEnabled);

            viewModel.FinishCancellation();
            viewModel.IsCloseMode = true;
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(LocalizationService.Current.Get(UiKeys.Close), button.Content);
            Assert.True(button.IsEnabled);
        }
        finally
        {
            viewModel.FinishCancellation();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void FixedSize_KeepsLogAndFooterInsideTheWindow()
    {
        var viewModel = new AddingProgressDialogViewModel { CanCancel = true };
        var window = new AddingProgressWindow { DataContext = viewModel };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            var root = (Control)window.Content!;
            var logViewer = FindLogScrollViewer(window);
            var cancel = FindCancelButton(window);

            Assert.True(logViewer.Bounds.Height >= 90,
                $"log pane collapsed to {logViewer.Bounds.Height} px at the minimum height.");
            Assert.True(BottomRelativeTo(logViewer, root) <= BottomRelativeTo(cancel, root),
                "the log pane overlaps the footer.");
            Assert.True(BottomRelativeTo(cancel, root) <= root.Bounds.Height + 1,
                "the footer is clipped at the minimum height.");
        }
        finally
        {
            viewModel.FinishCancellation();
            window.Close();
        }
    }

    /// <summary>
    /// Issue #1062: the footer keeps its three elements on one baseline, leaves a real gap before
    /// Cancel and stays inside the SkyInsetMd inset at the minimum window height.
    /// </summary>
    [AvaloniaFact]
    public void Footer_SharesOneBaselineAndKeepsAGapBeforeCancel()
    {
        var viewModel = CreateViewModel();
        var window = new AddingProgressWindow { DataContext = viewModel };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            var root = (Control)window.Content!;
            var pleaseWait = FindText(window, AppUiKeys.PleaseWait);
            var analysisLabel = FindText(window, AppUiKeys.AnalysisTime);
            var analysisGroup = (Control)analysisLabel.Parent!;
            var cancel = FindCancelButton(window);

            var pleaseWaitCenter = CenterRelativeTo(pleaseWait, root);
            Assert.True(Math.Abs(CenterRelativeTo(analysisLabel, root) - pleaseWaitCenter) <= 1,
                "the analysis time does not share the status line baseline.");
            Assert.True(Math.Abs(CenterRelativeTo(cancel, root) - pleaseWaitCenter) <= 1,
                "the Cancel button is not centered with the footer text.");

            var groupRight = RightRelativeTo(analysisGroup, root);
            var cancelLeft = LeftRelativeTo(cancel, root);
            Assert.True(cancelLeft - groupRight >= 11,
                $"the analysis time is only {cancelLeft - groupRight} px from Cancel.");

            Assert.True(root.Margin.Bottom >= 11,
                "the content grid lost the window inset at the default size.");
            Assert.True(BottomRelativeTo(cancel, root) <= root.Bounds.Height,
                "the footer overflowed the window inset at the default size.");
        }
        finally
        {
            viewModel.FinishCancellation();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void FixedSize_WithThumbnail_KeepsTheFooterInsideTheWindow()
    {
        var viewModel = new AddingProgressDialogViewModel
        {
            CanCancel = true,
            LatestThumbnail = new WriteableBitmap(new PixelSize(2, 2), new Vector(96, 96),
                PixelFormat.Bgra8888, AlphaFormat.Premul)
        };
        var window = new AddingProgressWindow { DataContext = viewModel };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            var root = (Control)window.Content!;
            var logViewer = FindLogScrollViewer(window);
            var cancel = FindCancelButton(window);

            Assert.True(logViewer.Bounds.Height >= 90,
                $"log pane collapsed to {logViewer.Bounds.Height} px with the thumbnail visible.");
            Assert.True(BottomRelativeTo(logViewer, root) <= TopRelativeTo(cancel, root),
                "the error log overlaps the footer.");
            Assert.True(root.Margin.Bottom >= 11,
                "the content grid lost the window inset with the thumbnail visible.");
            Assert.True(BottomRelativeTo(cancel, root) <= root.Bounds.Height,
                "the footer is pushed past the window edge with the thumbnail visible.");
        }
        finally
        {
            viewModel.FinishCancellation();
            window.Close();
        }
    }

    /// <summary>
    /// Issue #1153: a long log must not move the dialog content; only the error log scrolls,
    /// inside its own border, and it keeps auto-scrolling to the newest line.
    /// </summary>
    [AvaloniaFact]
    public void LongLog_ScrollsOnlyTheLogAndKeepsTheFooterPinned()
    {
        var viewModel = new AddingProgressDialogViewModel
        {
            CanCancel = true,
            LatestThumbnail = new WriteableBitmap(new PixelSize(2, 2), new Vector(96, 96),
                PixelFormat.Bgra8888, AlphaFormat.Premul)
        };
        for (var index = 0; index < 300; index++)
        {
            viewModel.ReportLog(OperationLogLevel.ItemProcessed, $"Processed item {index}",
                itemPath: $"/source/item-{index}");
        }

        var window = new AddingProgressWindow { DataContext = viewModel };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            var root = (Control)window.Content!;
            var logViewer = FindLogScrollViewer(window);
            var cancel = FindCancelButton(window);

            Assert.True(logViewer.Extent.Height > logViewer.Viewport.Height,
                "the log should scroll inside its border with hundreds of entries.");
            AssertOnlyTheLogScrolls(window, logViewer);
            Assert.True(BottomRelativeTo(cancel, root) <= root.Bounds.Height + 1,
                "the footer is pushed past the window edge by a long log.");

            var maxOffset = logViewer.Extent.Height - logViewer.Viewport.Height;
            Assert.True(logViewer.Offset.Y >= maxOffset - 1,
                "the log did not auto-scroll to the newest line.");
        }
        finally
        {
            viewModel.FinishCancellation();
            window.Close();
        }
    }

    /// <summary>
    /// Issue #1107: the log takes the remaining height when everything fits.
    /// Issue #1153: the outer scroller is gone, so this now pins that absence.
    /// </summary>
    [AvaloniaFact]
    public void DefaultSize_HasNoOuterScrollbarAndTheLogFillsTheRemainingHeight()
    {
        var viewModel = CreateViewModel();
        var window = new AddingProgressWindow { DataContext = viewModel };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            var root = (Control)window.Content!;
            var logViewer = FindLogScrollViewer(window);
            var cancel = FindCancelButton(window);

            AssertOnlyTheLogScrolls(window, logViewer);
            Assert.True(logViewer.Bounds.Height > 90,
                $"the error log did not fill the remaining height ({logViewer.Bounds.Height} px).");
            Assert.True(BottomRelativeTo(logViewer, root) <= TopRelativeTo(cancel, root),
                "the error log overlaps the footer.");
            // Issue #1203: messages wrap, so the log no longer scrolls horizontally.
            Assert.Equal(ScrollBarVisibility.Disabled, logViewer.HorizontalScrollBarVisibility);
        }
        finally
        {
            viewModel.FinishCancellation();
            window.Close();
        }
    }

    private static ScrollViewer FindLogScrollViewer(Window window) =>
        window.FindControl<OperationLogViewer>("OperationLog")!.FindControl<ScrollViewer>("LogScrollViewer")!;

    private static void AssertOnlyTheLogScrolls(Window window, ScrollViewer logViewer)
    {
        Assert.Null(window.FindControl<ScrollViewer>("ProgressContentScroller"));

        var logBars = logViewer.GetVisualDescendants().OfType<ScrollBar>().ToHashSet();
        var visibleBars = window.GetVisualDescendants().OfType<ScrollBar>()
            .Where(bar => bar.IsVisible)
            .ToList();
        Assert.All(visibleBars, bar => Assert.Contains(bar, logBars));
    }

    private static AddingProgressDialogViewModel CreateViewModel()
    {
        var viewModel = new AddingProgressDialogViewModel { CanCancel = true };
        viewModel.ReportStage("Reading source file...", stagePercentage: 25, overallPercentage: 25);
        viewModel.ReportLog(OperationLogLevel.ItemProcessed, "Processed item", itemPath: "/source/item");
        return viewModel;
    }

    private static Button FindCancelButton(Window window)
    {
        var label = LocalizationService.Current.Get(UiKeys.Cancel);
        return window.GetVisualDescendants().OfType<Button>()
            .Single(button => Equals(button.Content, label));
    }

    private static Button FindDismissButton(Window window)
    {
        var cancel = LocalizationService.Current.Get(UiKeys.Cancel);
        var close = LocalizationService.Current.Get(UiKeys.Close);
        return window.GetVisualDescendants().OfType<Button>()
            .Single(button => Equals(button.Content, cancel) || Equals(button.Content, close));
    }

    private static TextBlock FindText(Window window, string key)
    {
        var text = LocalizationService.Current.Get(key);
        return window.GetVisualDescendants().OfType<TextBlock>().Single(block => block.Text == text);
    }

    private static double TopRelativeTo(Visual visual, Visual ancestor) =>
        visual.TranslatePoint(default, ancestor)!.Value.Y;

    private static double LeftRelativeTo(Visual visual, Visual ancestor) =>
        visual.TranslatePoint(default, ancestor)!.Value.X;

    private static double RightRelativeTo(Visual visual, Visual ancestor) =>
        visual.TranslatePoint(default, ancestor)!.Value.X + visual.Bounds.Width;

    private static double CenterRelativeTo(Visual visual, Visual ancestor) =>
        visual.TranslatePoint(default, ancestor)!.Value.Y + visual.Bounds.Height / 2;

    private static double BottomRelativeTo(Visual visual, Visual ancestor) =>
        visual.TranslatePoint(default, ancestor)!.Value.Y + visual.Bounds.Height;

    private sealed class RecordingTaskbarProgress : ITaskbarProgressService
    {
        public int DisposeCount { get; private set; }
        public bool IsSupported => true;
        public (ulong Completed, ulong Total) Progress { get; private set; }
        public TaskbarProgressState? State { get; private set; }

        public void Dispose()
        {
            DisposeCount++;
            State = TaskbarProgressState.None;
        }

        public void SetProgress(ulong completed, ulong total)
        {
            Progress = (completed, total);
            State = TaskbarProgressState.Normal;
        }

        public void SetProgress(double fraction) => SetProgress((ulong)(fraction * 100), 100);

        public void SetState(TaskbarProgressState state) => State = state;

        public void SetWindow(IntPtr windowHandle)
        {
        }
    }
}
