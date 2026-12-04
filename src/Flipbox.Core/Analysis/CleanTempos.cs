using System.Globalization;

namespace Flipbox.Core.Analysis;

/// <summary>An FL Studio tempo (4/4) at which the song's bars fit: one 4/4 bar at <paramref name="ExactBpm"/> lasts
/// the song's bar length x 2^<paramref name="Exponent"/>. <paramref name="Bpm"/> is the tempo shown, named and typed
/// into FL: <paramref name="ExactBpm"/> snapped to a whole BPM when within
/// <see cref="CleanTempoCalculator.SnapToleranceBpm"/>, else the exact tempo.</summary>
public sealed record CleanTempo(double Bpm, double ExactBpm, int Exponent, bool InRange, bool Primary);

/// <summary>Stretching a clean tempo to a target tempo. <paramref name="CleanBpm"/> is the clean base as shown
/// (snapped); the ratio comes from <paramref name="ExactCleanBpm"/>, so the content lands exactly on the target.</summary>
public sealed record StretchPlan(double CleanBpm, double ExactCleanBpm, double TargetBpm)
{
    public double Ratio => TargetBpm / ExactCleanBpm;
    public double PercentChange => (Ratio - 1) * 100;
    public bool Warn => Math.Abs(Ratio - 1) > 0.08;
}

public static class CleanTempoCalculator
{
    /// <summary>A clean tempo T within this many BPM of a whole BPM is snapped to it. The cut then differs from the
    /// song's own bars by at most 240 x 0.05 / T^2 s per FL bar: about 0.56 ms per bar at 146 BPM (4.5 ms over 8),
    /// 2.3 ms per bar at 73.</summary>
    public const double SnapToleranceBpm = 0.05;

    private const double MinCandidateBpm = 50;
    private const double MaxCandidateBpm = 250;
    private const double PrimaryBpm = 145;

    /// <summary>Clean tempos T = 240 / (BarSec * 2^k) within [50, 250], each snapped (<see cref="Snap"/>);
    /// in-range first, then BPM descending. Range, primary and order use the snapped BPM.</summary>
    public static IReadOnlyList<CleanTempo> Compute(BeatGrid grid, double minBpm, double maxBpm)
    {
        var candidates = Candidates(grid)
            .Select(c => (c.Bpm, c.ExactBpm, c.Exponent, InRange: c.Bpm >= minBpm && c.Bpm <= maxBpm))
            .ToList();
        double? primaryBpm = candidates.Where(c => c.InRange)
            .OrderBy(c => Math.Abs(c.Bpm - PrimaryBpm)).Select(c => (double?)c.Bpm).FirstOrDefault();
        return candidates
            .OrderByDescending(c => c.InRange).ThenByDescending(c => c.Bpm)
            .Select(c => new CleanTempo(c.Bpm, c.ExactBpm, c.Exponent, c.InRange, c.InRange && primaryBpm == c.Bpm))
            .ToList();
    }

    /// <summary><paramref name="bpm"/> rounded to a whole BPM when within <see cref="SnapToleranceBpm"/> of it.</summary>
    public static double Snap(double bpm)
    {
        double rounded = Math.Round(bpm);
        return Math.Abs(bpm - rounded) <= SnapToleranceBpm ? rounded : bpm;
    }

    /// <summary>The clamp(T, min, max) over all clean tempos that needs the smallest stretch.</summary>
    public static double SuggestStretchTarget(IReadOnlyList<CleanTempo> tempos, double minBpm, double maxBpm)
    {
        if (tempos.Count == 0) return Math.Clamp(PrimaryBpm, minBpm, maxBpm);
        return tempos
            .Select(t => Math.Clamp(t.Bpm, minBpm, maxBpm))
            .Zip(tempos, (target, t) => (target, cost: Math.Abs(Math.Log(target / t.Bpm))))
            .MinBy(x => x.cost).target;
    }

    /// <summary>The clean tempo (any k in [50, 250]) nearest <paramref name="targetBpm"/> in ratio.</summary>
    public static StretchPlan PlanStretch(BeatGrid grid, double targetBpm)
    {
        var best = Candidates(grid).MinBy(c => Math.Abs(Math.Log(targetBpm / c.Bpm)));
        return new StretchPlan(best.Bpm, best.ExactBpm, targetBpm);
    }

    /// <summary>Length in FL bars of <paramref name="songBars"/> song bars played at <paramref name="cleanBpm"/>.
    /// For a clean tempo of the grid (exact or snapped) that is songBars / 2^k: snapping does not change it.
    /// Any other tempo gives the plain (fractional) length.</summary>
    public static double FlBars(BeatGrid grid, int songBars, double cleanBpm) =>
        CleanExponent(grid, cleanBpm) is int k
            ? songBars / Math.Pow(2, k)
            : songBars * grid.BarSec / (240.0 / cleanBpm);

    public static bool IsWholeFlBars(BeatGrid grid, int songBars, double cleanBpm)
    {
        double bars = FlBars(grid, songBars, cleanBpm);
        return bars >= 1 && Math.Abs(bars - Math.Round(bars)) < 1e-6;
    }

    public static string FormatBpm(double bpm)
    {
        double rounded = Math.Round(bpm);
        return Math.Abs(bpm - rounded) < 0.005
            ? rounded.ToString("0", CultureInfo.InvariantCulture)
            : bpm.ToString("0.00", CultureInfo.InvariantCulture);
    }

    /// <summary>The exponent k of the grid's clean tempo that <paramref name="bpm"/> is (exact or snapped), else null.</summary>
    private static int? CleanExponent(BeatGrid grid, double bpm)
    {
        if (!(bpm > 0) || !double.IsFinite(bpm)) return null;
        int k = (int)Math.Round(Math.Log2(240.0 / (grid.BarSec * bpm)));
        double exact = ExactBpm(grid, k);
        return Math.Abs(bpm - exact) < 1e-9 || bpm == Snap(exact) ? k : null;
    }

    private static double ExactBpm(BeatGrid grid, int k) => 240.0 / (grid.BarSec * Math.Pow(2, k));

    private static IEnumerable<(double Bpm, double ExactBpm, int Exponent)> Candidates(BeatGrid grid)
    {
        for (int k = -12; k <= 12; k++)
        {
            double t = ExactBpm(grid, k);
            if (t >= MinCandidateBpm && t <= MaxCandidateBpm) yield return (Snap(t), t, k);
        }
    }
}
