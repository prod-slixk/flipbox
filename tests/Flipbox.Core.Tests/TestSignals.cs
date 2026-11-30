using Flipbox.Core.Audio;

namespace Flipbox.Core.Tests;

/// <summary>
/// Deterministic synthetic audio for tests. Depends only on Flipbox.Core and the BCL
/// (it is also compiled as a linked file by the App test project).
/// </summary>
public static class TestSignals
{
    /// <summary>Background noise level: -50 dBFS peak amplitude (uniform noise).</summary>
    private static readonly float NoiseAmp = (float)Math.Pow(10, -50.0 / 20);

    private const double ClickLengthSec = 0.010;
    private const double ClickDecayTauSec = 0.002;
    /// <summary>Raised-cosine attack at the start of each click (real transients are never instantaneous;
    /// it also keeps the log-compressed spectral flux from firing on the first few samples at the frame edge).</summary>
    private const double ClickAttackSec = 0.005;

    public static AudioClip ClickTrack(double bpm, int beatsPerBar, double firstDownbeatSec, double durationSec,
        int sampleRate = 44100, int channels = 2)
    {
        if (channels < 1) throw new ArgumentOutOfRangeException(nameof(channels));
        var rng = new Random(1);
        int n = (int)Math.Round(durationSec * sampleRate);
        var data = new float[channels][];
        for (int c = 0; c < channels; c++)
        {
            var ch = new float[n];
            for (int i = 0; i < n; i++) ch[i] = (float)(rng.NextDouble() * 2 - 1) * NoiseAmp;
            data[c] = ch;
        }

        int attackLen = (int)Math.Round(ClickAttackSec * sampleRate);
        int clickLen = (int)Math.Round(ClickLengthSec * sampleRate);
        var times = ClickTimes(bpm, beatsPerBar, firstDownbeatSec, durationSec);
        for (int b = 0; b < times.Length; b++)
        {
            float amp = b % beatsPerBar == 0 ? 0.9f : 0.35f;
            int start = (int)Math.Round(times[b] * sampleRate);
            for (int c = 0; c < channels; c++)
            {
                var ch = data[c];
                for (int i = 0; i < clickLen && start + i < n; i++)
                {
                    double env = Math.Exp(-i / (ClickDecayTauSec * sampleRate));
                    if (i < attackLen) env *= 0.5 - 0.5 * Math.Cos(Math.PI * i / attackLen);
                    ch[start + i] += amp * (float)((rng.NextDouble() * 2 - 1) * env);
                }
            }
        }
        return new AudioClip(data, sampleRate);
    }

    public static AudioClip Sine(double hz, double amp, double durationSec, int sampleRate = 44100)
    {
        int n = (int)Math.Round(durationSec * sampleRate);
        var left = new float[n];
        for (int i = 0; i < n; i++) left[i] = (float)(amp * Math.Sin(2 * Math.PI * hz * i / sampleRate));
        return new AudioClip(new[] { left, (float[])left.Clone() }, sampleRate);
    }

    /// <summary>Digital silence (exact zeros), stereo.</summary>
    public static AudioClip Silence(double durationSec, int sampleRate = 44100)
    {
        int n = (int)Math.Round(durationSec * sampleRate);
        return new AudioClip(new[] { new float[n], new float[n] }, sampleRate);
    }

    public static AudioClip Concat(params AudioClip[] parts)
    {
        if (parts.Length == 0) throw new ArgumentException("At least one clip is required.", nameof(parts));
        int sr = parts[0].SampleRate, chCount = parts[0].ChannelCount;
        if (parts.Any(p => p.SampleRate != sr || p.ChannelCount != chCount))
            throw new ArgumentException("All clips must share sample rate and channel count.", nameof(parts));
        int total = parts.Sum(p => p.Length);
        var data = new float[chCount][];
        for (int c = 0; c < chCount; c++)
        {
            var ch = new float[total];
            int pos = 0;
            foreach (var p in parts) { p.Channels[c].CopyTo(ch, pos); pos += p.Length; }
            data[c] = ch;
        }
        return new AudioClip(data, sr);
    }

    /// <summary>Every beat time from firstDownbeatSec up to (not past) durationSec.</summary>
    public static double[] ClickTimes(double bpm, int beatsPerBar, double firstDownbeatSec, double durationSec)
    {
        double beat = 60.0 / bpm;
        var list = new List<double>();
        for (int k = 0; ; k++)
        {
            double t = firstDownbeatSec + k * beat;
            if (t >= durationSec) break;
            list.Add(t);
        }
        return list.ToArray();
    }
}
