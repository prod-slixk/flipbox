namespace Flipbox.Core.Analysis;

/// <summary>Detected meter and downbeat position.</summary>
/// <param name="BeatsPerBar">3 or 4.</param>
/// <param name="DownbeatBeat">0-based beat, counted from the beatPhaseFrame passed to <see cref="MeterDetector.Detect"/>, of the strongest group (the downbeat).</param>
/// <param name="Ratio">Strongest group sum / mean of the other groups' sums.</param>
public readonly record struct MeterResult(int BeatsPerBar, int DownbeatBeat, double Ratio);

/// <summary>Meter by grouping beat-grid envelope strength into 3 vs 4 positions (port of the prototype's grp).</summary>
public static class MeterDetector
{
    /// <summary>Below this ratio neither grouping shows a clear downbeat and 4/4 is assumed.</summary>
    public const double MinRatio = 1.15;

    public static MeterResult Detect(OnsetEnvelope env, double bpm, double beatPhaseFrame, int startFrame, int endFrame)
    {
        double period = env.FramesPerSecond * 60 / bpm;
        endFrame = Math.Min(endFrame, env.Values.Length);
        var g3 = new double[3];
        var g4 = new double[4];
        long k = (long)Math.Ceiling((startFrame - beatPhaseFrame) / period);
        for (double t = beatPhaseFrame + k * period; t < endFrame - 1; k++, t = beatPhaseFrame + k * period)
        {
            double v = Strength(env, t);
            g3[Mod(k, 3)] += v;
            g4[Mod(k, 4)] += v;
        }
        var r3 = Group(g3);
        var r4 = Group(g4);
        if (r3.Ratio < MinRatio && r4.Ratio < MinRatio) return new MeterResult(4, r4.Index, r4.Ratio);
        return r3.Ratio > r4.Ratio ? new MeterResult(3, r3.Index, r3.Ratio) : new MeterResult(4, r4.Index, r4.Ratio);
    }

    /// <summary>
    /// Peak envelope within +-<see cref="ToleranceFrames"/> of the beat. Flux peaks are only 1-2 frames wide
    /// and loud and soft onsets do not peak at exactly the same sub-frame offset, so sampling the single point
    /// made the ratio swing by ~0.2 with sub-millisecond phase changes.
    /// </summary>
    private static double Strength(OnsetEnvelope env, double t)
    {
        double v = env.Interp(t);
        var a = env.Values;
        for (int i = (int)Math.Ceiling(t - ToleranceFrames); i <= t + ToleranceFrames; i++)
            if (i >= 0 && i < a.Length && a[i] > v) v = a[i];
        return v;
    }

    private const double ToleranceFrames = 1;

    private static int Mod(long k, int m) => (int)(((k % m) + m) % m);

    private static (int Index, double Ratio) Group(double[] sums)
    {
        int best = 0;
        for (int i = 1; i < sums.Length; i++) if (sums[i] > sums[best]) best = i;
        double others = (sums.Sum() - sums[best]) / (sums.Length - 1);
        if (sums[best] <= 0) return (best, 0);
        return (best, others > 0 ? sums[best] / others : double.PositiveInfinity);
    }
}
