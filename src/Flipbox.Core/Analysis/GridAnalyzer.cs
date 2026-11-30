using Flipbox.Core.Audio;

namespace Flipbox.Core.Analysis;

public enum Confidence { High, Medium, Low }

/// <summary>Song-wide grid. <c>SteadyBars[i]</c> is bar i+1 (Task 6 fills it; until then all true).</summary>
public sealed record GridAnalysis(BeatGrid Grid, Confidence Confidence, double MeterRatio, bool[] SteadyBars);

/// <summary>Tempo, meter and first downbeat for a whole clip.</summary>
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

    public static GridAnalysis Analyze(AudioClip clip, OnsetEnvelope env)
    {
        int n = env.Values.Length;
        if (clip.DurationSec < MinDurationSec || n == 0 || env.Values.Average(v => (double)v) < SilentEnvelopeMean)
            return Fallback(clip);

        double bpm0 = TempoEstimator.Estimate(env, 0, n);
        if (!(bpm0 > 0)) return Fallback(clip);
        double phase = TempoEstimator.Refine(env, bpm0, 0, 0.01, 0, n).PhaseFrame;

        // Refine's phase is coarse (period/48), and the meter ratio is sensitive to where the beats are sampled,
        // so first fit the beat grid finely (as a 1-beat "bar": every beat weighted alike).
        var (bpm, beatSec) = PolishBeat(env, bpm0, env.FrameToSec(phase) + OnsetBiasSec, n);
        var meter = MeterDetector.Detect(env, bpm, env.SecToFrame(beatSec - OnsetBiasSec), 0, n);

        var approx = new BeatGrid(bpm, meter.BeatsPerBar, beatSec + meter.DownbeatBeat * 60 / bpm);
        var grid = BeatGrid.Folded(approx with { FirstDownbeatSec = FineDownbeatSec(env, approx, 0, n) });

        var steady = Enumerable.Repeat(true, grid.BarCount(clip.DurationSec)).ToArray();
        double steadyFraction = 1; // Task 6 derives this from SteadyBars.
        var confidence = meter.Ratio >= HighMeterRatio && steadyFraction >= HighSteadyFraction ? Confidence.High
            : meter.Ratio >= MeterDetector.MinRatio ? Confidence.Medium
            : Confidence.Low;
        return new GridAnalysis(grid, confidence, meter.Ratio, steady);
    }

    /// <summary>
    /// Downbeat time within +-40 ms of <paramref name="approx"/>'s, in 1 ms steps, maximising the weighted mean
    /// envelope at the grid's beats in [startFrame, endFrame) (downbeats weighted x2), corrected by
    /// <see cref="OnsetBiasSec"/>. Port of the prototype's localPhaseMs. Not folded.
    /// </summary>
    public static double FineDownbeatSec(OnsetEnvelope env, BeatGrid approx, int startFrame, int endFrame) =>
        Fine(env, approx, startFrame, endFrame).Sec;

    private static (double Sec, double Score) Fine(OnsetEnvelope env, BeatGrid approx, int startFrame, int endFrame)
    {
        double period = env.FramesPerSecond * approx.BeatSec;
        endFrame = Math.Min(endFrame, env.Values.Length);
        int bestMs = 0;
        double best = double.NegativeInfinity;
        for (int ms = -FineRangeMs; ms <= FineRangeMs; ms++)
        {
            double t0 = env.SecToFrame(approx.FirstDownbeatSec + ms / 1000.0 - OnsetBiasSec);
            double s = 0, w = 0;
            for (long k = (long)Math.Ceiling((startFrame - t0) / period); t0 + k * period < endFrame; k++)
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
    private static (double Bpm, double BeatSec) PolishBeat(OnsetEnvelope env, double bpm0, double approxBeatSec, int n)
    {
        double midSec = env.FrameToSec(n / 2.0);
        double beat0 = 60 / bpm0;
        double anchor = approxBeatSec + Math.Round((midSec - approxBeatSec) / beat0) * beat0;
        double bestScore = double.NegativeInfinity, bestBpm = bpm0, bestSec = anchor;
        int steps = (int)Math.Round(2 * PolishRangeBpm / PolishStepBpm);
        for (int i = 0; i <= steps; i++)
        {
            double bpm = bpm0 - PolishRangeBpm + i * PolishStepBpm;
            var (sec, score) = Fine(env, new BeatGrid(bpm, 1, anchor), 0, n);
            if (score > bestScore) { bestScore = score; bestBpm = bpm; bestSec = sec; }
        }
        return (bestBpm, bestSec);
    }

    private static GridAnalysis Fallback(AudioClip clip)
    {
        var grid = new BeatGrid(120, 4, 0);
        return new GridAnalysis(grid, Confidence.Low, 0, Enumerable.Repeat(true, grid.BarCount(clip.DurationSec)).ToArray());
    }
}
