using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

namespace SkyCD.UI.Controls.Progress;

/// <summary>Ring-shaped progress indicator with the completed percentage in its center.</summary>
public sealed partial class CircularProgress : UserControl
{
    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<CircularProgress, double>(nameof(Value));

    public static readonly StyledProperty<double> MinimumProperty =
        AvaloniaProperty.Register<CircularProgress, double>(nameof(Minimum));

    public static readonly StyledProperty<double> MaximumProperty =
        AvaloniaProperty.Register<CircularProgress, double>(nameof(Maximum), 100d);

    public static readonly StyledProperty<double> StrokeThicknessProperty =
        AvaloniaProperty.Register<CircularProgress, double>(nameof(StrokeThickness), 8d);

    public CircularProgress()
    {
        InitializeComponent();
        Render();
    }

    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double Minimum
    {
        get => GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public double Maximum
    {
        get => GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public double StrokeThickness
    {
        get => GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    /// <summary>Completed fraction in [0,1] that the center label reports.</summary>
    public double Ratio
    {
        get
        {
            var range = Maximum - Minimum;
            return range <= 0 ? 0d : Math.Clamp((Value - Minimum) / range, 0d, 1d);
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ValueProperty || change.Property == MinimumProperty ||
            change.Property == MaximumProperty || change.Property == StrokeThicknessProperty)
        {
            Render();
        }
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Render();
    }

    private void Render()
    {
        // Property changes arrive before InitializeComponent has run in the constructor.
        if (Track is null)
        {
            return;
        }

        var ratio = Ratio;
        PercentText.Text = ratio.ToString("P0", CultureInfo.CurrentCulture);

        var thickness = Math.Max(0d, StrokeThickness);
        Track.StrokeThickness = thickness;
        Arc.StrokeThickness = thickness;
        var inset = thickness / 2;
        Track.Margin = new Thickness(inset);

        var radius = (Math.Min(Bounds.Width, Bounds.Height) - thickness) / 2;
        if (radius <= 0 || ratio <= 0)
        {
            Arc.Data = null;
            return;
        }

        if (ratio >= 1)
        {
            Arc.Data = new EllipseGeometry(new Rect(inset, inset, radius * 2, radius * 2));
            return;
        }

        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var start = new Point(center.X, center.Y - radius);
        var radians = (ratio * 360 - 90) * Math.PI / 180;
        var end = new Point(center.X + radius * Math.Cos(radians), center.Y + radius * Math.Sin(radians));
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(start, isFilled: false);
            context.ArcTo(end, new Size(radius, radius), 0, ratio > 0.5, SweepDirection.Clockwise);
            context.EndFigure(isClosed: false);
        }

        Arc.Data = geometry;
    }
}
