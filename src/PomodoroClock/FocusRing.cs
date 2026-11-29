using System;
using System.Windows;
using System.Windows.Media;

namespace PomodoroClock;

public sealed class FocusRing : FrameworkElement
{
    public static readonly DependencyProperty FractionProperty = DependencyProperty.Register(
        nameof(Fraction), typeof(double), typeof(FocusRing),
        new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillBrushProperty = DependencyProperty.Register(
        nameof(FillBrush), typeof(Brush), typeof(FocusRing),
        new FrameworkPropertyMetadata(Brushes.Firebrick, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly SolidColorBrush Track = new(Color.FromRgb(235, 228, 216));
    private static readonly SolidColorBrush Face = new(Color.FromRgb(253, 250, 244));

    public double Fraction
    {
        get => (double)GetValue(FractionProperty);
        set => SetValue(FractionProperty, value);
    }

    public Brush FillBrush
    {
        get => (Brush)GetValue(FillBrushProperty);
        set => SetValue(FillBrushProperty, value);
    }

    protected override void OnRender(DrawingContext context)
    {
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var radius = Math.Min(center.X, center.Y) - 7;
        if (radius <= 0)
            return;

        context.DrawEllipse(Face, new Pen(Track, 9), center, radius, radius);
        var fill = new Pen(FillBrush, 9) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var fraction = Math.Clamp(Fraction, 0, 1);
        if (fraction >= 0.9999)
            context.DrawEllipse(null, fill, center, radius, radius);
        else if (fraction > 0)
        {
            var angle = fraction * 2 * Math.PI;
            var start = new Point(center.X, center.Y - radius);
            var end = new Point(center.X + radius * Math.Sin(angle), center.Y - radius * Math.Cos(angle));
            var arc = new StreamGeometry();
            using (var geometry = arc.Open())
            {
                geometry.BeginFigure(start, isFilled: false, isClosed: false);
                geometry.ArcTo(end, new Size(radius, radius), 0, fraction > 0.5,
                    SweepDirection.Clockwise, isStroked: true, isSmoothJoin: false);
            }
            context.DrawGeometry(null, fill, arc);
        }
    }
}
