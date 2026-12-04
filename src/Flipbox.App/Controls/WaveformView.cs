using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using Flipbox.App.ViewModels;
using Flipbox.Core.Audio;
using Flipbox.Core.Session;

namespace Flipbox.App.Controls;

/// <summary>
/// A song's min/max envelope at a fixed number of columns, computed once per song so drawing never touches samples.
/// Column c covers samples [c·N/Columns, (c+1)·N/Columns) of every channel.
/// </summary>
public sealed class WaveformPeaks
{
    public const int DefaultColumns = 4096;

    private WaveformPeaks(float[] min, float[] max, float[] rms, float peak, double durationSec)
    {
        Min = min;
        Max = max;
        Rms = rms;
        Peak = peak;
        DurationSec = durationSec;
    }

    public float[] Min { get; }
    public float[] Max { get; }
    /// <summary>RMS of each column over all channels: shows loud and calm passages that the peaks of a loud
    /// master (flat at full scale) hide.</summary>
    public float[] Rms { get; }
    /// <summary>Largest absolute sample of the song (can exceed 1 for a hot MP3), for scaling the drawing.</summary>
    public float Peak { get; }
    public int Columns => Min.Length;
    public double DurationSec { get; }

    public static WaveformPeaks Compute(AudioClip clip, int columns = DefaultColumns)
    {
        ArgumentNullException.ThrowIfNull(clip);
        long n = clip.Length;
        int cols = (int)Math.Max(1, Math.Min(columns, n));
        var min = new float[cols];
        var max = new float[cols];
        var rms = new float[cols];
        float peak = 0;
        for (int c = 0; c < cols && n > 0; c++)
        {
            int from = (int)(c * n / cols), to = (int)((c + 1) * n / cols);
            float lo = float.MaxValue, hi = float.MinValue;
            double sum = 0;
            foreach (var ch in clip.Channels)
                for (int i = from; i < to; i++)
                {
                    float v = ch[i];
                    if (v < lo) lo = v;
                    if (v > hi) hi = v;
                    sum += v * v;
                }
            if (to <= from) lo = hi = 0;
            (min[c], max[c]) = (lo, hi);
            rms[c] = to > from ? (float)Math.Sqrt(sum / ((to - from) * (double)clip.ChannelCount)) : 0;
            peak = Math.Max(peak, Math.Max(Math.Abs(lo), Math.Abs(hi)));
        }
        return new WaveformPeaks(min, max, rms, peak, clip.DurationSec);
    }
}

public sealed class TimeRangeEventArgs(double startSec, double endSec) : EventArgs
{
    public double StartSec { get; } = startSec;
    public double EndSec { get; } = endSec;
}

/// <summary>
/// The song's waveform (min/max per pixel column from <see cref="Peaks"/>), the bar lines of
/// <see cref="Snapshot"/>'s grid, its unsteady bars shaded, and <see cref="Selection"/> (with its own bar lines when
/// it uses a local grid). Dragging raises <see cref="RangeSelected"/> with the dragged times (a click gives
/// start = end); Alt+click raises <see cref="DownbeatTapped"/>.
/// </summary>
public sealed class WaveformView : FrameworkElement
{
    public static readonly DependencyProperty PeaksProperty = DependencyProperty.Register(nameof(Peaks),
        typeof(WaveformPeaks), typeof(WaveformView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SnapshotProperty = DependencyProperty.Register(nameof(Snapshot),
        typeof(SessionSnapshot), typeof(WaveformView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SelectionProperty = DependencyProperty.Register(nameof(Selection),
        typeof(Selection), typeof(WaveformView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public WaveformPeaks? Peaks
    {
        get => (WaveformPeaks?)GetValue(PeaksProperty);
        set => SetValue(PeaksProperty, value);
    }

    /// <summary>The session state drawn: grid and steady bars are read from this one snapshot.</summary>
    public SessionSnapshot? Snapshot
    {
        get => (SessionSnapshot?)GetValue(SnapshotProperty);
        set => SetValue(SnapshotProperty, value);
    }

    public Selection? Selection
    {
        get => (Selection?)GetValue(SelectionProperty);
        set => SetValue(SelectionProperty, value);
    }

    public event EventHandler<TimeRangeEventArgs>? RangeSelected;
    public event EventHandler<double>? DownbeatTapped;

    private static readonly Brush Back = Frozen(new SolidColorBrush(Color.FromRgb(0x1B, 0x1B, 0x22)));
    private static readonly Brush Wave = Frozen(new SolidColorBrush(Color.FromRgb(0x4E, 0x4E, 0x62)));
    private static readonly Brush WaveRms = Frozen(new SolidColorBrush(Color.FromRgb(0xA8, 0xA8, 0xC0)));
    /// <summary>Drawn over the wave: a translucent amber wash plus a solid strip along the bottom edge.</summary>
    private static readonly Brush Unsteady = Frozen(new SolidColorBrush(Color.FromArgb(0x48, 0xE0, 0x8A, 0x2E)));
    private static readonly Brush UnsteadyStrip = Frozen(new SolidColorBrush(Color.FromRgb(0xE0, 0x8A, 0x2E)));
    private static readonly Brush SelectionFill = Frozen(new SolidColorBrush(Color.FromArgb(0x40, 0x9B, 0x6B, 0xFF)));
    private static readonly Brush DragFill = Frozen(new SolidColorBrush(Color.FromArgb(0x28, 0xEC, 0xEC, 0xF2)));
    private static readonly Pen BarPen = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromArgb(0x30, 0xEC, 0xEC, 0xF2))), 1));
    private static readonly Pen StrongBarPen = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromArgb(0x90, 0xEC, 0xEC, 0xF2))), 1));
    private static readonly Pen LocalBarPen = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromArgb(0xB0, 0x9B, 0x6B, 0xFF))), 1));
    private static readonly Pen SelectionPen = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromRgb(0x9B, 0x6B, 0xFF))), 2));

    /// <summary>Bar lines closer than this (in pixels) are thinned to every 2nd, 4th, … bar.</summary>
    private const double MinBarLineSpacing = 6;
    /// <summary>A press and release closer than this (in pixels) is a click, not a drag.</summary>
    private const double ClickSlop = 4;

    private double? _dragFrom, _dragTo;

    public WaveformView()
    {
        Cursor = Cursors.IBeam;
        Focusable = false;
        ClipToBounds = true;
    }

    private static T Frozen<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }

    private double Duration => Peaks?.DurationSec ?? 0;
    private double X(double sec) => Duration > 0 ? sec / Duration * ActualWidth : 0;
    private double Sec(double x) => ActualWidth > 0 ? Math.Clamp(x, 0, ActualWidth) / ActualWidth * Duration : 0;

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Back, null, new Rect(0, 0, w, h));
        var peaks = Peaks;
        if (peaks is null || !(peaks.DurationSec > 0) || w < 1 || h < 1) return;

        var snapshot = Snapshot;
        DrawWave(dc, peaks, w, h);
        if (snapshot is not null)
        {
            DrawBarLines(dc, snapshot.Grid, 1, int.MaxValue, h, BarPen, StrongBarPen);
            DrawUnsteady(dc, snapshot, h); // over the wave, so a loud passage can't hide it
        }

        if (Selection is { } sel)
        {
            double x0 = X(sel.StartSec), x1 = X(sel.EndSec);
            dc.DrawRectangle(SelectionFill, null, new Rect(x0, 0, Math.Max(1, x1 - x0), h));
            if (sel.LocalGrid)
                DrawBarLines(dc, sel.Grid, sel.StartBar + 1, sel.StartBar + sel.SongBars - 1, h, LocalBarPen, LocalBarPen);
            dc.DrawLine(SelectionPen, new Point(x0, 0), new Point(x0, h));
            dc.DrawLine(SelectionPen, new Point(x1, 0), new Point(x1, h));
        }

        if (_dragFrom is { } a && _dragTo is { } b)
            dc.DrawRectangle(DragFill, null, new Rect(Math.Min(a, b), 0, Math.Abs(b - a), h));
    }

    /// <summary>Runs of unsteady bars as one shaded band each; an unsteady bar 1 also shades the audio before it.</summary>
    private void DrawUnsteady(DrawingContext dc, SessionSnapshot snapshot, double h)
    {
        var g = snapshot.Grid;
        var steady = snapshot.Analysis.SteadyBars;
        int b = 1;
        while (b <= steady.Length)
        {
            if (steady[b - 1]) { b++; continue; }
            int from = b;
            while (b <= steady.Length && !steady[b - 1]) b++;
            double x0 = from == 1 ? 0 : X(g.BarStartSec(from)), x1 = X(g.BarStartSec(b));
            dc.DrawRectangle(Unsteady, null, new Rect(x0, 0, Math.Max(0, x1 - x0), h));
            dc.DrawRectangle(UnsteadyStrip, null, new Rect(x0, h - 4, Math.Max(0, x1 - x0), 4));
        }
    }

    /// <summary>The peaks (min/max of each pixel column) dim, and the RMS over them brighter, both scaled to the
    /// song's own peak.</summary>
    private static void DrawWave(DrawingContext dc, WaveformPeaks peaks, double w, double h)
    {
        int px = (int)Math.Ceiling(w), cols = peaks.Columns;
        var top = new Point[px];
        var bottom = new Point[px];
        var rmsTop = new Point[px];
        var rmsBottom = new Point[px];
        double mid = h / 2, scale = h / 2 * 0.95 / Math.Max(peaks.Peak, 1e-6f);
        for (int x = 0; x < px; x++)
        {
            int c0 = (int)((long)x * cols / px), c1 = Math.Max(c0 + 1, (int)((long)(x + 1) * cols / px));
            float lo = float.MaxValue, hi = float.MinValue;
            double sq = 0;
            int count = 0;
            for (int c = c0; c < c1 && c < cols; c++, count++)
            {
                if (peaks.Min[c] < lo) lo = peaks.Min[c];
                if (peaks.Max[c] > hi) hi = peaks.Max[c];
                sq += (double)peaks.Rms[c] * peaks.Rms[c];
            }
            if (lo > hi) lo = hi = 0;
            double r = count > 0 ? Math.Sqrt(sq / count) * scale : 0;
            // At least a hairline, so silence still shows where the song is.
            double yTop = mid - hi * scale, yBottom = mid - lo * scale;
            if (yBottom - yTop < 1) (yTop, yBottom) = (mid - 0.5, mid + 0.5);
            top[x] = new Point(x, yTop);
            bottom[x] = new Point(x + 1, yBottom);
            rmsTop[x] = new Point(x, mid - Math.Max(0.5, r));
            rmsBottom[x] = new Point(x + 1, mid + Math.Max(0.5, r));
        }
        dc.DrawGeometry(Wave, null, Outline(top, bottom, px));
        dc.DrawGeometry(WaveRms, null, Outline(rmsTop, rmsBottom, px));
    }

    /// <summary>A filled shape: <paramref name="top"/> left to right, then <paramref name="bottom"/> right to left.</summary>
    private static StreamGeometry Outline(Point[] top, Point[] bottom, int px)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(top[0], isFilled: true, isClosed: true);
            ctx.PolyLineTo(top.Skip(1).Append(new Point(px, top[^1].Y)).ToList(), isStroked: false, isSmoothJoin: false);
            ctx.PolyLineTo(bottom.Reverse().Append(new Point(0, bottom[0].Y)).ToList(), isStroked: false, isSmoothJoin: false);
        }
        geometry.Freeze();
        return geometry;
    }

    /// <summary>Bar lines of <paramref name="grid"/> for bars <paramref name="first"/>..<paramref name="last"/> that fall
    /// inside the song, thinned to keep them <see cref="MinBarLineSpacing"/> apart; every 4th bar (1, 5, 9, …) is
    /// drawn stronger so bars are easy to count.</summary>
    private void DrawBarLines(DrawingContext dc, Core.Analysis.BeatGrid grid, int first, int last, double h, Pen pen, Pen strong)
    {
        double barPx = X(grid.BarSec);
        if (!(barPx > 0)) return;
        int step = 1;
        while (barPx * step < MinBarLineSpacing) step *= 2;
        last = Math.Min(last, grid.BarCount(Duration) + 1);
        for (int bar = Math.Max(1, first); bar <= last; bar++)
        {
            if ((bar - 1) % step != 0) continue;
            double x = Math.Round(X(grid.BarStartSec(bar))) + 0.5;
            dc.DrawLine((bar - 1) % (4 * step) == 0 ? strong : pen, new Point(x, 0), new Point(x, h));
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (Peaks is null) return;
        double x = e.GetPosition(this).X;
        e.Handled = true;
        if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0)
        {
            DownbeatTapped?.Invoke(this, Sec(x));
            return;
        }
        _dragFrom = _dragTo = Math.Clamp(x, 0, ActualWidth);
        CaptureMouse();
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragFrom is null || !IsMouseCaptured) return;
        _dragTo = Math.Clamp(e.GetPosition(this).X, 0, ActualWidth);
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragFrom is not { } a) return;
        double b = Math.Clamp(e.GetPosition(this).X, 0, ActualWidth);
        _dragFrom = _dragTo = null;
        ReleaseMouseCapture();
        InvalidateVisual();
        e.Handled = true;
        if (Math.Abs(b - a) < ClickSlop) RangeSelected?.Invoke(this, new TimeRangeEventArgs(Sec(a), Sec(a)));
        else RangeSelected?.Invoke(this, new TimeRangeEventArgs(Sec(Math.Min(a, b)), Sec(Math.Max(a, b))));
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_dragFrom is null) return;
        _dragFrom = _dragTo = null; // e.g. the window lost focus mid-drag: cancel
        InvalidateVisual();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
}
