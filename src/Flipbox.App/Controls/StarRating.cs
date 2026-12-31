using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;

namespace Flipbox.App.Controls;

/// <summary>Five four-pointed stars with the first <see cref="Value"/> lit.</summary>
public sealed class StarRating : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value),
        typeof(int), typeof(StarRating), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public int Value
    {
        get => (int)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    private const int Count = 5;
    private const double Pitch = 16.5, Radius = 8;

    protected override Size MeasureOverride(Size availableSize) => new((Count - 1) * Pitch + 2 * Radius, 2 * Radius);

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // so the tooltip shows between the stars too
        for (int i = 0; i < Count; i++)
            dc.DrawGeometry(i < Value ? Theme.Accent : Theme.DimWave, null, Star(Radius + i * Pitch, Radius));
    }

    private static Geometry Star(double x, double y)
    {
        const double r = Radius, k = Radius * 0.16;
        var star = new StreamGeometry();
        using (var ctx = star.Open())
        {
            ctx.BeginFigure(new Point(x, y - r), isFilled: true, isClosed: true);
            ctx.QuadraticBezierTo(new Point(x + k, y - k), new Point(x + r, y), false, false);
            ctx.QuadraticBezierTo(new Point(x + k, y + k), new Point(x, y + r), false, false);
            ctx.QuadraticBezierTo(new Point(x - k, y + k), new Point(x - r, y), false, false);
            ctx.QuadraticBezierTo(new Point(x - k, y - k), new Point(x, y - r), false, false);
        }
        star.Freeze();
        return star;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
}
