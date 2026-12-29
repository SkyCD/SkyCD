using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Diagnostics.SystemMetrics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SkyCD.Presentation.ViewModels;
using SkyCD.Presentation.Plugins;

namespace SkyCD.App.Views;

public partial class AboutWindow : Window
{
    public static FuncValueConverter<Thickness, Thickness> ThanksScrollbarMarginConverter { get; } =
        new(inset => new Thickness(inset.Left, 0, 0, 0));

    private const string AuthorContactUrl = "mailto:skycd@mekdrop.name";
    private readonly Action<string> openLink;
    private CancellationTokenSource? informationRequest;
    private SystemMetricsSource? metrics;
    private AboutDialogViewModel? metricsViewModel;

    private AboutDialogViewModel? subscribedViewModel;
    private bool isWindowOpen;

    public AboutWindow() : this(OpenAboutLink) { }

    internal AboutWindow(Action<string> openLink)
    {
        this.openLink = openLink;
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Opened += OnOpened;
        Closed += OnClosed;
    }

    internal bool IsSystemInfoSampling => metrics is not null;

    internal void FitToOwnerScreen(Window owner)
    {
        var screen = owner.Screens.ScreenFromVisual(owner) ?? owner.Screens.Primary;
        if (screen is null)
        {
            return;
        }

        var scaling = screen.Scaling > 0 ? screen.Scaling : 1;
        Width = Math.Min(Width, screen.WorkingArea.Width / scaling * 0.9);
        Height = Math.Min(Height, screen.WorkingArea.Height / scaling * 0.9);
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (subscribedViewModel is not null)
        {
            subscribedViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        if (sender is AboutWindow window && window.DataContext is AboutDialogViewModel vm)
        {
            subscribedViewModel = vm;
            vm.PropertyChanged += OnViewModelPropertyChanged;
        }
        else
        {
            subscribedViewModel = null;
        }

        RequestSystemInformation();
        UpdateMetricsSubscription();
    }

    private void OnOpened(object? sender, EventArgs e)
    {
        isWindowOpen = true;
        RequestSystemInformation();
        UpdateMetricsSubscription();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        isWindowOpen = false;
        RequestSystemInformation();
        UpdateMetricsSubscription();
        if (subscribedViewModel is not null)
        {
            subscribedViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }
    }

    private async void RequestSystemInformation()
    {
        informationRequest?.Cancel();
        informationRequest?.Dispose();
        informationRequest = null;
        if (!isWindowOpen || subscribedViewModel is not { } vm)
        {
            return;
        }

        informationRequest = new CancellationTokenSource();
        var cancellationToken = informationRequest.Token;
        try
        {
            var processorCount = await Task.Run(() => SystemInformationReader.LogicalProcessorCount, cancellationToken);
            if (!cancellationToken.IsCancellationRequested)
            {
                vm.ApplySystemInformation(
                    SystemInformationReader.OperatingSystem,
                    SystemInformationReader.OperatingSystemArchitecture,
                    processorCount);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The dialog closed or switched view models.
        }
    }

    private void OnCpuLoadChanged(object? sender, CpuLoadChangedEventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (ReferenceEquals(sender, metrics))
            {
                metricsViewModel?.ApplyCpuLoad(e.Fraction);
                metricsViewModel?.RefreshProcessInfo();
            }
        });
    }

    private void OnMemoryUsageChanged(object? sender, MemoryUsageChangedEventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (ReferenceEquals(sender, metrics))
            {
                metricsViewModel?.ApplyMemoryUsage(e);
            }
        });
    }

    private async void UpdateMetricsSubscription()
    {
        var nextViewModel = isWindowOpen && subscribedViewModel?.SelectedTabKey == AboutDialogViewModel.SystemInfoTabKey
            ? subscribedViewModel
            : null;
        if (ReferenceEquals(metricsViewModel, nextViewModel))
        {
            return;
        }

        var previousMetrics = metrics;
        if (previousMetrics is not null)
        {
            previousMetrics.CpuLoadChanged -= OnCpuLoadChanged;
            previousMetrics.MemoryUsageChanged -= OnMemoryUsageChanged;
        }

        metricsViewModel = nextViewModel;
        metrics = null;
        if (nextViewModel is not null)
        {
            nextViewModel.ApplyCpuLoad(null);
            nextViewModel.ApplyMemoryUsage(null);
            nextViewModel.RefreshProcessInfo();

            metrics = new SystemMetricsSource(TimeSpan.FromSeconds(1));
            metrics.CpuLoadChanged += OnCpuLoadChanged;
            metrics.MemoryUsageChanged += OnMemoryUsageChanged;
        }

        if (previousMetrics is not null)
        {
            try
            {
                await previousMetrics.DisposeAsync();
            }
            catch (Exception exception)
            {
                Trace.TraceError("About metrics sampling failed: {0}", exception);
            }
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not AboutDialogViewModel vm)
        {
            return;
        }

        if (e.PropertyName == nameof(AboutDialogViewModel.DialogAccepted) && vm.DialogAccepted)
        {
            Close(true);
            return;
        }

        if (e.PropertyName == nameof(AboutDialogViewModel.SelectedTabIndex))
        {
            UpdateMetricsSubscription();
        }
    }

    private void OnOpenRepositoryUrl(object? sender, RoutedEventArgs e)
    {
        if (sender is HyperlinkButton button &&
            (button.Tag as string ?? button.Content as string) is { Length: > 0 } url)
        {
            openLink(url);
        }
    }

    private static void OpenAboutLink(string url)
    {
        if (!string.Equals(url, AuthorContactUrl, StringComparison.Ordinal))
        {
            ExternalLinkLauncher.TryOpen(url);
            return;
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch
        {
            // Intentionally ignore shell launch errors for About links.
        }
    }
}
