using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using Flipbox.App.ViewModels;
using Flipbox.Core.Session;

namespace Flipbox.App.Controls;

public sealed class TimeRangeEventArgs(double startSec, double endSec) : EventArgs
{
    public double StartSec { get; } = startSec;
    public double EndSec { get; } = endSec;
}

/// <summary>
/// The song's waveform as rounded bars (<see cref="WaveformBars"/>), <see cref="Selection"/> in a lit box, and an amber
/// strip under the parts that don't follow the song's tempo. <see cref="ShowGrid"/> adds the bar lines of
/// <see cref="Snapshot"/>'s grid, for lining it up; a selection on its own local grid always shows that grid's lines.
/// Dragging raises <see cref="RangeSelected"/> with the dragged times (a click gives start = end); Alt+click raises
/// <see cref="DownbeatTapped"/>.
/// </summary>
public sealed class WaveformView : FrameworkElement
{
    public static readonly DependencyProperty PeaksProperty = DependencyProperty.Register(nameof(Peaks),
        typeof(WaveformPeaks), typeof(WaveformView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SnapshotProperty = DependencyProperty.Register(nameof(Snapshot),
        typeof(SessionSnapshot), typeof(WaveformView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SelectionProperty = DependencyProperty.Register(nameof(Selection),
        typeof(Selection), typeof(WaveformView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ShowGridProperty = DependencyProperty.Register(nameof(ShowGrid),
        typeof(bool), typeof(WaveformView), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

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

    /// <summary>Draw the song grid's bar lines.</summary>
    public bool ShowGrid
    {
        get => (bool)GetValue(ShowGridProperty);
        set => SetValue(ShowGridProperty, value);
    }

    public event EventHandler<TimeRangeEventArgs>? RangeSelected;
    public event EventHandler<double>? DownbeatTapped;

    private static readonly Brush SelectedWave = Frozen(new LinearGradientBrush(Theme.GradientStart, Theme.GradientEnd, 90));
    private static readonly Brush DragFill = Theme.Solid(0xEF, 0xF5, 0xF7, 0x28);
    private static readonly Pen BarPen = Frozen(new Pen(Theme.Solid(0xEF, 0xF5, 0xF7, 0x38), 1));
    private static readonly Pen StrongBarPen = Frozen(new Pen(Theme.Solid(0xEF, 0xF5, 0xF7, 0xA0), 1));
    private static readonly Pen LocalBarPen = Frozen(new Pen(Theme.Solid(0x2B, 0xC3, 0xD5, 0xB0), 1));
    private static readonly Pen SelectionPen = Frozen(new Pen(Theme.Accent, 1));

    /// <summary>Distance between the bars of the waveform, in pixels, and how much of it a bar fills.</summary>
    private const double WavePitch = 5, WaveFill = 0.58;
    /// <summary>The amber strip and the gap above it, below the waveform.</summary>
    private const double StripHeight = 4, StripGap = 6;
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
        double w = ActualWidth, h = ActualHeight - StripHeight - StripGap;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // the mouse works between the bars too
        var peaks = Peaks;
        if (peaks is null || !(peaks.DurationSec > 0) || w < 1 || h < 1) return;

        var selection = Selection;
        if (selection is not null)
        {
            double x0 = X(selection.StartSec), x1 = X(selection.EndSec);
            dc.DrawRoundedRectangle(Theme.Selected, SelectionPen, new Rect(x0, 0.5, Math.Max(2, x1 - x0), h - 1), 6, 6);
        }

        var snapshot = Snapshot;
        DrawWave(dc, peaks, snapshot, selection, w, h);
        if (snapshot is not null)
        {
            if (ShowGrid) DrawBarLines(dc, snapshot.Grid, 1, int.MaxValue, h, BarPen, StrongBarPen);
            DrawUnsteady(dc, snapshot, h + StripGap);
        }
        if (selection is { LocalGrid: true } sel)
            DrawBarLines(dc, sel.Grid, sel.StartBar + 1, sel.StartBar + sel.SongBars - 1, h, LocalBarPen, LocalBarPen);

        if (_dragFrom is { } a && _dragTo is { } b)
            dc.DrawRectangle(DragFill, null, new Rect(Math.Min(a, b), 0, Math.Abs(b - a), h));
    }

    /// <summary>An amber strip under each run of unsteady bars; an unsteady bar 1 also covers the audio before it.</summary>
    private void DrawUnsteady(DrawingContext dc, SessionSnapshot snapshot, double y)
    {
        var g = snapshot.Grid;
        var steady = snapshot.Analysis.SteadyBars;
        int b = 1;
        while (b <= steady.Length)
        {
            if (steady[b - 1]) { b++; continue; }
            int from = b;
            while (b <= steady.Length && !steady[b - 1]) b++;
            double x0 = from == 1 ? 0 : X(g.BarStartSec(from)), x1 = Math.Min(ActualWidth, X(g.BarStartSec(b)));
            dc.DrawRoundedRectangle(Theme.Warning, null, new Rect(x0, y, Math.Max(StripHeight, x1 - x0), StripHeight), 2, 2);
        }
    }

    /// <summary>One rounded bar every <see cref="WavePitch"/> pixels: lit inside the selection, dim where the song is
    /// off its tempo. A silent bar is still a dot, so silence shows where the song is.</summary>
    private void DrawWave(DrawingContext dc, WaveformPeaks peaks, SessionSnapshot? snapshot, Selection? selection, double w, double h)
    {
        int count = Math.Max(1, (int)(w / WavePitch));
        double pitch = w / count, width = pitch * WaveFill;
        var bars = WaveformBars.Compute(peaks, count);
        for (int i = 0; i < count; i++)
        {
            double sec = (i + 0.5) / count * peaks.DurationSec, height = Math.Max(width, bars[i] * h * 0.94);
            bool selected = selection is not null && sec >= selection.StartSec && sec < selection.EndSec;
            var brush = selected ? SelectedWave : IsSteady(snapshot, sec) ? Theme.Wave : Theme.DimWave;
            dc.DrawRoundedRectangle(brush, null, new Rect(i * pitch + (pitch - width) / 2, (h - height) / 2, width, height), width / 2, width / 2);
        }
    }

    private static bool IsSteady(SessionSnapshot? snapshot, double sec)
    {
        if (snapshot is null) return true;
        var steady = snapshot.Analysis.SteadyBars;
        return steady.Length == 0 || steady[Math.Clamp(snapshot.Grid.BarAt(sec), 1, steady.Length) - 1];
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
