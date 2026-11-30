namespace Flipbox.Core.Analysis;

/// <summary>
/// A constant-tempo bar grid. Bar 1 starts at <see cref="FirstDownbeatSec"/>, the earliest downbeat at or
/// after 0 s (so it lies in [0, BarSec)). The modifiers keep that invariant by folding the downbeat.
/// </summary>
public sealed record BeatGrid(double Bpm, int BeatsPerBar, double FirstDownbeatSec)
{
    public double BeatSec => 60.0 / Bpm;
    public double BarSec => BeatsPerBar * BeatSec;

    /// <summary>Start time of a 1-based bar.</summary>
    public double BarStartSec(int bar) => FirstDownbeatSec + (bar - 1) * BarSec;

    /// <summary>Number of whole bars from bar 1 up to <paramref name="durationSec"/>.</summary>
    public int BarCount(double durationSec) => Math.Max(0, BarsBefore(durationSec));

    /// <summary>1-based bar containing <paramref name="sec"/> (0 or less before bar 1).</summary>
    public int BarAt(double sec) => BarsBefore(sec) + 1;

    /// <summary>Whole bars from bar 1 to <paramref name="sec"/>. Snaps by 1e-9 bar before flooring so that
    /// <c>BarStartSec(n)</c>, whose division comes back as n-1-epsilon, counts as the start of bar n.</summary>
    private int BarsBefore(double sec) => (int)Math.Floor((sec - FirstDownbeatSec) / BarSec + BarSnap);

    private const double BarSnap = 1e-9;

    public BeatGrid WithBpm(double bpm)
    {
        if (!(bpm > 0)) throw new ArgumentOutOfRangeException(nameof(bpm));
        return Folded(this with { Bpm = bpm });
    }

    public BeatGrid WithMeter(int beatsPerBar)
    {
        if (beatsPerBar < 1) throw new ArgumentOutOfRangeException(nameof(beatsPerBar));
        return Folded(this with { BeatsPerBar = beatsPerBar });
    }

    /// <summary>Shifts the downbeat by <paramref name="ms"/> milliseconds (then folds it into the first bar).</summary>
    public BeatGrid Nudged(double ms) => Folded(this with { FirstDownbeatSec = FirstDownbeatSec + ms / 1000.0 });

    /// <summary>Moves <paramref name="g"/>'s downbeat by whole bars to the earliest downbeat at or after 0.</summary>
    internal static BeatGrid Folded(BeatGrid g) => g with { FirstDownbeatSec = Fold(g.FirstDownbeatSec, g.BarSec) };

    internal static double Fold(double sec, double barSec)
    {
        double f = sec - Math.Floor(sec / barSec) * barSec;
        return f >= barSec ? 0 : f;
    }
}
