using System;
using System.Collections.Generic;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Threading;
using SkyCD.App.StatusBar;
using SkyCD.SDK.UI.StatusBar;
using SkyCD.SDK.Plugins;
using StatusBarControl = SkyCD.UI.Controls.StatusBar.StatusBar;

namespace SkyCD.App.Views;

public partial class MainWindow
{
    private readonly List<IDisposable?> statusBarOverrides = [];
    private DesktopStatusBarService? desktopStatusBar;
    private int statusBarRefreshQueued;

    private void AttachPluginStatusBar(DesktopStatusBarService service)
    {
        desktopStatusBar = service;
        desktopStatusBar.Changed += OnStatusBarDisplayChanged;
        pluginManager.PluginsChanged += OnStatusBarPluginsChanged;
        RefreshPluginStatusBar();
        RefreshStatusBarDisplay();
    }

    private void DetachPluginStatusBar()
    {
        pluginManager.PluginsChanged -= OnStatusBarPluginsChanged;
        if (desktopStatusBar is not null)
        {
            desktopStatusBar.Changed -= OnStatusBarDisplayChanged;
            desktopStatusBar = null;
        }

        PluginStatusBar.ItemsSource = null;
        ClearStatusBarOverrides();
    }

    private void OnStatusBarPluginsChanged(object? sender, EventArgs args) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (IsLoaded)
            {
                RefreshPluginStatusBar();
            }
        });

    private void RefreshPluginStatusBar()
    {
        var icons = new List<StatusBarIcon>();
        foreach (var contribution in pluginManager.GetCapabilities<IStatusBarContributionCapability>())
        {
            try
            {
                icons.AddRange(contribution.Icons);
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(contribution.GetType(), "status bar", exception);
            }
        }

        PluginStatusBar.ItemsSource = icons;
    }

    private void OnStatusBarDisplayChanged(object? sender, EventArgs args)
    {
        if (Interlocked.Exchange(ref statusBarRefreshQueued, 1) == 1)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            Interlocked.Exchange(ref statusBarRefreshQueued, 0);
            RefreshStatusBarDisplay();
        });
    }

    private void RefreshStatusBarDisplay()
    {
        ClearStatusBarOverrides();
        if (desktopStatusBar is null)
        {
            return;
        }

        var (text, progress, maximum, progressText) = desktopStatusBar.GetDisplay();
        const BindingPriority priority = BindingPriority.Animation;
        if (text is not null)
        {
            statusBarOverrides.Add(MainStatusBar.SetValue(StatusBarControl.StatusTextProperty, text, priority));
        }

        if (progress is { } value)
        {
            statusBarOverrides.Add(MainStatusBar.SetValue(StatusBarControl.IsProgressVisibleProperty, true, priority));
            statusBarOverrides.Add(MainStatusBar.SetValue(StatusBarControl.ProgressTextProperty, progressText, priority));
            if (maximum is { } total)
            {
                statusBarOverrides.Add(MainStatusBar.SetValue(StatusBarControl.ProgressMaxProperty, total, priority));
                statusBarOverrides.Add(MainStatusBar.SetValue(StatusBarControl.ProgressValueProperty, value, priority));
            }
            else
            {
                MainStatusBar.Classes.Add("plugin-progress-indeterminate");
            }
        }
    }

    private void ClearStatusBarOverrides()
    {
        foreach (var entry in statusBarOverrides)
        {
            entry?.Dispose();
        }

        statusBarOverrides.Clear();
        MainStatusBar.Classes.Remove("plugin-progress-indeterminate");
    }

    private void OnPluginStatusIconTapped(object? sender, TappedEventArgs args) =>
        InvokePluginStatusIcon(sender, static icon => icon.OnClick());

    private void OnPluginStatusIconDoubleTapped(object? sender, TappedEventArgs args) =>
        InvokePluginStatusIcon(sender, static icon => icon.OnDoubleClick());

    private void OnPluginStatusIconKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key is Key.Enter or Key.Space)
        {
            InvokePluginStatusIcon(sender, static icon => icon.OnClick());
            args.Handled = true;
        }
    }

    private static void InvokePluginStatusIcon(object? sender, Action<StatusBarIcon> invoke)
    {
        if (sender is Control { DataContext: StatusBarIcon icon })
        {
            try
            {
                invoke(icon);
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(icon.GetType(), "status bar", exception);
            }
        }
    }
}
