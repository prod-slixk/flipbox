namespace Flipbox.Core.Analysis;

/// <summary>
/// A constant-tempo bar grid. Bar 1 starts at <see cref="FirstDownbeatSec"/>, the earliest downbeat at or
/// after 0 s (so it lies in [0, BarSec)). The modifiers keep that invariant by folding <see cref="DownbeatSec"/>.
/// </summary>
public sealed record BeatGrid(double Bpm, int BeatsPerBar, double FirstDownbeatSec)
{
    /// <summary>The downbeat last found or set, wherever in the song it is: the bar lines are laid out from it. Shorter
    /// bars move <see cref="FirstDownbeatSec"/> to an earlier beat, and only this one still tells which beat long bars
    /// start on.</summary>
    public double DownbeatSec { get; init; } = FirstDownbeatSec;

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
        return LaidOut(this with { Bpm = bpm });
    }

    public BeatGrid WithMeter(int beatsPerBar)
    {
        if (beatsPerBar < 1) throw new ArgumentOutOfRangeException(nameof(beatsPerBar));
        return LaidOut(this with { BeatsPerBar = beatsPerBar });
    }

    /// <summary>Shifts the bar lines by <paramref name="ms"/> milliseconds.</summary>
    public BeatGrid Nudged(double ms) => WithDownbeatAt(DownbeatSec + ms / 1000.0);

    /// <summary>Puts a bar line at <paramref name="sec"/>, which stays one when the tempo or meter changes.</summary>
    public BeatGrid WithDownbeatAt(double sec) => LaidOut(this with { DownbeatSec = sec });

    /// <summary>Bar 1 of <paramref name="g"/> on the earliest downbeat at or after 0, whole bars from its
    /// <see cref="DownbeatSec"/>.</summary>
    private static BeatGrid LaidOut(BeatGrid g) => g with { FirstDownbeatSec = Fold(g.DownbeatSec, g.BarSec) };

    /// <summary>Moves <paramref name="g"/>'s first downbeat by whole bars to the earliest one at or after 0, and lays the
    /// bars out from there.</summary>
    internal static BeatGrid Folded(BeatGrid g)
    {
        double first = Fold(g.FirstDownbeatSec, g.BarSec);
        return g with { FirstDownbeatSec = first, DownbeatSec = first };
    }

    internal static double Fold(double sec, double barSec)
    {
        double f = sec - Math.Floor(sec / barSec) * barSec;
        return f >= barSec ? 0 : f;
    }
}
