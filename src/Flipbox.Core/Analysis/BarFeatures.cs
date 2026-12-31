using Flipbox.Core.Dsp;

namespace Flipbox.Core.Analysis;

/// <summary>Musical description of one bar. <see cref="Chroma"/> index 0 is C, L2-normalised (all zero if silent).</summary>
public sealed record BarFeature(int Bar, double RmsDb, double OnsetDensity, double PeakToMean, double CentroidHz,
    double[] Chroma, double[] BandsLog);

/// <summary>Measures loudness, onsets, brightness, chroma and band energies for each bar.</summary>
public static class BarFeatureExtractor
{
    private const int FrameSize = 8192;
    private const int BandCount = 24;
    private const double BandLoHz = 40, BandHiHz = 16000;
    private const double ChromaLoHz = 55, ChromaHiHz = 2000;

    private static readonly float[] Window = OnsetEnvelope.HannWindow(FrameSize);

    /// <summary>Bars are independent, so they are computed in parallel (each with its own FFT buffers).</summary>
    public static IReadOnlyList<BarFeature> Extract(float[] mono, int sampleRate, OnsetEnvelope env, BeatGrid grid, int barCount) =>
        Extract(mono, sampleRate, env, grid, barCount, parallel: true);

    internal static IReadOnlyList<BarFeature> Extract(float[] mono, int sampleRate, OnsetEnvelope env, BeatGrid grid,
        int barCount, bool parallel)
    {
        var result = new BarFeature[Math.Max(0, barCount)];
        Parallel.For(0, result.Length, new ParallelOptions { MaxDegreeOfParallelism = parallel ? -1 : 1 },
            () => (Re: new float[FrameSize], Im: new float[FrameSize]),
            (i, _, buf) =>
            {
                result[i] = ExtractBar(mono, sampleRate, env, grid, i + 1, Window, buf.Re, buf.Im);
                return buf;
            },
            _ => { });
        return result;
    }

    private static BarFeature ExtractBar(float[] mono, int sr, OnsetEnvelope env, BeatGrid grid, int bar,
        float[] win, float[] re, float[] im)
    {
        double t0 = grid.BarStartSec(bar), t1 = grid.BarStartSec(bar + 1);
        int s0 = Math.Clamp((int)Math.Floor(t0 * sr), 0, mono.Length);
        int s1 = Math.Clamp((int)Math.Floor(t1 * sr), s0, mono.Length);

        // RMS in dB (the floor keeps silence finite).
        double energy = 0;
        for (int i = s0; i < s1; i++) energy += (double)mono[i] * mono[i];
        double barSamples = Math.Max(1.0, (t1 - t0) * sr);
        double rmsDb = 10 * Math.Log10(energy / barSamples + 1e-12);

        // Envelope statistics. The envelope peaks OnsetBiasSec before the audible hit, so shift the window
        // back so the bar's own downbeat counts in this bar.
        int f0 = Math.Clamp((int)Math.Floor(env.SecToFrame(t0 - GridAnalyzer.OnsetBiasSec)), 0, env.Values.Length);
        int f1 = Math.Clamp((int)Math.Floor(env.SecToFrame(t1 - GridAnalyzer.OnsetBiasSec)), f0, env.Values.Length);
        double sum = 0, max = 0;
        for (int f = f0; f < f1; f++) { sum += env.Values[f]; if (env.Values[f] > max) max = env.Values[f]; }
        int nf = f1 - f0;
        double onsetDensity = nf > 0 ? sum / nf : 0;
        double peakToMean = nf > 0 && sum > 0 ? max / onsetDensity : 1;

        var chroma = new double[12];
        var bands = new double[BandCount];
        double num = 0, den = 0;
        int frames = 0;
        double binHz = (double)sr / FrameSize;
        for (int s = s0; s + FrameSize <= s1; s += FrameSize / 2)
        {
            for (int i = 0; i < FrameSize; i++) re[i] = mono[s + i] * win[i];
            Fft.RealForward(re, im);
            for (int k = 1; k < FrameSize / 2; k++)
            {
                double f = k * binHz, m = Math.Sqrt((double)re[k] * re[k] + (double)im[k] * im[k]);
                if (f > ChromaLoHz && f < ChromaHiHz)
                {
                    int pc = ((int)Math.Round(12 * Math.Log2(f / 440)) + 9) % 12;
                    chroma[(pc + 12) % 12] += m;
                }
                if (f > BandLoHz && f < BandHiHz)
                {
                    int b = Math.Min(BandCount - 1, (int)Math.Floor(BandCount * Math.Log(f / BandLoHz) / Math.Log(BandHiHz / BandLoHz)));
                    bands[b] += m * m;
                    num += f * m; den += m;
                }
            }
            frames++;
        }

        double norm = Math.Sqrt(chroma.Sum(v => v * v));
        if (norm > 0) for (int i = 0; i < 12; i++) chroma[i] /= norm;
        var bandsLog = new double[BandCount];
        for (int i = 0; i < BandCount; i++) bandsLog[i] = Math.Log10((frames > 0 ? bands[i] / frames : 0) + 1e-9);

        return new BarFeature(bar, rmsDb, onsetDensity, peakToMean, den > 0 ? num / den : 0, chroma, bandsLog);
    }
}
