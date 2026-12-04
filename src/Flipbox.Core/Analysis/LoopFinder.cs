namespace Flipbox.Core.Analysis;

public enum LoopLabel { DarkCalm, FullLoud, Sparse, Custom }

public sealed record LoopSuggestion(LoopLabel Label, int StartBar, int Bars, double Seam, int Stars, bool WeakSeam);

/// <summary>Picks 4- and 8-bar loop candidates by seam score and labels them calm / loud / sparse.</summary>
public static class LoopFinder
{
    /// <summary>Bars quieter than this can never be part of a loop and are ignored by the z-scores.</summary>
    public const double SilenceRmsDb = -50.0;
    public const double MinSeam = 0.8;
    /// <summary>Longest first: within a label, 8-bar loops are picked before 4-bar ones, so a 4-bar pick never blocks
    /// the 8-bar loop around it (per-label picks may not overlap).</summary>
    private static readonly int[] Lengths = { 8, 4 };
    private static readonly LoopLabel[] Labels = { LoopLabel.DarkCalm, LoopLabel.FullLoud, LoopLabel.Sparse };
    private const int PerLabelPerLength = 2;
    private const int FallbackCount = 3;
    // A window only earns a label if it is at least average for it (a "calm" loop must be calmer than the song mean).
    private const double ScoreEpsilon = 1e-9;

    /// <summary>Chroma cosine minus 0.5 x mean absolute log-band difference. Zero chroma gives cosine 0.</summary>
    public static double Similarity(BarFeature a, BarFeature b)
    {
        double d = 0, na = 0, nb = 0;
        int n = Math.Min(a.Chroma.Length, b.Chroma.Length);
        for (int i = 0; i < n; i++)
        {
            d += a.Chroma[i] * b.Chroma[i];
            na += a.Chroma[i] * a.Chroma[i];
            nb += b.Chroma[i] * b.Chroma[i];
        }
        double cos = na > 0 && nb > 0 ? d / Math.Sqrt(na * nb) : 0;

        int m = Math.Min(a.BandsLog.Length, b.BandsLog.Length);
        double dist = 0;
        for (int i = 0; i < m; i++) dist += Math.Abs(a.BandsLog[i] - b.BandsLog[i]);
        if (m > 0) dist /= m;
        return cos - 0.5 * dist;
    }

    /// <summary>Mean of sim(s, s+L) and sim(s-1, s+L-1); bars are 1-based and bars s-1 .. s+L must exist.</summary>
    public static double SeamScore(IReadOnlyList<BarFeature> bars, int startBar, int length)
    {
        BarFeature At(int bar) => bars[bar - 1];
        return (Similarity(At(startBar), At(startBar + length)) +
                Similarity(At(startBar - 1), At(startBar + length - 1))) / 2;
    }

    public static int Stars(double seam) =>
        seam >= 0.9 ? 5 : seam >= 0.85 ? 4 : seam >= 0.8 ? 3 : seam >= 0.7 ? 2 : 1;

    /// <summary>Suggestions ordered by label (DarkCalm, FullLoud, Sparse), best label score first.</summary>
    public static IReadOnlyList<LoopSuggestion> Suggest(IReadOnlyList<BarFeature> bars, bool[] steadyBars)
    {
        int count = bars.Count;
        var result = new List<LoopSuggestion>();
        if (count == 0) return result;

        bool Audible(int bar) => bars[bar - 1].RmsDb >= SilenceRmsDb;
        bool Steady(int bar) => bar - 1 < steadyBars.Length && steadyBars[bar - 1];

        var z = ZScores(bars);

        List<Window> Windows(Func<int, bool> bodyOk)
        {
            var list = new List<Window>();
            foreach (int len in Lengths)
                for (int s = 2; s + len <= count; s++)
                {
                    bool ok = true;
                    for (int b = s; b < s + len && ok; b++) ok = bodyOk(b);
                    if (ok) list.Add(MakeWindow(bars, z, s, len));
                }
            return list;
        }

        var steady = Windows(b => Audible(b) && Steady(b));
        var passing = steady.Where(w => w.Seam >= MinSeam).ToList();
        if (passing.Count > 0)
        {
            foreach (var label in Labels)
            {
                var chosen = new List<Window>();
                foreach (int len in Lengths)
                {
                    int taken = 0;
                    foreach (var w in passing.Where(w => w.Bars == len && w.ScoreFor(label) >= -ScoreEpsilon)
                                 .OrderByDescending(w => w.ScoreFor(label)).ThenBy(w => w.Start))
                    {
                        if (taken == PerLabelPerLength) break;
                        if (chosen.Any(c => Overlaps(c, w))) continue;
                        chosen.Add(w);
                        taken++;
                    }
                }
                result.AddRange(chosen.OrderByDescending(w => w.ScoreFor(label)).ThenBy(w => w.Start)
                    .Select(w => new LoopSuggestion(label, w.Start, w.Bars, w.Seam, Stars(w.Seam), false)));
            }
            if (result.Count > 0) return result;
        }

        // Fallback: the best seams among steady, audible windows only (suggestions come only from bars on the song
        // grid; with none, there are no suggestions), never overlapping each other. Only a seam below MinSeam is weak.
        var picks = new List<Window>();
        foreach (var w in steady.OrderByDescending(w => w.Seam).ThenBy(w => w.Start).ThenBy(w => w.Bars))
        {
            if (picks.Count == FallbackCount) break;
            if (picks.Any(p => Overlaps(p, w))) continue;
            picks.Add(w);
        }
        foreach (var w in picks)
            result.Add(new LoopSuggestion(w.BestLabel(), w.Start, w.Bars, w.Seam, Stars(w.Seam), w.Seam < MinSeam));
        return result;
    }

    private static bool Overlaps(Window a, Window b) => a.Start < b.Start + b.Bars && b.Start < a.Start + a.Bars;

    private sealed record Window(int Start, int Bars, double Seam, double Calm, double Loud, double Sparse)
    {
        /// <summary>Higher is better for every label (calm is negated so the lowest calm wins).</summary>
        public double ScoreFor(LoopLabel label) => label switch
        {
            LoopLabel.DarkCalm => -Calm,
            LoopLabel.FullLoud => Loud,
            _ => Sparse,
        };

        public LoopLabel BestLabel()
        {
            var best = LoopLabel.DarkCalm;
            foreach (var l in Labels)
                if (ScoreFor(l) > ScoreFor(best)) best = l;
            return best;
        }
    }

    private sealed record Z(double[] Rms, double[] Onset, double[] Peak, double[] Centroid);

    private static Window MakeWindow(IReadOnlyList<BarFeature> bars, Z z, int s, int len)
    {
        double calm = 0, loud = 0, sparse = 0;
        for (int b = s; b < s + len; b++)
        {
            int i = b - 1;
            calm += z.Rms[i] + z.Onset[i] + 0.5 * z.Centroid[i];
            loud += z.Rms[i];
            sparse += -z.Onset[i] + z.Peak[i];
        }
        return new Window(s, len, SeamScore(bars, s, len), calm / len, loud / len, sparse / len);
    }

    /// <summary>Z-scores per feature over audible bars only; a zero-variance feature gives all zeros.</summary>
    private static Z ZScores(IReadOnlyList<BarFeature> bars)
    {
        var counted = bars.Where(b => b.RmsDb >= SilenceRmsDb).ToList();
        double[] Score(Func<BarFeature, double> f)
        {
            var z = new double[bars.Count];
            if (counted.Count == 0) return z;
            double mean = counted.Average(f);
            double sd = Math.Sqrt(counted.Average(b => (f(b) - mean) * (f(b) - mean)));
            if (sd < 1e-12) return z;
            for (int i = 0; i < bars.Count; i++) z[i] = (f(bars[i]) - mean) / sd;
            return z;
        }
        return new Z(Score(b => b.RmsDb), Score(b => b.OnsetDensity), Score(b => b.PeakToMean), Score(b => b.CentroidHz));
    }
}
