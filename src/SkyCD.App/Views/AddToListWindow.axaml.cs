using System;
using System.ComponentModel;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.Inputs;

namespace SkyCD.App.Views;

public partial class AddToListWindow : Window
{
    private readonly DispatcherTimer refreshTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(500)
    };
    private AddToListDialogViewModel? subscribedViewModel;

    public AddToListWindow()
    {
        InitializeComponent();
        refreshTimer.Tick += OnRefreshTimerTick;
        DataContextChanged += OnDataContextChanged;
        Opened += OnOpened;
        Closed += OnClosed;
        SourceFieldsScrollViewer.PropertyChanged += OnSourceFieldsScrollViewerPropertyChanged;
        UpdateSourceFormScrollGutter();
    }

    private void OnSourceFieldsScrollViewerPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == ScrollViewer.ExtentProperty || e.Property == ScrollViewer.ViewportProperty)
        {
            UpdateSourceFormScrollGutter();
        }
    }

    private void UpdateSourceFormScrollGutter()
    {
        var scrollBarShown = SourceFieldsScrollViewer.Extent.Height >
                             SourceFieldsScrollViewer.Viewport.Height + 0.5;
        SourceFormGrid.Classes.Set("scroll-gutter", scrollBarShown);
    }

    private void OnValidationFieldLostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { Tag: string field } control || subscribedViewModel is not { } vm ||
            !Enum.TryParse<AddToListDialogViewModel.ValidationTarget>(field, out var target))
        {
            return;
        }

        var mode = vm.SourceMode;
        Dispatcher.UIThread.Post(() =>
        {
            if (subscribedViewModel == vm && vm.SourceMode == mode && control.IsEffectivelyVisible &&
                !control.IsKeyboardFocusWithin)
            {
                vm.ValidateField(target);
            }
        });
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (subscribedViewModel is not null)
        {
            subscribedViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        if (sender is AddToListWindow window && window.DataContext is AddToListDialogViewModel vm)
        {
            subscribedViewModel = vm;
            vm.PropertyChanged += OnViewModelPropertyChanged;
        }
        else
        {
            subscribedViewModel = null;
        }
    }

    private async void OnOpened(object? sender, EventArgs e)
    {
        refreshTimer.Start();
        if (subscribedViewModel is { IsLoadingDrives: true } vm)
        {
            await vm.RefreshDrivesAsync();
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        refreshTimer.Stop();
        if (subscribedViewModel is not null)
        {
            subscribedViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            subscribedViewModel.Dispose();
            subscribedViewModel = null;
        }
    }

    private async void OnRefreshTimerTick(object? sender, EventArgs e)
    {
        if (subscribedViewModel is { } vm)
        {
            await vm.RefreshDrivesAsync();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is AddToListDialogViewModel { DialogAccepted: true } &&
            e.PropertyName == nameof(AddToListDialogViewModel.DialogAccepted))
        {
            Close(true);
        }
    }

    private void OnSourceFolderSelected(object? sender, IStorageFolder folder)
    {
        if (sender is not FolderPicker { FolderPath: { } path } || DataContext is not AddToListDialogViewModel vm)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(vm.MediaName))
        {
            var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var folderName = Path.GetFileName(trimmed);
            vm.MediaName = string.IsNullOrWhiteSpace(folderName) ? trimmed : folderName;
        }

        vm.ValidateField(AddToListDialogViewModel.ValidationTarget.FolderPath);
    }

    private void OnCancelClicked(object? sender, RoutedEventArgs e)
    {
        Close(false);
    }

    private void OnCaptureFolderSelected(object? sender, IStorageFolder folder)
    {
        if (sender is FolderPicker { FolderPath: { } path } && DataContext is AddToListDialogViewModel vm)
        {
            vm.SelectCaptureDestination(path, folder.Name);
            vm.ValidateField(AddToListDialogViewModel.ValidationTarget.CaptureDestination);
        }
    }
}
