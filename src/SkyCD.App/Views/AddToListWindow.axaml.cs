using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SkyCD.App.Connectivity;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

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
            RefreshAccountNetworkState();
            vm.PropertyChanged += OnViewModelPropertyChanged;
        }
        else
        {
            subscribedViewModel = null;
        }
    }

    private async void OnOpened(object? sender, EventArgs e)
    {
        NetworkAvailability.Current.ChangedState += OnNetworkAvailabilityChanged;
        RefreshAccountNetworkState();
        refreshTimer.Start();
        if (subscribedViewModel is { IsLoadingDrives: true } vm)
        {
            await vm.RefreshDrivesAsync();
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        NetworkAvailability.Current.ChangedState -= OnNetworkAvailabilityChanged;
        refreshTimer.Stop();
        if (subscribedViewModel is not null)
        {
            subscribedViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            subscribedViewModel.Dispose();
            subscribedViewModel = null;
        }
    }

    private void OnNetworkAvailabilityChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(RefreshAccountNetworkState);

    private void RefreshAccountNetworkState() =>
        subscribedViewModel?.SetAccountNetworkOnline(NetworkAvailability.Current.IsOnline);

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

    private async void OnBrowseFolderClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not AddToListDialogViewModel vm)
        {
            return;
        }

        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = LocalizationService.Current.Get(UiKeys.SelectFolder),
            AllowMultiple = false
        });

        var localPath = folders.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(localPath))
        {
            vm.SourceValue = localPath;
            if (string.IsNullOrWhiteSpace(vm.MediaName))
            {
                var trimmed = localPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                var folderName = Path.GetFileName(trimmed);
                if (string.IsNullOrWhiteSpace(folderName))
                {
                    folderName = trimmed;
                }
                vm.MediaName = folderName;
            }
        }
    }

    private void OnCancelClicked(object? sender, RoutedEventArgs e)
    {
        Close(false);
    }

    private async void OnBrowseCaptureDestinationClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not AddToListDialogViewModel vm)
        {
            return;
        }

        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = LocalizationService.Current.Get(UiKeys.CaptureDestination),
            AllowMultiple = false
        });

        var folder = folders.FirstOrDefault();
        if (folder is not null && folder.TryGetLocalPath() is { } localPath && !string.IsNullOrWhiteSpace(localPath))
        {
            vm.SelectCaptureDestination(localPath, folder.Name);
        }
    }
}
