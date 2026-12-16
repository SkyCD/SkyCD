using System;
using System.Collections.Generic;
using System.Threading;
using SkyCD.SDK.Services;

namespace SkyCD.App.StatusBar;

internal sealed class DesktopStatusBarService : IStatusBarService
{
    private readonly Lock sync = new();
    private readonly List<Display> displays = [];

    public event EventHandler? Changed;

    public IDisposable ShowMessage(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Add(new Display(this, text, null));
    }

    public IStatusBarProgress ShowProgress(double? maximum = null, string? text = null)
    {
        if (maximum is { } total && (!double.IsFinite(total) || total <= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(maximum));
        }

        return Add(new Display(this, text, 0, maximum));
    }

    public (string? Text, double? Progress, double? Maximum, string? ProgressText) GetDisplay()
    {
        lock (sync)
        {
            var text = displays.FindLast(display => display.Progress is null);
            var progress = displays.FindLast(display => display.Progress is not null);
            return (text?.Text, progress?.Progress, progress?.Maximum, progress?.Text);
        }
    }

    private Display Add(Display display)
    {
        lock (sync)
        {
            displays.Add(display);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return display;
    }

    private void Remove(Display display)
    {
        bool removed;
        lock (sync)
        {
            removed = displays.Remove(display);
        }

        if (removed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Report(Display display, double value)
    {
        if (display.Maximum is not { } maximum)
        {
            return;
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(value, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, maximum);
        if (double.IsNaN(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }

        lock (sync)
        {
            if (!displays.Contains(display))
            {
                return;
            }

            display.Progress = value;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private sealed class Display(DesktopStatusBarService owner, string? text, double? progress, double? maximum = null) : IStatusBarProgress
    {
        public string? Text { get; } = text;

        public double? Progress { get; set; } = progress;

        public double? Maximum { get; } = maximum;

        public void Report(double value) => owner.Report(this, value);

        public void Dispose() => owner.Remove(this);
    }
}
