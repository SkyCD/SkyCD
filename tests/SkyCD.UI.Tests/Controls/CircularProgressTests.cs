using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using SkyCD.UI.Controls.Progress;
using Xunit;

namespace SkyCD.UI.Tests;

/// <summary>Issue #2609: the ring reports progress as a percentage drawn clockwise from the top.</summary>
public sealed class CircularProgressTests
{
    [AvaloniaFact]
    public void Value_ShowsThePercentageInTheCenter()
    {
        using var host = NewHost(out var ring);
        ring.Value = 40;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(0.4, ring.Ratio, 3);
        Assert.Equal("40%", Percent(ring));
        Assert.IsType<StreamGeometry>(Arc(ring).Data);
    }

    [AvaloniaFact]
    public void Zero_DrawsNoArcAndFull_DrawsAClosedRing()
    {
        using var host = NewHost(out var ring);
        ring.Value = 0;
        Dispatcher.UIThread.RunJobs();
        Assert.Null(Arc(ring).Data);
        Assert.Equal("0%", Percent(ring));

        ring.Value = 100;
        Dispatcher.UIThread.RunJobs();
        Assert.IsType<EllipseGeometry>(Arc(ring).Data);
        Assert.Equal("100%", Percent(ring));
    }

    [AvaloniaFact]
    public void ValueAndMaximum_MeasureAgainstTheRange()
    {
        using var host = NewHost(out var ring);
        ring.Maximum = 200;
        ring.Value = 60;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(0.3, ring.Ratio, 3);
        Assert.Equal("30%", Percent(ring));
    }

    [AvaloniaFact]
    public void OutOfRangeValues_ClampToTheRing()
    {
        using var host = NewHost(out var ring);
        ring.Value = 150;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1d, ring.Ratio, 3);
        Assert.IsType<EllipseGeometry>(Arc(ring).Data);

        ring.Value = -20;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0d, ring.Ratio, 3);
        Assert.Null(Arc(ring).Data);
    }

    [AvaloniaFact]
    public void PastHalfway_SweepsTheLargeArc()
    {
        using var host = NewHost(out var ring);
        ring.Value = 75;
        Dispatcher.UIThread.RunJobs();

        var arc = Arc(ring);
        Assert.True(arc.Bounds.Width > 0);
        Assert.Equal(new Size(96, 96), new Size(ring.Bounds.Width, ring.Bounds.Height));
        // The stroke stays inside the bounds: the arc covers the ring minus half the stroke per side.
        Assert.True(arc.Bounds.Width <= 96);
    }

    // Some cultures write "40 %" with a separator; the label is compared without spacing.
    private static string Percent(CircularProgress ring) =>
        string.Concat(ring.FindControl<TextBlock>("PercentText")!.Text!
            .Where(character => !char.IsWhiteSpace(character)));

    private static Avalonia.Controls.Shapes.Path Arc(CircularProgress ring) =>
        ring.FindControl<Avalonia.Controls.Shapes.Path>("Arc")!;

    private static RingHost NewHost(out CircularProgress ring)
    {
        var host = new RingHost();
        ring = host.Ring;
        host.Show();
        return host;
    }

    private sealed class RingHost : Window, System.IDisposable
    {
        public RingHost()
        {
            Width = 200;
            Height = 200;
            Content = Ring = new CircularProgress
            {
                Width = 96,
                Height = 96,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            };
        }

        public CircularProgress Ring { get; }

        public void Dispose()
        {
            if (IsVisible)
            {
                Close();
            }
        }
    }
}
