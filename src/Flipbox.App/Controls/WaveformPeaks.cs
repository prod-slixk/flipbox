using Flipbox.Core.Audio;

namespace Flipbox.App.Controls;

/// <summary>
/// A song's min/max envelope at a fixed number of columns, computed once per song so drawing never touches samples.
/// Column c covers samples [c·N/Columns, (c+1)·N/Columns) of every channel.
/// </summary>
public sealed class WaveformPeaks
{
    public const int DefaultColumns = 4096;

    private WaveformPeaks(float[] min, float[] max, float[] rms, float peak, double durationSec)
    {
        Min = min;
        Max = max;
        Rms = rms;
        Peak = peak;
        DurationSec = durationSec;
    }

    public float[] Min { get; }
    public float[] Max { get; }
    /// <summary>RMS of each column over all channels: shows loud and calm passages that the peaks of a loud
    /// master (flat at full scale) hide.</summary>
    public float[] Rms { get; }
    /// <summary>Largest absolute sample of the song (can exceed 1 for a hot MP3), for scaling the drawing.</summary>
    public float Peak { get; }
    public int Columns => Min.Length;
    public double DurationSec { get; }

    public static WaveformPeaks Compute(AudioClip clip, int columns = DefaultColumns)
    {
        ArgumentNullException.ThrowIfNull(clip);
        long n = clip.Length;
        int cols = (int)Math.Max(1, Math.Min(columns, n));
        var min = new float[cols];
        var max = new float[cols];
        var rms = new float[cols];
        float peak = 0;
        for (int c = 0; c < cols && n > 0; c++)
        {
            int from = (int)(c * n / cols), to = (int)((c + 1) * n / cols);
            float lo = float.MaxValue, hi = float.MinValue;
            double sum = 0;
            foreach (var ch in clip.Channels)
                for (int i = from; i < to; i++)
                {
                    float v = ch[i];
                    if (v < lo) lo = v;
                    if (v > hi) hi = v;
                    sum += v * v;
                }
            if (to <= from) lo = hi = 0;
            (min[c], max[c]) = (lo, hi);
            rms[c] = to > from ? (float)Math.Sqrt(sum / ((to - from) * (double)clip.ChannelCount)) : 0;
            peak = Math.Max(peak, Math.Max(Math.Abs(lo), Math.Abs(hi)));
        }
        return new WaveformPeaks(min, max, rms, peak, clip.DurationSec);
    }
}

/// <summary>The waveform as the window draws it: one rounded bar per slice of the song.</summary>
public static class WaveformBars
{
    /// <summary>
    /// Heights (0 to 1) of <paramref name="count"/> bars across the song, by loudness (RMS), with the loudest bar at 1.
    /// Peaks would not do: a loud master peaks at full scale from start to end, which hides its calm parts.
    /// </summary>
    public static double[] Compute(WaveformPeaks peaks, int count)
    {
        ArgumentNullException.ThrowIfNull(peaks);
        var bars = new double[Math.Max(0, count)];
        int cols = peaks.Columns;
        for (int b = 0; b < bars.Length; b++)
        {
            int from = (int)((long)b * cols / bars.Length), to = Math.Max(from + 1, (int)((long)(b + 1) * cols / bars.Length));
            double sum = 0;
            for (int c = from; c < to; c++) sum += (double)peaks.Rms[c] * peaks.Rms[c];
            bars[b] = Math.Sqrt(sum / (to - from));
        }
        double loudest = bars.DefaultIfEmpty(0).Max();
        if (loudest > 0)
            for (int b = 0; b < bars.Length; b++) bars[b] /= loudest;
        return bars;
    }
}
