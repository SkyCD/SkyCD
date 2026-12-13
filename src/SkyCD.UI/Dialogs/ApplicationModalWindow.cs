using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Data;
using Avalonia.Input;

namespace SkyCD.UI.Dialogs;

/// <summary>Keeps window input with the most recently shown application-modal dialog.</summary>
internal static class ApplicationModalWindow
{
    private static readonly List<Window> Windows = [];
    private static readonly List<Window> Dialogs = [];
    private static readonly Dictionary<Window, IDisposable> DisabledWindows = [];

    static ApplicationModalWindow()
    {
        Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) => Track(window));
        Window.WindowClosedEvent.AddClassHandler<Window>((window, _) =>
        {
            Windows.Remove(window);
            Restore(window);
        });
    }

    // Register the window events before the application shows its first window.
    internal static void Initialize() { }

    internal static async Task<TResult> ShowAsync<TResult>(Window dialog, Func<TResult> getResult)
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            foreach (var window in desktop.Windows)
            {
                Track(window);
            }
        }

        var owner = Dialogs.LastOrDefault() ?? Windows.LastOrDefault(window => window.IsVisible && window.IsActive)
            ?? Windows.LastOrDefault(window => window.IsVisible);
        Dialogs.Add(dialog);

        try
        {
            UpdateWindows();
            if (owner?.IsVisible == true)
            {
                await dialog.ShowDialog<TResult>(owner);
                return getResult();
            }

            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            dialog.Closed += (_, _) => closed.TrySetResult();
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            dialog.Show();
            await closed.Task;
            return getResult();
        }
        finally
        {
            Dialogs.Remove(dialog);
            UpdateWindows();
        }
    }

    private static void Track(Window window)
    {
        if (!Windows.Contains(window))
        {
            Windows.Add(window);
            UpdateWindows();
        }
    }

    private static void UpdateWindows()
    {
        var dialog = Dialogs.LastOrDefault();
        foreach (var window in Windows)
        {
            if (dialog is null || window == dialog)
            {
                Restore(window);
            }
            else if (!DisabledWindows.ContainsKey(window))
            {
                DisabledWindows.Add(window, window.SetValue(InputElement.IsEnabledProperty, false, BindingPriority.Animation)!);
                window.Closing += PreventUserClose;
                window.Activated += ActivateDialog;
            }
        }
    }

    private static void Restore(Window window)
    {
        if (DisabledWindows.Remove(window, out var value))
        {
            value.Dispose();
            window.Closing -= PreventUserClose;
            window.Activated -= ActivateDialog;
        }
    }

    private static void ActivateDialog(object? sender, EventArgs e)
    {
        if (Dialogs.LastOrDefault() is { IsVisible: true } dialog)
        {
            dialog.Activate();
        }
    }

    private static void PreventUserClose(object? sender, WindowClosingEventArgs e)
    {
        if (!e.IsProgrammatic && e.CloseReason == WindowCloseReason.WindowClosing)
        {
            e.Cancel = true;
        }
    }
}
