using System.Windows;
using System.Windows.Media;

namespace Flipbox.App.Controls;

/// <summary>What the record's label shows.</summary>
public enum RecordGlyph { Play, Stop, Drop }

/// <summary>
/// The record: the face of the Play and Stop buttons and of the empty screen. The ring around it fills with
/// <see cref="Progress"/>, and <see cref="Turn"/> spins it. Drawn on a 222-unit square, scaled to the element's size.
/// </summary>
public sealed class RecordView : FrameworkElement
{
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(nameof(Glyph),
        typeof(RecordGlyph), typeof(RecordView), new FrameworkPropertyMetadata(RecordGlyph.Play, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(nameof(Progress),
        typeof(double), typeof(RecordView), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AngleProperty = DependencyProperty.Register(nameof(Angle),
        typeof(double), typeof(RecordView), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public RecordGlyph Glyph
    {
        get => (RecordGlyph)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    /// <summary>How much of the ring is filled, 0 to 1, clockwise from the top.</summary>
    public double Progress
    {
        get => (double)GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    /// <summary>How far the record has turned, in degrees clockwise. Its light and label turn; the ring and the symbol
    /// on the label stay upright.</summary>
    public double Angle
    {
        get => (double)GetValue(AngleProperty);
        set => SetValue(AngleProperty, value);
    }

    /// <summary>A real record's speed: 33 1/3 turns a minute.</summary>
    private const double DegreesPerSec = 200;

    /// <summary>Turns the record on by as much as it would turn in <paramref name="elapsed"/>.</summary>
    public void Turn(TimeSpan elapsed) => Angle = (Angle + DegreesPerSec * elapsed.TotalSeconds) % 360;

    private const double Size = 222, RingRadius = 108, DiscRadius = 99, LabelRadius = 40;
    private static readonly Point Centre = new(Size / 2, Size / 2);

    private static readonly Pen RingPen = RoundPen(Theme.Accent, 4);
    private static readonly Drawing Disc = DrawDisc();
    private static readonly Geometry PlayShape = Shape("M101 94L130 111L101 128Z"), StopShape = Shape("M98 98H124V124H98Z"),
        DropShape = Shape("M111 92V126M96 113L111 128L126 113");
    private static readonly Pen SolidGlyphPen = RoundPen(Brushes.White, 4), DropPen = RoundPen(Brushes.White, 7);

    protected override Size MeasureOverride(Size availableSize)
    {
        double side = Math.Min(Math.Min(availableSize.Width, availableSize.Height), Size);
        return new Size(side, side);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double scale = Math.Min(ActualWidth, ActualHeight) / Size;
        if (!(scale > 0)) return;
        dc.PushTransform(new ScaleTransform(scale, scale));
        dc.PushTransform(new RotateTransform(Angle, Centre.X, Centre.Y));
        dc.DrawDrawing(Disc);
        dc.Pop();
        double progress = Math.Clamp(Progress, 0, 1);
        if (progress > 0) dc.DrawGeometry(null, RingPen, Arc(progress));
        if (Glyph == RecordGlyph.Drop) dc.DrawGeometry(null, DropPen, DropShape);
        else dc.DrawGeometry(Brushes.White, SolidGlyphPen, Glyph == RecordGlyph.Play ? PlayShape : StopShape);
        dc.Pop();
    }

    private static Geometry Arc(double progress)
    {
        if (progress >= 0.9999) return new EllipseGeometry(Centre, RingRadius, RingRadius);
        var arc = new StreamGeometry();
        using (var ctx = arc.Open())
        {
            ctx.BeginFigure(OnCircle(RingRadius, -90), isFilled: false, isClosed: false);
            ctx.ArcTo(OnCircle(RingRadius, 360 * progress - 90), new Size(RingRadius, RingRadius), 0, progress > 0.5,
                SweepDirection.Clockwise, isStroked: true, isSmoothJoin: false);
        }
        arc.Freeze();
        return arc;
    }

    private static Point OnCircle(double radius, double degrees)
    {
        double a = degrees * Math.PI / 180;
        return new Point(Centre.X + radius * Math.Cos(a), Centre.Y + radius * Math.Sin(a));
    }

    /// <summary>Everything that never changes: the ring's track, the grooves, the light across them, and the label.</summary>
    private static Drawing DrawDisc()
    {
        var disc = new DrawingGroup();
        using (var dc = disc.Open())
        {
            dc.DrawEllipse(null, new Pen(Theme.Line, 4), Centre, RingRadius, RingRadius);
            var vinyl = new RadialGradientBrush(Color.FromRgb(0x0A, 0x22, 0x33), Color.FromRgb(0x06, 0x14, 0x20));
            vinyl.GradientStops[0].Offset = 0.4;
            dc.DrawEllipse(vinyl, null, Centre, DiscRadius, DiscRadius);
            for (int i = 0; i < 17; i++)
            {
                var groove = new SolidColorBrush(Color.FromArgb((byte)(28 + 13 * (i * 7 % 5)), 0x5F, 0xB6, 0xCB));
                dc.DrawEllipse(null, new Pen(groove, 1), Centre, 46 + i * 3.1, 46 + i * 3.1);
            }
            // The light: two opposite wedges, each a stack of ever narrower faint ones, so it fades out sideways.
            var light = new SolidColorBrush(Color.FromArgb(7, 0x4F, 0xC3, 0xDC));
            foreach (double axis in new[] { -48.0, 132.0 })
                for (double half = 2; half <= 24; half += 2)
                {
                    var wedge = new StreamGeometry();
                    using (var ctx = wedge.Open())
                    {
                        ctx.BeginFigure(Centre, isFilled: true, isClosed: true);
                        ctx.LineTo(OnCircle(DiscRadius, axis - half), isStroked: false, isSmoothJoin: false);
                        ctx.ArcTo(OnCircle(DiscRadius, axis + half), new Size(DiscRadius, DiscRadius), 0, false,
                            SweepDirection.Clockwise, isStroked: false, isSmoothJoin: false);
                    }
                    dc.DrawGeometry(light, null, wedge);
                }
            dc.DrawEllipse(new LinearGradientBrush(Theme.GradientStart, Theme.GradientEnd, 0), null, Centre, LabelRadius, LabelRadius);
            dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(0x73, 255, 255, 255)), 1), Centre, 36.5, 36.5);
        }
        disc.Freeze();
        return disc;
    }

    private static Geometry Shape(string path)
    {
        var shape = Geometry.Parse(path);
        shape.Freeze();
        return shape;
    }

    private static Pen RoundPen(Brush brush, double width)
    {
        var pen = new Pen(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        pen.Freeze();
        return pen;
    }
}
