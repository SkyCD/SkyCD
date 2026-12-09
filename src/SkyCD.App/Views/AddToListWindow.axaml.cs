using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SkyCD.App.Connectivity;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Capture;
using SkyCD.UI.Localization;

namespace SkyCD.App.Views;

public partial class AddToListWindow : Window
{
    private readonly DispatcherTimer refreshTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(500)
    };
    private readonly DispatcherTimer autoPreviewTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(450)
    };

    private CancellationTokenSource? capturePreviewCancellation;
    private Task? capturePreviewTask;
    private int capturePreviewRevision;
    private bool checkingClipboard;
    private bool pastingUrl;
    private AddToListDialogViewModel? subscribedViewModel;

    public AddToListWindow()
    {
        InitializeComponent();
        CaptureUrlInput.ItemFilter = MatchesCaptureUrl;
        refreshTimer.Tick += OnRefreshTimerTick;
        autoPreviewTimer.Tick += OnAutoPreviewTick;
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
        CancelCapturePreview();
        if (subscribedViewModel is not null)
        {
            subscribedViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        if (sender is AddToListWindow window && window.DataContext is AddToListDialogViewModel vm)
        {
            subscribedViewModel = vm;
            RefreshAccountNetworkState();
            vm.PropertyChanged += OnViewModelPropertyChanged;
            ScheduleCapturePreview();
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
        ScheduleCapturePreview();
        await Task.WhenAll(
            subscribedViewModel is { IsLoadingDrives: true } vm ? vm.RefreshDrivesAsync() : Task.CompletedTask,
            RefreshClipboardAsync());
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        NetworkAvailability.Current.ChangedState -= OnNetworkAvailabilityChanged;
        refreshTimer.Stop();
        CancelCapturePreview();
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

    private async void OnRefreshTimerTick(object? sender, EventArgs e) =>
        await Task.WhenAll(subscribedViewModel?.RefreshDrivesAsync() ?? Task.CompletedTask, RefreshClipboardAsync());

    private async Task RefreshClipboardAsync()
    {
        if (checkingClipboard || pastingUrl || subscribedViewModel?.IsSourceInternet != true)
        {
            return;
        }

        checkingClipboard = true;
        try
        {
            var text = Clipboard is { } clipboard ? await clipboard.TryGetTextAsync() : null;
            PasteInternetUrlButton.IsEnabled = !pastingUrl && !string.IsNullOrEmpty(text);
        }
        catch (Exception)
        {
            // The platform may temporarily deny access while another application owns the clipboard.
            PasteInternetUrlButton.IsEnabled = false;
        }
        finally
        {
            checkingClipboard = false;
        }
    }

    private async void OnPasteInternetUrlClicked(object? sender, RoutedEventArgs e)
    {
        if (pastingUrl || subscribedViewModel is not { IsSourceInternet: true } vm)
        {
            return;
        }

        pastingUrl = true;
        PasteInternetUrlButton.IsEnabled = false;
        try
        {
            string? text = null;
            string? errorKey = null;
            try
            {
                text = Clipboard is { } clipboard ? await clipboard.TryGetTextAsync() : null;
            }
            catch (Exception)
            {
                errorKey = UiKeys.InternetClipboardUnavailable;
            }

            if (subscribedViewModel == vm && vm.IsSourceInternet &&
                (errorKey ?? vm.FillInternetFromUrl(text)) is { } error)
            {
                await ShowClipboardErrorAsync(error);
            }
        }
        finally
        {
            pastingUrl = false;
            await RefreshClipboardAsync();
        }
    }

    private Task ShowClipboardErrorAsync(string messageKey)
    {
        var localization = LocalizationService.Current;
        var close = new Button
        {
            Content = localization.Get(UiKeys.Ok),
            HorizontalAlignment = HorizontalAlignment.Right,
            IsDefault = true,
            IsCancel = true,
        };
        var dialog = new Window
        {
            Title = localization.Get(UiKeys.PasteInternetUrl),
            Width = 380,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(14),
                Spacing = 12,
                Children =
                {
                    new TextBlock { Text = localization.Get(messageKey), TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                    close,
                },
            },
        };
        close.Click += (_, _) => dialog.Close();
        return dialog.ShowDialog(this);
    }

    private async void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not AddToListDialogViewModel vm)
        {
            return;
        }

        if (e.PropertyName is nameof(vm.SelectedCaptureProvider) or nameof(vm.SelectedCaptureKind) or
            nameof(vm.SelectedCaptureDevice) or nameof(vm.CaptureLocation) or nameof(vm.SourceMode))
        {
            if (e.PropertyName == nameof(vm.CaptureLocation))
            {
                CaptureUrlInput.FilterMode = AutoCompleteFilterMode.Custom;
            }

            ScheduleCapturePreview();
        }

        if (e.PropertyName == nameof(vm.DialogAccepted) && vm.DialogAccepted)
        {
            CancelCapturePreview();
            if (capturePreviewTask is { } preview)
            {
                await preview;
            }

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

    private async void OnBrowseCaptureSourceClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not AddToListDialogViewModel vm)
        {
            return;
        }

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = vm.CaptureLocationLabel,
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType(LocalizationService.Current.Get(UiKeys.CaptureSource))
                {
                    Patterns =
                    [
                        "*.mp4", "*.avi", "*.mkv", "*.mov", "*.wmv", "*.mpg", "*.mpeg", "*.webm", "*.mjpg",
                        "*.mjpeg", "*.ts", "*.m2ts", "*.dv"
                    ]
                }
            ]
        });

        var localPath = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(localPath))
        {
            vm.CaptureLocation = localPath;
        }
    }

    private void OnShowCaptureUrlsClicked(object? sender, RoutedEventArgs e)
    {
        CaptureUrlInput.Focus();
        CaptureUrlInput.IsDropDownOpen = false;
        CaptureUrlInput.FilterMode = AutoCompleteFilterMode.None;
        CaptureUrlInput.IsDropDownOpen = true;
    }

    private void OnCaptureUrlsClosed(object? sender, EventArgs e) =>
        CaptureUrlInput.FilterMode = AutoCompleteFilterMode.Custom;

    private static bool MatchesCaptureUrl(string? search, object? item) =>
        item is CaptureUrlOption option &&
        (string.IsNullOrEmpty(search) ||
         option.Label.Contains(search, StringComparison.CurrentCultureIgnoreCase) ||
         option.Url.Contains(search, StringComparison.OrdinalIgnoreCase));

    private async void OnCaptureUrlsOpening(object? sender, CancelEventArgs e)
    {
        if (subscribedViewModel is { } vm)
        {
            await vm.LoadCaptureUrlExamplesAsync();
        }
    }

    private void ScheduleCapturePreview()
    {
        CancelCapturePreview();
        if (IsVisible && subscribedViewModel is { IsSourceCapture: true, HasCaptureSetup: false, DialogAccepted: false })
        {
            autoPreviewTimer.Start();
        }
    }

    private async void OnAutoPreviewTick(object? sender, EventArgs e)
    {
        autoPreviewTimer.Stop();
        if (subscribedViewModel is not { IsSourceCapture: true, HasCaptureSetup: false, SelectedCaptureKind: { } kind } vm)
        {
            return;
        }

        var location = vm.ResolveCaptureLocation();
        var ready = kind.UseDevicePicker ? location.Length > 0
            : kind.UseFilePicker ? File.Exists(location)
            : Uri.TryCreate(location, UriKind.Absolute, out _);
        if (ready)
        {
            await StartCapturePreviewAsync(vm);
        }
    }

    private async Task StartCapturePreviewAsync(AddToListDialogViewModel vm)
    {
        autoPreviewTimer.Stop();
        var revision = capturePreviewRevision;
        if (capturePreviewTask is { } previousPreview)
        {
            await previousPreview;
        }

        if (revision != capturePreviewRevision || capturePreviewCancellation is not null ||
            !IsVisible || !vm.IsSourceCapture || vm.DialogAccepted)
        {
            return;
        }

        using var cancellation = new CancellationTokenSource();
        capturePreviewCancellation = cancellation;
        try
        {
            capturePreviewTask = RunCapturePreviewAsync(vm, cancellation.Token);
            await capturePreviewTask;
        }
        finally
        {
            capturePreviewTask = null;
            capturePreviewCancellation = null;
        }
    }

    private async Task RunCapturePreviewAsync(AddToListDialogViewModel vm, CancellationToken token)
    {
        try
        {
            await vm.StreamCapturePreviewAsync(async result =>
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested)
                    {
                        return;
                    }

                    if (result is { Succeeded: true, Image: { Length: > 0 } bytes })
                    {
                        using var stream = new MemoryStream(bytes);
                        var previous = CapturePreviewImage.Source as Bitmap;
                        CapturePreviewImage.Source = new Bitmap(stream);
                        previous?.Dispose();
                    }
                    else
                    {
                        ClearCaptureImage();
                        vm.CaptureMessage = result.Message ?? LocalizationService.Current.Get(UiKeys.CaptureUnavailable);
                    }
                });
            }, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The source changed or the preview was stopped.
        }
    }

    private void CancelCapturePreview()
    {
        autoPreviewTimer.Stop();
        capturePreviewRevision++;
        capturePreviewCancellation?.Cancel();
        ClearCaptureImage();
    }

    private void ClearCaptureImage()
    {
        var previous = CapturePreviewImage.Source as Bitmap;
        CapturePreviewImage.Source = null;
        previous?.Dispose();
    }
}
