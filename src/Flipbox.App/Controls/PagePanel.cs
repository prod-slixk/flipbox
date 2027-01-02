using System.Windows;
using System.Windows.Controls;

namespace Flipbox.App.Controls;

/// <summary>
/// Stacks its children like a page inside a <see cref="ScrollViewer"/>. The last child gets whatever height
/// <see cref="Viewport"/> has left, so it can scroll by itself; when that is less than <see cref="MinLastHeight"/> it
/// gets that much, the page becomes taller than the viewport and the whole page scrolls. Without
/// <see cref="LastFills"/> the last child is as tall as it likes, and the page scrolls when needed.
/// </summary>
public sealed class PagePanel : Panel
{
    public static readonly DependencyProperty ViewportProperty = DependencyProperty.Register(nameof(Viewport),
        typeof(double), typeof(PagePanel), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>Height of the visible part: bind it to the scroll viewer's ViewportHeight.</summary>
    public double Viewport
    {
        get => (double)GetValue(ViewportProperty);
        set => SetValue(ViewportProperty, value);
    }

    public double MinLastHeight { get; set; }

    public static readonly DependencyProperty LastFillsProperty = DependencyProperty.Register(nameof(LastFills),
        typeof(bool), typeof(PagePanel), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>The last child fits what is left of the viewport (the default).</summary>
    public bool LastFills
    {
        get => (bool)GetValue(LastFillsProperty);
        set => SetValue(LastFillsProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double y = 0, width = 0;
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            bool fills = LastFills && i == InternalChildren.Count - 1;
            double height = fills ? Math.Max(MinLastHeight, Viewport - y) : double.PositiveInfinity;
            child.Measure(new Size(availableSize.Width, height));
            y += fills ? height : child.DesiredSize.Height;
            width = Math.Max(width, child.DesiredSize.Width);
        }
        return new Size(width, y);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double y = 0;
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            double height = i == InternalChildren.Count - 1 ? Math.Max(0, finalSize.Height - y) : child.DesiredSize.Height;
            child.Arrange(new Rect(0, y, finalSize.Width, height));
            y += height;
        }
        return finalSize;
    }
}
