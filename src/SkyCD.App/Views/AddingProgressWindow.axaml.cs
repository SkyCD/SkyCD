using System;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SkyCD.Presentation.ViewModels;

namespace SkyCD.App.Views;

public partial class AddingProgressWindow : Window
{
    private AddingProgressDialogViewModel? subscribedProgressVm;
    private readonly TaskbarProgressThrottle taskbarThrottle = new();

    public AddingProgressWindow()
    {
        InitializeComponent();
        Opened += (_, _) => ReportTaskbarProgress();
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

    internal void ClearTaskbarProgress()
    {
        if (OperatingSystem.IsWindows())
        {
            WindowsTaskbarProgress.Clear(TaskbarWindowHandle);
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
        if (!OperatingSystem.IsWindows() || subscribedProgressVm is null)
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
            WindowsTaskbarProgress.SetIndeterminate(TaskbarWindowHandle);
        }
        else
        {
            WindowsTaskbarProgress.SetProgress(TaskbarWindowHandle, completed);
        }
    }

    private IntPtr TaskbarWindowHandle
    {
        get
        {
            // The progress dialog never shows in the taskbar itself, so the indicator belongs
            // to the owning main window; fall back to this window when shown without an owner.
            var owner = Owner as TopLevel ?? this;
            return owner.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        }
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
}
