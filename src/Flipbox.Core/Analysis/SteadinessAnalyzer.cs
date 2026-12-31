namespace Flipbox.Core.Analysis;

/// <summary>
/// Which bars follow the song-wide grid. Each bar is judged on a <see cref="WindowSec"/> window centred on it
/// (clipped to the file, at least <see cref="MinWindowSec"/>): the best local tempo near the global one, and how far
/// the global grid's beats must shift to fit the window. A bar is steady when
/// (|local - global| &lt;= <see cref="MaxTempoDiffBpm"/> or the global tempo scores at least
/// <see cref="MinScoreRatio"/> of the local best) and |shift| &lt;= <see cref="MaxPhaseOffsetMs"/>, and the window
/// is not silent.
/// </summary>
public static class SteadinessAnalyzer
{
    public const double WindowSec = 20;
    /// <summary>
    /// Shortest window: one cut short by the start or end of the file is extended inward only to this length.
    /// Sliding edge windows to the full <see cref="WindowSec"/> judged every bar of a song's first (last) 10 s on
    /// the same 20 s of audio: Sir Alonne's rubato 0-10 s opening shared the 0-20 s window, whose loose pulse
    /// happened to peak 0.25 BPM from the global tempo, so the whole opening read as steady.
    /// </summary>
    public const double MinWindowSec = 10;
    /// <summary>
    /// Local tempo search half-range around the global tempo. Wider than the +-6 first proposed: off-tempo
    /// material must be able to win the search, or a window that is mostly off-tempo intro still has the global
    /// tempo as its best (its in-tempo part is the only coherent pulse within reach). Sir Alonne's intro runs at
    /// ~118 against 109.5 (+8.5); with +-6, a 118-then-109.5 click song left the intro bars at 11.8-16.7 s steady.
    /// </summary>
    public const double TempoRangeBpm = 10;
    public const double TempoStepBpm = 0.05;
    /// <summary>
    /// A local best tempo this close to the global one counts as the same tempo. The design says ~0.5; 0.4 because
    /// Sir Alonne's unsteady intro has a window peaking 0.45 off, while its steady body's local peaks that score
    /// the global tempo below <see cref="MinScoreRatio"/> stay within 0.3 of it.
    /// </summary>
    public const double MaxTempoDiffBpm = 0.4;
    /// <summary>Otherwise the global tempo must score at least this fraction of the local best.</summary>
    public const double MinScoreRatio = 0.9;
    /// <summary>Largest shift of the global grid's beats (from the +-40 ms fine search) still counted as on-grid.</summary>
    public const double MaxPhaseOffsetMs = 15;

    private const double SilentEnvelopeMean = 1e-6;
    /// <summary>Tempos per window whose best whole-frame phase is polished to <see cref="FinePhaseStepFrames"/>.</summary>
    private const int PolishedTempos = 8;
    private const double FinePhaseStepFrames = 0.1;

    /// <summary><c>result[i]</c> is bar i+1 of <paramref name="grid"/>; one entry per whole bar up to <paramref name="durationSec"/>.</summary>
    public static bool[] SteadyBars(OnsetEnvelope env, BeatGrid grid, double durationSec)
    {
        int bars = grid.BarCount(durationSec), n = env.Values.Length;
        var steady = new bool[bars];
        if (bars == 0 || n < 2) return steady;

        var prefix = new double[n + 1];
        for (int i = 0; i < n; i++) prefix[i + 1] = prefix[i] + env.Values[i];
        var windows = new (int Start, int End)[bars];
        for (int b = 0; b < bars; b++)
        {
            var (startSec, endSec) = Window(grid.BarStartSec(b + 1) + grid.BarSec / 2, durationSec);
            int start = Math.Clamp((int)Math.Floor(env.SecToFrame(startSec)), 0, n);
            int end = Math.Clamp((int)Math.Ceiling(env.SecToFrame(endSec)), 0, n);
            windows[b] = (start, end);
        }

        var local = LocalBest(env, grid.Bpm, windows);
        for (int b = 0; b < bars; b++)
        {
            var (start, end) = windows[b];
            if (end - start < 2 || (prefix[end] - prefix[start]) / (end - start) < SilentEnvelopeMean) continue;

            double downbeat = GridAnalyzer.FineDownbeatSec(env, grid, start, end);
            // The fine search moves in whole ms; rounding keeps an exact 15 ms shift from reading as 15.000001.
            if (Math.Round(Math.Abs(downbeat - grid.FirstDownbeatSec) * 1000) > MaxPhaseOffsetMs) continue;
            // Wrap the beat phase back to the first beat at or after the window start, so beats between the window
            // start and the (folded, up to a bar later) first downbeat are scored too.
            double period = env.FramesPerSecond * 60 / grid.Bpm;
            double phase = env.SecToFrame(downbeat - GridAnalyzer.OnsetBiasSec);
            phase -= Math.Floor((phase - start) / period) * period;
            double globalScore = TempoEstimator.GridScore(env, grid.Bpm, phase, start, end);
            var (localBpm, localScore) = local[b];
            steady[b] = Math.Abs(localBpm - grid.Bpm) <= MaxTempoDiffBpm || globalScore >= MinScoreRatio * localScore;
        }
        return steady;
    }

    /// <summary>
    /// A <see cref="WindowSec"/> window centred on <paramref name="centre"/>, clipped to the file; when that leaves
    /// less than <see cref="MinWindowSec"/>, extended inward to that length (or the whole file).
    /// </summary>
    private static (double Start, double End) Window(double centre, double durationSec)
    {
        double start = Math.Max(0, centre - WindowSec / 2), end = Math.Min(durationSec, centre + WindowSec / 2);
        if (end - start < MinWindowSec)
        {
            if (start <= 0) end = Math.Min(durationSec, MinWindowSec);
            else start = Math.Max(0, durationSec - MinWindowSec);
        }
        return (start, end);
    }

    /// <summary>
    /// For each window, the tempo within +-<see cref="TempoRangeBpm"/> of <paramref name="globalBpm"/> (in
    /// <see cref="TempoStepBpm"/> steps) with the highest best-phase <see cref="TempoEstimator.GridScore"/> measure
    /// (mean envelope at phase + k*period in [start, end - 1)).
    /// Every tempo is scored at every whole-frame phase from per-phase running sums over the whole envelope, so a
    /// window costs O(1) per phase; then each window's <see cref="PolishedTempos"/> best tempos have their phase
    /// polished to +-1 frame in <see cref="FinePhaseStepFrames"/> steps (flux peaks are only 1-2 frames wide).
    /// </summary>
    private static (double Bpm, double Score)[] LocalBest(OnsetEnvelope env, double globalBpm, (int Start, int End)[] windows)
    {
        int n = env.Values.Length;
        int steps = (int)Math.Round(2 * TempoRangeBpm / TempoStepBpm);
        var bpms = new double[steps + 1];
        for (int i = 0; i <= steps; i++) bpms[i] = globalBpm - TempoRangeBpm + i * TempoStepBpm;

        var coarse = new double[windows.Length, bpms.Length];
        var coarsePhase = new int[windows.Length, bpms.Length];
        var sums = Array.Empty<double>();
        var offsets = new int[n + 1];
        for (int i = 0; i < bpms.Length; i++)
        {
            for (int w = 0; w < windows.Length; w++) coarse[w, i] = double.NegativeInfinity;
            if (!(bpms[i] > 0)) continue;
            double period = env.FramesPerSecond * 60 / bpms[i];
            int phases = Math.Min((int)Math.Ceiling(period), n);
            int need = phases * ((int)Math.Ceiling(n / period) + 2);
            if (sums.Length < need) sums = new double[need];

            // Running sums for each phase p of env at p + k*period (t < n - 1), laid out one run after another.
            int pos = 0;
            for (int p = 0; p < phases; p++)
            {
                offsets[p] = pos;
                sums[pos++] = 0;
                for (double t = p; t < n - 1; t += period) { sums[pos] = sums[pos - 1] + env.Interp(t); pos++; }
            }
            offsets[phases] = pos;

            for (int w = 0; w < windows.Length; w++)
            {
                var (start, end) = windows[w];
                for (int p = 0; p < phases; p++)
                {
                    int count = offsets[p + 1] - offsets[p] - 1;
                    int k0 = (int)Math.Max(0, Math.Ceiling((start - p) / period));
                    int k1 = (int)Math.Min(count, Math.Max(0, Math.Ceiling((end - 1 - p) / period)));
                    if (k1 <= k0) continue;
                    double s = (sums[offsets[p] + k1] - sums[offsets[p] + k0]) / (k1 - k0);
                    if (s > coarse[w, i]) { coarse[w, i] = s; coarsePhase[w, i] = p; }
                }
            }
        }

        var result = new (double Bpm, double Score)[windows.Length];
        var order = new int[bpms.Length];
        var keys = new double[bpms.Length];
        for (int w = 0; w < windows.Length; w++)
        {
            var (start, end) = windows[w];
            for (int i = 0; i < bpms.Length; i++) { order[i] = i; keys[i] = -coarse[w, i]; }
            Array.Sort(keys, order);
            double bestBpm = globalBpm, best = double.NegativeInfinity;
            for (int j = 0; j < Math.Min(PolishedTempos, order.Length); j++)
            {
                int i = order[j];
                if (double.IsNegativeInfinity(coarse[w, i])) break;
                double s = coarse[w, i];
                for (double d = -1; d <= 1 + 1e-9; d += FinePhaseStepFrames)
                    s = Math.Max(s, TempoEstimator.GridScore(env, bpms[i], coarsePhase[w, i] + d, start, end));
                if (s > best) { best = s; bestBpm = bpms[i]; }
            }
            result[w] = (bestBpm, best);
        }
        return result;
    }
}
