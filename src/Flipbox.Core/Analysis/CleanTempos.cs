using System.Globalization;

namespace Flipbox.Core.Analysis;

/// <summary>An FL Studio tempo (4/4) at which the song's bars fit exactly: one 4/4 bar at <paramref name="Bpm"/>
/// lasts the song's bar length x 2^<paramref name="Exponent"/>.</summary>
public sealed record CleanTempo(double Bpm, int Exponent, bool InRange, bool Primary);

/// <summary>Stretching a clean tempo to a target tempo.</summary>
public sealed record StretchPlan(double CleanBpm, double TargetBpm)
{
    public double Ratio => TargetBpm / CleanBpm;
    public double PercentChange => (Ratio - 1) * 100;
    public bool Warn => Math.Abs(Ratio - 1) > 0.08;
}

public static class CleanTempoCalculator
{
    private const double MinCandidateBpm = 50;
    private const double MaxCandidateBpm = 250;
    private const double PrimaryBpm = 145;

    /// <summary>Clean tempos T = 240 / (BarSec * 2^k) within [50, 250]; in-range first, then BPM descending.</summary>
    public static IReadOnlyList<CleanTempo> Compute(BeatGrid grid, double minBpm, double maxBpm)
    {
        var candidates = Candidates(grid)
            .Select(c => (c.Bpm, c.Exponent, InRange: c.Bpm >= minBpm && c.Bpm <= maxBpm))
            .ToList();
        double? primaryBpm = candidates.Where(c => c.InRange)
            .OrderBy(c => Math.Abs(c.Bpm - PrimaryBpm)).Select(c => (double?)c.Bpm).FirstOrDefault();
        return candidates
            .OrderByDescending(c => c.InRange).ThenByDescending(c => c.Bpm)
            .Select(c => new CleanTempo(c.Bpm, c.Exponent, c.InRange, c.InRange && primaryBpm == c.Bpm))
            .ToList();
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
        return new StretchPlan(best.Bpm, targetBpm);
    }

    /// <summary>Length in FL bars of <paramref name="songBars"/> song bars when played at <paramref name="cleanBpm"/>.</summary>
    public static double FlBars(BeatGrid grid, int songBars, double cleanBpm) =>
        songBars * grid.BarSec / (240.0 / cleanBpm);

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

    private static IEnumerable<(double Bpm, int Exponent)> Candidates(BeatGrid grid)
    {
        for (int k = -12; k <= 12; k++)
        {
            double t = 240.0 / (grid.BarSec * Math.Pow(2, k));
            if (t >= MinCandidateBpm && t <= MaxCandidateBpm) yield return (t, k);
        }
    }
}
