using System;
using System.Collections.Generic;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Notify.NET.Abstractions;
using Notify.NET.Extensions;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.App.Views;

public partial class AddingProgressWindow : Window
{
    private const string DesktopFileId = "SkyCD.App.desktop";

    private readonly Func<Window, ITaskbarProgressService?> createTaskbarProgress;
    private AddingProgressDialogViewModel? subscribedProgressVm;
    private ITaskbarProgressService? taskbarProgress;
    private readonly TaskbarProgressThrottle taskbarThrottle = new();

    public AddingProgressWindow()
        : this(CreateTaskbarProgress)
    {
    }

    internal AddingProgressWindow(Func<Window, ITaskbarProgressService?> createTaskbarProgress)
    {
        this.createTaskbarProgress = createTaskbarProgress;
        InitializeComponent();
        Opened += (_, _) => StartTaskbarProgress();
        Closing += (_, e) =>
        {
            if (DataContext is AddingProgressDialogViewModel vm)
            {
                if (vm.CanCancel || vm.IsCancellationPending)
                {
                    vm.Cancel();
                    e.Cancel = true;
                    return;
                }

                vm.StopAnalysis();
            }
        };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (subscribedProgressVm is not null)
        {
            subscribedProgressVm.PropertyChanged -= OnProgressViewModelPropertyChanged;
        }

        subscribedProgressVm = DataContext as AddingProgressDialogViewModel;
        if (subscribedProgressVm is not null)
        {
            subscribedProgressVm.PropertyChanged += OnProgressViewModelPropertyChanged;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        if (subscribedProgressVm is not null)
        {
            subscribedProgressVm.PropertyChanged -= OnProgressViewModelPropertyChanged;
            subscribedProgressVm = null;
        }

        ClearTaskbarProgress();

        base.OnClosed(e);
    }

    internal void CompleteOperation(AddingProgressDialogViewModel progress, IReadOnlyList<ScanIssue> scanIssues)
    {
        progress.FlushPendingReports();
        progress.FinishCancellation();
        ClearTaskbarProgress();

        if (scanIssues.Count > 0 && IsVisible)
        {
            var localization = LocalizationService.Current;
            ProgressBody.Children.Remove(OperationLog);
            var results = new TabControl
            {
                Items =
                {
                    new TabItem
                    {
                        Header = localization.Get(AppUiKeys.ScanIssues),
                        Content = new ScanIssuesSummary(this, scanIssues)
                    },
                    new TabItem { Header = localization.Get(AppUiKeys.ErrorLog), Content = OperationLog }
                },
                SelectedIndex = 0
            };
            Grid.SetRow(results, 2);
            ProgressBody.Children.Add(results);
            progress.IsCloseMode = true;
        }
        else if (progress.HasErrors)
        {
            progress.IsCloseMode = true;
        }
        else
        {
            Close();
        }
    }

    internal void ClearTaskbarProgress()
    {
        var progress = taskbarProgress;
        taskbarProgress = null;
        progress?.Dispose();
    }

    private static ITaskbarProgressService? CreateTaskbarProgress(Window window)
    {
        var handle = IntPtr.Zero;
        if (OperatingSystem.IsWindows())
        {
            // The dialog is hidden from the taskbar, so report on its owner's button.
            handle = (window.Owner ?? window).TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (handle == IntPtr.Zero)
            {
                return null;
            }
        }

        var progress = ServiceCollectionExtensions.CreateTaskbarProgressService(options =>
            options.DesktopFileId = DesktopFileId);
        if (handle != IntPtr.Zero)
        {
            progress.SetWindow(handle);
        }

        return progress;
    }

    private void OnDismissClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not AddingProgressDialogViewModel vm)
        {
            return;
        }

        if (vm.IsCloseMode)
        {
            Close();
        }
        else if (vm.CanCancel)
        {
            vm.Cancel();
        }
    }

    private void OnProgressViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AddingProgressDialogViewModel.OverallProgressValue)
            or nameof(AddingProgressDialogViewModel.IsOverallIndeterminate))
        {
            ReportTaskbarProgress();
        }
    }

    private void ReportTaskbarProgress()
    {
        if (taskbarProgress is not { IsSupported: true } progress || subscribedProgressVm is null)
        {
            return;
        }

        var state = subscribedProgressVm.IsOverallIndeterminate
            ? TaskbarProgressState.Indeterminate
            : TaskbarProgressState.Normal;
        var completed = (ulong)Math.Clamp(subscribedProgressVm.OverallProgressValue, 0, 100);

        if (!taskbarThrottle.ShouldReport(state, completed))
        {
            return;
        }

        if (state == TaskbarProgressState.Indeterminate)
        {
            progress.SetState(TaskbarProgressState.Indeterminate);
        }
        else
        {
            progress.SetProgress(completed, 100);
        }
    }

    private void StartTaskbarProgress()
    {
        taskbarProgress = createTaskbarProgress(this);
        ReportTaskbarProgress();
    }
}
