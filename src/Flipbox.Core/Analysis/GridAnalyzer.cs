using Flipbox.Core.Audio;

namespace Flipbox.Core.Analysis;

public enum Confidence { High, Medium, Low }

/// <summary>Song-wide grid. <c>SteadyBars[i]</c> is bar i+1: whether it follows the grid (<see cref="SteadinessAnalyzer"/>).</summary>
public sealed record GridAnalysis(BeatGrid Grid, Confidence Confidence, double MeterRatio, bool[] SteadyBars);

/// <summary>Tempo, meter and first downbeat for a whole clip, or for a region of it.</summary>
public static class GridAnalyzer
{
    /// <summary>
    /// How much later the true onset is than where the spectral-flux envelope places it
    /// (<see cref="OnsetEnvelope.FrameToSec"/> keeps the plain frame-centre mapping; flux rises as soon as an
    /// onset enters the Hann window, so it peaks before the onset). Calibrated on <c>TestSignals</c> click
    /// tracks: FineDownbeatSec run with no bias on the true grid (72 tracks: 72/95/120/140/150/170 BPM,
    /// 3/4 and 4/4, 44.1 and 48 kHz, downbeats at 0.37/0.5013/0.9127 s) found the downbeat 9.69 ms early on
    /// average (sd 0.59 ms, range 8-11 ms). One song-wide constant, never tuned per tempo.
    /// </summary>
    public const double OnsetBiasSec = 0.0097;

    private const double MinDurationSec = 4;
    private const double SilentEnvelopeMean = 1e-6;
    private const int FineRangeMs = 40;
    private const double PolishRangeBpm = 0.05;
    private const double PolishStepBpm = 0.002;
    private const double HighMeterRatio = 1.5;
    private const double HighSteadyFraction = 0.6;
    /// <summary>Beat-phase scan resolution, per beat (~1 envelope frame at 110 BPM).</summary>
    private const int PhaseScanSteps = 96;
    /// <summary>Padding, in the global grid's bars, added on each side of a region before re-detecting it.</summary>
    private const double RegionPadBars = 2;

    public static GridAnalysis Analyze(AudioClip clip, OnsetEnvelope env)
    {
        if (clip.DurationSec < MinDurationSec) return Fallback(clip);
        var fit = Fit(env, 0, env.Values.Length);
        if (fit is null) return Fallback(clip);
        var (grid, meterRatio) = fit.Value;

        var steady = SteadinessAnalyzer.SteadyBars(env, grid, clip.DurationSec);
        double steadyFraction = steady.Length == 0 ? 0 : steady.Count(s => s) / (double)steady.Length;
        var confidence = meterRatio >= HighMeterRatio && steadyFraction >= HighSteadyFraction ? Confidence.High
            : meterRatio >= MeterDetector.MinRatio ? Confidence.Medium
            : Confidence.Low;
        return new GridAnalysis(grid, confidence, meterRatio, steady);
    }

    /// <summary>
    /// Local re-detect: tempo, meter and downbeat fitted to [<paramref name="startSec"/>, <paramref name="endSec"/>]
    /// plus <see cref="RegionPadBars"/> of <paramref name="global"/>'s bars each side (clipped to the clip).
    /// Returns <paramref name="global"/> when that span is shorter than 4 s, silent, or shows no tempo.
    /// </summary>
    public static BeatGrid AnalyzeRegion(OnsetEnvelope env, BeatGrid global, double startSec, double endSec)
    {
        int n = env.Values.Length;
        double pad = RegionPadBars * global.BarSec;
        int start = Math.Clamp((int)Math.Floor(env.SecToFrame(Math.Min(startSec, endSec) - pad)), 0, n);
        int end = Math.Clamp((int)Math.Ceiling(env.SecToFrame(Math.Max(startSec, endSec) + pad)), 0, n);
        if ((end - start) / env.FramesPerSecond < MinDurationSec) return global;
        return Fit(env, start, end)?.Grid ?? global;
    }

    /// <summary>Tempo, meter and downbeat from [startFrame, endFrame); null when it is empty, silent or tempo-less.</summary>
    private static (BeatGrid Grid, double MeterRatio)? Fit(OnsetEnvelope env, int startFrame, int endFrame)
    {
        if (endFrame <= startFrame) return null;
        double sum = 0;
        for (int i = startFrame; i < endFrame; i++) sum += env.Values[i];
        if (sum / (endFrame - startFrame) < SilentEnvelopeMean) return null;

        double bpm0 = TempoEstimator.Estimate(env, startFrame, endFrame);
        if (!(bpm0 > 0)) return null;

        // Fit a whole bar grid from each candidate beat phase and keep the one whose bars carry the strongest
        // downbeat-weighted accent.
        (BeatGrid Grid, double MeterRatio, double Score)? best = null;
        foreach (double phase in CandidatePhases(env, bpm0, startFrame, endFrame))
        {
            // The candidate phase is coarse, and the meter ratio is sensitive to where the beats are sampled,
            // so first fit the beat grid finely (as a 1-beat "bar": every beat weighted alike).
            var (bpm, beatSec) = PolishBeat(env, bpm0, env.FrameToSec(phase) + OnsetBiasSec, startFrame, endFrame);
            var meter = MeterDetector.Detect(env, bpm, env.SecToFrame(beatSec - OnsetBiasSec), startFrame, endFrame);
            var approx = new BeatGrid(bpm, meter.BeatsPerBar, beatSec + meter.DownbeatBeat * 60 / bpm);
            var (downbeatSec, score) = Fine(env, approx, startFrame, endFrame);
            if (best is null || score > best.Value.Score)
                best = (BeatGrid.Folded(approx with { FirstDownbeatSec = downbeatSec }), meter.Ratio, score);
        }
        return (best!.Value.Grid, best.Value.MeterRatio);
    }

    /// <summary>
    /// Beat phases to fit at <paramref name="bpm"/>, scanned in period/<see cref="PhaseScanSteps"/> steps: the
    /// highest-scoring phase, and the highest local maximum of the scan at least a quarter beat from it (none if
    /// there is no such peak). A phase sample is about a frame apart while flux peaks are only 1-2 frames wide, so
    /// with strong off-beat 8ths the off-beat peak can out-score a narrowly missed on-beat one (Sir Alonne, delayed
    /// by 11 ms, locked half a beat off). <see cref="Fit"/> fits both and keeps the bar grid whose downbeat-weighted
    /// <see cref="Fine"/> score is higher, i.e. the phase whose bars carry the strongest accent on beat 1.
    /// Known limitation: material accented on the "and" (an off-beat snare over four-on-the-floor, off-beat open
    /// hats) can still lock half a beat off; the UI offers a "shift half a beat" control for that.
    /// </summary>
    private static List<double> CandidatePhases(OnsetEnvelope env, double bpm, int startFrame, int endFrame)
    {
        const int n = PhaseScanSteps;
        double period = env.FramesPerSecond * 60 / bpm;
        var scores = new double[n];
        for (int i = 0; i < n; i++)
            scores[i] = TempoEstimator.GridScore(env, bpm, startFrame + period * i / n, startFrame, endFrame);
        int first = 0;
        for (int i = 1; i < n; i++) if (scores[i] > scores[first]) first = i;
        int second = -1;
        for (int i = 0; i < n; i++)
        {
            int d = Math.Abs(i - first);
            if (Math.Min(d, n - d) * 4 < n) continue;
            // A local maximum of the (circular) scan, not the shoulder of the first peak.
            bool peak = scores[i] > scores[(i + n - 1) % n] && scores[i] >= scores[(i + 1) % n];
            if (peak && (second < 0 || scores[i] > scores[second])) second = i;
        }
        var phases = new List<double> { startFrame + period * first / n };
        if (second >= 0) phases.Add(startFrame + period * second / n);
        return phases;
    }

    /// <summary>
    /// Downbeat time within +-40 ms of <paramref name="approx"/>'s, in 1 ms steps, maximising the weighted mean
    /// envelope at the grid's beats in [startFrame, endFrame - 1) (downbeats weighted x2; the envelope's last
    /// frame is left out as in <see cref="MeterDetector"/> and <see cref="TempoEstimator"/>, since
    /// <see cref="OnsetEnvelope.Interp"/> reads 0 there), corrected by <see cref="OnsetBiasSec"/>.
    /// Ties go to the smallest shift, so a beatless window returns <paramref name="approx"/>'s downbeat.
    /// Port of the prototype's localPhaseMs. Not folded.
    /// </summary>
    public static double FineDownbeatSec(OnsetEnvelope env, BeatGrid approx, int startFrame, int endFrame) =>
        Fine(env, approx, startFrame, endFrame).Sec;

    private static (double Sec, double Score) Fine(OnsetEnvelope env, BeatGrid approx, int startFrame, int endFrame)
    {
        double period = env.FramesPerSecond * approx.BeatSec;
        endFrame = Math.Min(endFrame, env.Values.Length);
        int bestMs = 0;
        double best = double.NegativeInfinity;
        // 0, -1, +1, -2, +2, ...: a strictly better score is needed to move further from approx.
        for (int i = 0; i <= 2 * FineRangeMs; i++)
        {
            int ms = (i + 1) / 2 * (i % 2 == 0 ? 1 : -1);
            double t0 = env.SecToFrame(approx.FirstDownbeatSec + ms / 1000.0 - OnsetBiasSec);
            double s = 0, w = 0;
            for (long k = (long)Math.Ceiling((startFrame - t0) / period); t0 + k * period < endFrame - 1; k++)
            {
                double wt = k % approx.BeatsPerBar == 0 ? 2 : 1;
                s += wt * env.Interp(t0 + k * period);
                w += wt;
            }
            if (w > 0) s /= w;
            if (s > best) { best = s; bestMs = ms; }
        }
        return (approx.FirstDownbeatSec + bestMs / 1000.0, best);
    }

    /// <summary>
    /// Joint fine fit of tempo (+-<see cref="PolishRangeBpm"/> in <see cref="PolishStepBpm"/> steps) and beat
    /// phase (1 ms). A tempo error of 0.01 BPM already drifts ~4 ms per minute at 72 BPM, which a phase fit
    /// over the whole clip spreads to the ends; Estimate was 0.011-0.015 BPM off on the 60 s click tracks
    /// (5 ms early first downbeat at 72 BPM). The phase is
    /// searched at the beat nearest mid-clip so tempo and phase do not trade off inside the +-40 ms window.
    /// Returns the tempo and a beat time (corrected for <see cref="OnsetBiasSec"/>).
    /// </summary>
    private static (double Bpm, double BeatSec) PolishBeat(
        OnsetEnvelope env, double bpm0, double approxBeatSec, int startFrame, int endFrame)
    {
        double midSec = env.FrameToSec((startFrame + endFrame) / 2.0);
        double beat0 = 60 / bpm0;
        double anchor = approxBeatSec + Math.Round((midSec - approxBeatSec) / beat0) * beat0;
        double bestScore = double.NegativeInfinity, bestBpm = bpm0, bestSec = anchor;
        int steps = (int)Math.Round(2 * PolishRangeBpm / PolishStepBpm);
        for (int i = 0; i <= steps; i++)
        {
            double bpm = bpm0 - PolishRangeBpm + i * PolishStepBpm;
            var (sec, score) = Fine(env, new BeatGrid(bpm, 1, anchor), startFrame, endFrame);
            if (score > bestScore) { bestScore = score; bestBpm = bpm; bestSec = sec; }
        }
        return (bestBpm, bestSec);
    }

    private static GridAnalysis Fallback(AudioClip clip)
    {
        var grid = new BeatGrid(120, 4, 0);
        // A default grid was not detected, so none of its bars counts as steady.
        return new GridAnalysis(grid, Confidence.Low, 0, new bool[grid.BarCount(clip.DurationSec)]);
    }
}
