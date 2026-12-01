using Flipbox.Core.Dsp;

namespace Flipbox.Core.Analysis;

/// <summary>Spectral-flux onset envelope (port of the prototype's onsetEnvelope).</summary>
public sealed class OnsetEnvelope
{
    public const int FrameSize = 2048;
    public const int Hop = 256;

    private OnsetEnvelope(float[] values, int sampleRate)
    {
        Values = values;
        FramesPerSecond = (double)sampleRate / Hop;
        FrameCenterSec = (FrameSize / 2.0) / sampleRate;
    }

    public float[] Values { get; }
    public double FramesPerSecond { get; }
    public double FrameCenterSec { get; }

    public double SecToFrame(double sec) => (sec - FrameCenterSec) * FramesPerSecond;
    public double FrameToSec(double frame) => frame / FramesPerSecond + FrameCenterSec;

    /// <summary>Linear interpolation; 0 outside the envelope.</summary>
    public float Interp(double frame)
    {
        int i = (int)Math.Floor(frame);
        if (i < 0 || i + 1 >= Values.Length) return 0f;
        double f = frame - i;
        return (float)(Values[i] * (1 - f) + Values[i + 1] * f);
    }

    private static readonly float[] Window = HannWindow(FrameSize);

    internal static float[] HannWindow(int size)
    {
        var win = new float[size];
        for (int i = 0; i < size; i++) win[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / size));
        return win;
    }

    /// <summary>Frames per parallel chunk; each chunk re-derives its first frame's predecessor, so results don't depend on the split.</summary>
    private const int ChunkFrames = 512;

    public static OnsetEnvelope Compute(float[] mono, int sampleRate) => Compute(mono, sampleRate, ChunkFrames);

    /// <summary>
    /// <paramref name="chunkFrames"/> frames per parallel chunk (int.MaxValue = one serial pass). Every chunk
    /// recomputes the frame before its first one to seed the flux difference, so the values are bit-identical
    /// for any chunk size.
    /// </summary>
    internal static OnsetEnvelope Compute(float[] mono, int sampleRate, int chunkFrames)
    {
        int frames = Math.Max(0, (mono.Length - FrameSize) / Hop);
        var env = new float[frames];
        int maxBin = (int)Math.Floor(8000 / ((double)sampleRate / FrameSize));
        maxBin = Math.Min(maxBin, FrameSize / 2);

        int chunks = frames == 0 ? 0 : (int)((frames + (long)chunkFrames - 1) / chunkFrames);
        Parallel.For(0, chunks, c =>
        {
            int first = (int)Math.Min(frames, (long)c * chunkFrames), last = (int)Math.Min(frames, first + (long)chunkFrames);
            var prev = new float[FrameSize / 2];
            var re = new float[FrameSize];
            var im = new float[FrameSize];
            if (first > 0) LogMagnitudes(mono, first - 1, maxBin, re, im, prev);
            var mag = new float[FrameSize / 2];
            for (int f = first; f < last; f++)
            {
                LogMagnitudes(mono, f, maxBin, re, im, mag);
                double flux = 0;
                for (int k = 1; k < maxBin; k++)
                {
                    float d = mag[k] - prev[k];
                    if (d > 0) flux += d;
                }
                (prev, mag) = (mag, prev);
                env[f] = (float)flux;
            }
        });

        // Subtract the centred local mean (+-0.5 s) and half-wave rectify. Unlike the prototype
        // (which leaves the last half-second at zero), the window is clipped at both ends, so
        // onsets near the end of the clip are kept.
        int w = (int)Math.Round(((double)sampleRate / Hop) * 0.5);
        var prefix = new double[frames + 1];
        for (int i = 0; i < frames; i++) prefix[i + 1] = prefix[i] + env[i];
        var result = new float[frames];
        for (int c = 0; c < frames; c++)
        {
            int lo = Math.Max(0, c - w), hi = Math.Min(frames - 1, c + w);
            double mean = (prefix[hi + 1] - prefix[lo]) / (hi - lo + 1);
            result[c] = (float)Math.Max(0, env[c] - mean);
        }
        return new OnsetEnvelope(result, sampleRate);
    }

    /// <summary>log(1 + 1000|X_k|) of frame <paramref name="frame"/> into <paramref name="mag"/>[1..maxBin).</summary>
    private static void LogMagnitudes(float[] mono, int frame, int maxBin, float[] re, float[] im, float[] mag)
    {
        int o = frame * Hop;
        for (int i = 0; i < FrameSize; i++) re[i] = mono[o + i] * Window[i];
        Fft.RealForward(re, im);
        for (int k = 1; k < maxBin; k++)
            mag[k] = (float)Math.Log(1 + 1000 * Math.Sqrt((double)re[k] * re[k] + (double)im[k] * im[k]));
    }
}
