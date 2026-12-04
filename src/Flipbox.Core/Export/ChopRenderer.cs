using Flipbox.Core.Analysis;
using Flipbox.Core.Audio;

namespace Flipbox.Core.Export;

public enum ChopMode { Beat, Bar, Transient }

/// <summary>Slices a rendered loop (its <see cref="RenderedLoop.Raw"/>, before seam crossfade and gain) into one-shot chops.</summary>
public static class ChopRenderer
{
    private const double FadeInSec = 0.002;
    private const double FadeOutSec = 0.005;
    private const double MinChopSec = 0.010;
    private const double MinOnsetGapSec = 0.060;
    private const double ZeroCrossSearchSec = 0.002;
    private const double ThresholdStdFactor = 1.5;
    private const double LocalWindowSec = 0.5;
    private const double RefineBackSec = 0.010;
    private const double RefineForwardSec = 0.030;
    private const double RefineRatio = 2.0;
    private const double RefineFloorFraction = 0.02;
    private const double PreRollSec = 0.001;

    public static IReadOnlyList<AudioClip> Render(RenderedLoop loop, int beatsPerBar, ChopMode mode)
    {
        var raw = loop.Raw.ToStereo();
        int sr = raw.SampleRate;
        int n = raw.Length;

        // Beat and bar cuts stay on the song's own beats, at most one per song beat (bar): with a snapped clean tempo
        // the loop can run a few ms past its last song beat, and the last chop absorbs that instead of a sliver chop.
        int songBars = (loop.SongBeats + Math.Max(1, beatsPerBar) - 1) / Math.Max(1, beatsPerBar);
        var cuts = mode switch
        {
            ChopMode.Beat => GridCuts(loop.OutputBeatSec, sr, n, loop.SongBeats),
            ChopMode.Bar => GridCuts(loop.OutputBeatSec * beatsPerBar, sr, n, songBars),
            _ => TransientCuts(raw, sr),
        };

        return Assemble(raw, cuts);
    }

    /// <summary>Slices <paramref name="raw"/> at <paramref name="cuts"/>, drops a final chop under 10 ms, fades, and applies one shared gain.</summary>
    internal static IReadOnlyList<AudioClip> Assemble(AudioClip raw, IReadOnlyList<int> cuts)
    {
        int sr = raw.SampleRate, n = raw.Length;
        int minLen = (int)Math.Ceiling(MinChopSec * sr);
        var chops = new List<AudioClip>();
        for (int i = 0; i < cuts.Count; i++)
        {
            int start = cuts[i];
            int end = i + 1 < cuts.Count ? cuts[i + 1] : n;
            int len = end - start;
            if (len <= 0) continue;
            if (len < minLen && i == cuts.Count - 1) continue;
            chops.Add(ApplyFades(raw.Slice(start, len)));
        }

        double gain = Gain.PeakNormalize(chops.ToArray());
        if (gain < 1)
            foreach (var chop in chops)
                foreach (var ch in chop.Channels)
                    for (int i = 0; i < ch.Length; i++) ch[i] = (float)(ch[i] * gain);
        return chops;
    }

    /// <summary>Cuts every <paramref name="stepSec"/> from 0, at most <paramref name="maxCuts"/>, all before <paramref name="n"/>.</summary>
    private static List<int> GridCuts(double stepSec, int sr, int n, int maxCuts)
    {
        var cuts = new List<int>();
        if (stepSec <= 0) return cuts;
        for (int k = 0; k < maxCuts; k++)
        {
            int pos = (int)Math.Round(k * stepSec * sr);
            if (pos >= n) break;
            cuts.Add(pos);
        }
        return cuts;
    }

    private static List<int> TransientCuts(AudioClip raw, int sr)
    {
        var mono = raw.MixToMono();
        var env = OnsetEnvelope.Compute(mono, sr);
        var v = env.Values;
        var cuts = new List<int> { 0 }; // the first chop always starts at the beginning of Raw
        if (v.Length < 3) return cuts;

        int w = (int)Math.Round(LocalWindowSec * env.FramesPerSecond);
        var sum = new double[v.Length + 1];
        var sumSq = new double[v.Length + 1];
        // Frame 0 is compared against a zero spectrum, so it is an outlier: excluded from statistics and peak search.
        for (int i = 1; i < v.Length; i++) { sum[i + 1] = sum[i] + v[i]; sumSq[i + 1] = sumSq[i] + (double)v[i] * v[i]; }

        // Peaks above local mean + 1.5 std, at least 60 ms apart (the stronger of two close peaks wins).
        int minGap = (int)Math.Ceiling(MinOnsetGapSec * env.FramesPerSecond);
        var peaks = new List<int>();
        for (int f = 1; f < v.Length - 1; f++)
        {
            if (v[f] <= 0 || v[f] < v[f - 1] || v[f] <= v[f + 1]) continue;
            int lo = Math.Max(1, f - w), hi = Math.Min(v.Length - 1, f + w);
            int cnt = hi - lo + 1;
            double mean = (sum[hi + 1] - sum[lo]) / cnt;
            double var = Math.Max(0, (sumSq[hi + 1] - sumSq[lo]) / cnt - mean * mean);
            if (v[f] <= mean + ThresholdStdFactor * Math.Sqrt(var)) continue;
            if (peaks.Count > 0 && f - peaks[^1] < minGap)
            {
                if (v[f] > v[peaks[^1]]) peaks[^1] = f;
                continue;
            }
            peaks.Add(f);
        }

        int minFirst = (int)Math.Ceiling(MinChopSec * sr); // a hit within 10 ms of the start replaces the explicit 0 cut
        var absPrefix = new double[mono.Length + 1];
        for (int i = 0; i < mono.Length; i++) absPrefix[i + 1] = absPrefix[i] + Math.Abs(mono[i]);
        int searchBack = (int)Math.Round(ZeroCrossSearchSec * sr);
        foreach (int f in peaks)
        {
            double sub = ParabolicOffset(v[f - 1], v[f], v[f + 1]);
            double sec = env.FrameToSec(f + sub) + GridAnalyzer.OnsetBiasSec;
            int onset = Math.Clamp((int)Math.Round(sec * sr), 0, mono.Length - 1);
            onset = Math.Max(0, RefineOnset(mono, absPrefix, onset, sr) - (int)Math.Round(PreRollSec * sr));
            int cut = onset;
            for (int j = onset; j >= Math.Max(0, onset - searchBack); j--)
            {
                bool crossing = Math.Abs(mono[j]) < 1e-4f
                    || (j > 0 && (mono[j - 1] < 0) != (mono[j] < 0) && mono[j - 1] != 0);
                if (crossing) { cut = j; break; }
            }
            if (cuts.Count == 1 && cuts[0] == 0 && cut < minFirst) { if (cut > 0) cuts[0] = cut; }
            else if (cut > cuts[^1]) cuts.Add(cut);
        }
        return cuts;
    }

    /// <summary>
    /// The flux peak is quantised to the 256-sample hop. Snap the estimate to the first sample in [-10 ms, +30 ms]
    /// where the mean |x| of the next 1 ms exceeds twice that of the preceding 4 ms (plus a small share of the window
    /// peak, so silence before an onset still triggers). Relative to the pre-onset floor, so a sustained bed or the
    /// previous hit's tail does not trigger it early. Falls back to the estimate.
    /// </summary>
    private static int RefineOnset(float[] mono, double[] prefix, int estimate, int sr)
    {
        int back = (int)Math.Round(RefineBackSec * sr), fwd = (int)Math.Round(RefineForwardSec * sr);
        int lo = Math.Max(0, estimate - back), hi = Math.Min(mono.Length - 1, estimate + fwd);
        int after = Math.Max(1, (int)Math.Round(0.001 * sr)), before = Math.Max(1, (int)Math.Round(0.004 * sr));
        double Mean(int a, int b) { a = Math.Max(0, a); b = Math.Min(mono.Length, b); return b > a ? (prefix[b] - prefix[a]) / (b - a) : 0; }
        double peak = 0;
        for (int i = lo; i <= hi; i++) peak = Math.Max(peak, Math.Abs(mono[i]));
        if (peak <= 0) return estimate;
        double eps = RefineFloorFraction * peak;
        for (int i = lo; i <= hi; i++)
            if (Mean(i, i + after) > RefineRatio * Mean(i - before, i) + eps) return i;
        return estimate;
    }

    private static double ParabolicOffset(float a, float b, float c)
    {
        double d = a - 2.0 * b + c;
        return d >= 0 ? 0 : Math.Clamp(0.5 * (a - c) / d, -0.5, 0.5);
    }

    /// <summary>2 ms linear fade-in (first sample 0), 5 ms linear fade-out (last sample 0); both scaled down for chops under 7 ms.</summary>
    private static AudioClip ApplyFades(AudioClip chop)
    {
        int sr = chop.SampleRate, len = chop.Length;
        double fin = FadeInSec * sr, fout = FadeOutSec * sr;
        double total = fin + fout;
        if (len < total) { double s = len / total; fin *= s; fout *= s; }
        int nIn = (int)Math.Floor(fin), nOut = (int)Math.Floor(fout);
        foreach (var ch in chop.Channels)
        {
            for (int i = 0; i < nIn; i++) ch[i] *= (float)i / nIn;
            for (int i = 0; i < nOut; i++) ch[len - nOut + i] *= (float)(nOut - 1 - i) / nOut;
            ch[0] = 0f;
            ch[len - 1] = 0f;
        }
        return chop;
    }
}
