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

    public static OnsetEnvelope Compute(float[] mono, int sampleRate)
    {
        var win = new float[FrameSize];
        for (int i = 0; i < FrameSize; i++) win[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / FrameSize));

        int frames = Math.Max(0, (mono.Length - FrameSize) / Hop);
        var env = new float[frames];
        var prev = new float[FrameSize / 2];
        var re = new float[FrameSize];
        var im = new float[FrameSize];
        int maxBin = (int)Math.Floor(8000 / ((double)sampleRate / FrameSize));
        maxBin = Math.Min(maxBin, FrameSize / 2);

        for (int f = 0; f < frames; f++)
        {
            int o = f * Hop;
            for (int i = 0; i < FrameSize; i++) { re[i] = mono[o + i] * win[i]; im[i] = 0; }
            Fft.Transform(re, im);
            double flux = 0;
            for (int k = 1; k < maxBin; k++)
            {
                float m = (float)Math.Log(1 + 1000 * Math.Sqrt((double)re[k] * re[k] + (double)im[k] * im[k]));
                float d = m - prev[k];
                if (d > 0) flux += d;
                prev[k] = m;
            }
            env[f] = (float)flux;
        }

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
}
