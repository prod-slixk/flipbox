namespace Flipbox.Core.Analysis;

public readonly record struct TempoCandidate(double Bpm, double Score, double WeightedScore);

/// <summary>Tempo estimation: autocorrelation for the candidates, then a beat-grid fit.</summary>
public static class TempoEstimator
{
    private const int PhaseSteps = 48;

    /// <summary>Integer-lag autocorrelation over 50-220 BPM with a log-gaussian prior around 120 BPM.</summary>
    public static IReadOnlyList<TempoCandidate> Coarse(OnsetEnvelope env, int startFrame, int endFrame)
    {
        double fps = env.FramesPerSecond;
        var v = env.Values;
        endFrame = Math.Min(endFrame, v.Length);
        int minLag = (int)Math.Floor(fps * 60 / 220), maxLag = (int)Math.Ceiling(fps * 60 / 50);
        var list = new List<TempoCandidate>();
        for (int lag = Math.Max(1, minLag); lag <= maxLag; lag++)
        {
            int n = endFrame - startFrame - lag;
            if (n <= 0) break;
            double s = 0;
            for (int i = startFrame; i + lag < endFrame; i++) s += (double)v[i] * v[i + lag];
            s /= n;
            double bpm = fps * 60 / lag;
            double l2 = Math.Log2(bpm / 120);
            list.Add(new TempoCandidate(bpm, s, s * Math.Exp(-0.5 * l2 * l2)));
        }
        return list;
    }

    /// <summary>Mean envelope value at phase + k*period within [startFrame, endFrame); a phase before startFrame is advanced to the first beat inside the window.</summary>
    public static double GridScore(OnsetEnvelope env, double bpm, double phaseFrame, int startFrame, int endFrame)
    {
        double period = env.FramesPerSecond * 60 / bpm;
        if (phaseFrame < startFrame) phaseFrame += Math.Ceiling((startFrame - phaseFrame) / period) * period;
        return Grid(env, period, phaseFrame, Math.Min(endFrame, env.Values.Length));
    }

    private static double Grid(OnsetEnvelope env, double period, double phase, int end)
    {
        double s = 0; int n = 0;
        for (double t = phase; t < end - 1; t += period) { s += env.Interp(t); n++; }
        return n == 0 ? 0 : s / n;
    }

    /// <summary>Best (bpm, phase) over bpm in [center-halfRange, center+halfRange]; PhaseFrame is a beat position in frames.</summary>
    public static (double Bpm, double PhaseFrame, double Score) Refine(
        OnsetEnvelope env, double centerBpm, double halfRange, double step, int startFrame, int endFrame)
    {
        endFrame = Math.Min(endFrame, env.Values.Length);
        double best = -1, bestBpm = centerBpm, bestPh = startFrame;
        int steps = (int)Math.Round(2 * halfRange / step);
        for (int i = 0; i <= steps; i++)
        {
            double bpm = centerBpm - halfRange + i * step;
            double period = env.FramesPerSecond * 60 / bpm;
            for (int p = 0; p < PhaseSteps; p++)
            {
                double ph = startFrame + period * p / PhaseSteps;
                double s = Grid(env, period, ph, endFrame);
                if (s > best) { best = s; bestBpm = bpm; bestPh = ph; }
            }
        }
        return (bestBpm, bestPh, best);
    }

    /// <summary>Refines +-3 BPM (0.01 steps) around the single best weighted-score candidate only.</summary>
    public static double Estimate(OnsetEnvelope env, int startFrame, int endFrame)
    {
        var cands = Coarse(env, startFrame, endFrame);
        if (cands.Count == 0) return 0;
        var top = cands.MaxBy(c => c.WeightedScore);
        return Refine(env, top.Bpm, 3, 0.01, startFrame, endFrame).Bpm;
    }
}
