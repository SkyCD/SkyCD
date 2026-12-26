using System;
using System.ComponentModel;
using System.Diagnostics;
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
    private readonly DispatcherTimer statsTimer = new()
    {
        Interval = TimeSpan.FromSeconds(1)
    };

    private AboutDialogViewModel? subscribedViewModel;
    private bool isWindowOpen;

    public AboutWindow() : this(OpenAboutLink) { }

    internal AboutWindow(Action<string> openLink)
    {
        this.openLink = openLink;
        InitializeComponent();
        statsTimer.Tick += OnStatsTimerTick;
        DataContextChanged += OnDataContextChanged;
        Opened += OnOpened;
        Closed += OnClosed;
    }

    internal bool IsSystemInfoSampling => statsTimer.IsEnabled;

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

        UpdateStatsTimer();
    }

    private void OnOpened(object? sender, EventArgs e)
    {
        isWindowOpen = true;
        UpdateStatsTimer();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        isWindowOpen = false;
        statsTimer.Stop();
        if (subscribedViewModel is not null)
        {
            subscribedViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }
    }

    private void OnStatsTimerTick(object? sender, EventArgs e)
    {
        subscribedViewModel?.RefreshSystemInfo();
    }

    private void UpdateStatsTimer()
    {
        if (!isWindowOpen || subscribedViewModel is not { } vm)
        {
            statsTimer.Stop();
            return;
        }

        if (vm.SelectedTabKey == AboutDialogViewModel.SystemInfoTabKey)
        {
            vm.RefreshSystemInfo();
            if (!statsTimer.IsEnabled)
            {
                statsTimer.Start();
            }
        }
        else
        {
            statsTimer.Stop();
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
            UpdateStatsTimer();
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
