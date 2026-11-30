using System.Collections.Concurrent;
using Flipbox.Core.Audio;
using SoundTouch;
using SoundTouchEngine = SoundTouch.SoundTouchProcessor;

namespace Flipbox.Core.Export;

/// <summary>
/// Time-stretch (pitch preserved) and pitch shift (tempo preserved) via the managed SoundTouch port.
/// The output is exactly round(N / tempoRatio) samples long and aligned to the input's time 0: a transient at input
/// time t lands at t / tempoRatio. All channels go through one interleaved engine, so they are processed identically.
/// </summary>
public sealed class SoundTouchProcessor : ITimePitchProcessor
{
    private const int ChunkFrames = 8192;

    // WSOLA windows. SoundTouch's automatic choice (sequence 40-90 ms, seek 15-20 ms) moves individual
    // transients by 10-20 ms; these shorter windows keep them within about 3 ms of the stretched grid
    // (measured on click tracks) with bass continuity comparable to the defaults.
    private const int SequenceMs = 30;
    private const int SeekWindowMs = 6;
    private const int OverlapMs = 6;

    /// <summary>Silence fed after the input so the engine's tail, shifted by the latency, is real output.</summary>
    private const double TailPadSec = 0.1;

    private static readonly ConcurrentDictionary<(double Ratio, int Semitones, int SampleRate), int> LagCache = new();

    public AudioClip Process(AudioClip input, double tempoRatio, int semitones)
    {
        if (!(tempoRatio > 0) || double.IsInfinity(tempoRatio))
            throw new ArgumentOutOfRangeException(nameof(tempoRatio), "Tempo ratio must be positive and finite.");
        int sr = input.SampleRate;
        int outLen = (int)Math.Round(input.Length / tempoRatio);
        if (tempoRatio == 1 && semitones == 0)
            return new AudioClip(input.Channels.Select(c => (float[])c.Clone()).ToArray(), sr);

        int lag = LagCache.GetOrAdd((tempoRatio, semitones, sr), k => MeasureLag(k.Ratio, k.Semitones, k.SampleRate));
        var raw = Run(input.Channels, sr, tempoRatio, semitones, (int)Math.Round(TailPadSec * sr) + Math.Max(0, lag));

        var data = new float[input.ChannelCount][];
        for (int c = 0; c < data.Length; c++)
        {
            var o = new float[outLen];
            int from = Math.Max(0, -lag), to = Math.Min(outLen, raw[c].Length - lag);
            if (to > from) Array.Copy(raw[c], from + lag, o, from, to - from);
            data[c] = o;
        }
        return new AudioClip(data, sr);
    }

    /// <summary>Feeds the channels (then <paramref name="tailPad"/> zeros) through one engine, flushes, and returns
    /// everything it emitted, planar.</summary>
    private static float[][] Run(float[][] channels, int sampleRate, double tempoRatio, int semitones, int tailPad)
    {
        int chs = channels.Length, n = channels[0].Length, total = n + tailPad;
        var st = new SoundTouchEngine
        {
            SampleRate = sampleRate,
            Channels = chs,
            Tempo = tempoRatio,
            PitchSemiTones = semitones,
        };
        st.SetSetting(SettingId.SequenceDurationMs, SequenceMs);
        st.SetSetting(SettingId.SeekWindowDurationMs, SeekWindowMs);
        st.SetSetting(SettingId.OverlapDurationMs, OverlapMs);

        int capacity = (int)(total / tempoRatio) + 4 * ChunkFrames;
        var output = new float[chs][];
        for (int c = 0; c < chs; c++) output[c] = new float[capacity];
        int written = 0;
        var inBuf = new float[ChunkFrames * chs];
        var outBuf = new float[ChunkFrames * chs];

        void Drain()
        {
            int got;
            while ((got = st.ReceiveSamples(outBuf, ChunkFrames)) > 0)
            {
                if (written + got > output[0].Length)
                    for (int c = 0; c < chs; c++) Array.Resize(ref output[c], Math.Max(written + got, output[c].Length * 2));
                for (int i = 0; i < got; i++)
                    for (int c = 0; c < chs; c++) output[c][written + i] = outBuf[i * chs + c];
                written += got;
            }
        }

        for (int pos = 0; pos < total; pos += ChunkFrames)
        {
            int len = Math.Min(ChunkFrames, total - pos);
            for (int i = 0; i < len; i++)
                for (int c = 0; c < chs; c++)
                    inBuf[i * chs + c] = pos + i < n ? channels[c][pos + i] : 0f;
            st.PutSamples(inBuf.AsSpan(0, len * chs), len);
            Drain();
        }
        st.Flush();
        Drain();

        for (int c = 0; c < chs; c++) Array.Resize(ref output[c], written);
        return output;
    }

    // --- Latency calibration -------------------------------------------------------------------------------

    private const double CalibrationSec = 8;
    private const double SearchSec = 0.03;

    /// <summary>
    /// SoundTouch's net offset (output samples, positive = output late) for these settings: a click train is
    /// processed with the engine exactly as <see cref="Process"/> runs it, and the median, over clicks, of
    /// (output envelope peak - t / ratio) - (input envelope peak - t) is taken. Subtracting the input's own peak
    /// offset cancels the click shape, leaving only the processing delay.
    /// </summary>
    private static int MeasureLag(double ratio, int semitones, int sr)
    {
        var (clip, clicks) = CalibrationClicks(sr);
        var output = Run(new[] { clip }, sr, ratio, semitones, (int)Math.Round(TailPadSec * sr))[0];
        var inEnv = Envelope(clip, sr);
        var outEnv = Envelope(output, sr);
        int search = (int)Math.Round(SearchSec * sr);
        var lags = new List<int>();
        foreach (int t in clicks)
        {
            int expected = (int)Math.Round(t / ratio);
            int inPeak = ArgMax(inEnv, t - search, t + search);
            int outPeak = ArgMax(outEnv, expected - search, expected + search);
            lags.Add(outPeak - expected - (inPeak - t));
        }
        lags.Sort();
        return lags[lags.Count / 2];
    }

    /// <summary>Deterministic decaying noise bursts (1-5 ms attack) 200-320 ms apart over a -60 dBFS noise floor.
    /// The irregular spacing samples every phase of the WSOLA sequence grid; the first and last second carry no
    /// clicks so the engine's start and flush stay out of the measurement.</summary>
    private static (float[] Clip, List<int> Clicks) CalibrationClicks(int sr)
    {
        var rng = new Random(11);
        var x = new float[(int)Math.Round(CalibrationSec * sr)];
        for (int i = 0; i < x.Length; i++) x[i] = (float)((rng.NextDouble() * 2 - 1) * 0.001);
        int len = (int)Math.Round(0.010 * sr);
        double tau = 0.002 * sr;
        var clicks = new List<int>();
        for (double t = 1.0; t <= CalibrationSec - 1.0; t += 0.2 + 0.12 * rng.NextDouble())
        {
            int s = (int)Math.Round(t * sr), attack = (int)Math.Round((0.001 + 0.004 * rng.NextDouble()) * sr);
            clicks.Add(s);
            for (int i = 0; i < len; i++)
            {
                double env = Math.Exp(-i / tau) * (i < attack ? 0.5 - 0.5 * Math.Cos(Math.PI * i / attack) : 1);
                x[s + i] += (float)((rng.NextDouble() * 2 - 1) * 0.8 * env);
            }
        }
        return (x, clicks);
    }

    /// <summary>|x| smoothed by a centred 1 ms moving average.</summary>
    private static double[] Envelope(float[] x, int sr)
    {
        int half = Math.Max(1, sr / 2000);
        var prefix = new double[x.Length + 1];
        for (int i = 0; i < x.Length; i++) prefix[i + 1] = prefix[i] + Math.Abs(x[i]);
        var env = new double[x.Length];
        for (int i = 0; i < x.Length; i++)
        {
            int a = Math.Max(0, i - half), b = Math.Min(x.Length, i + half + 1);
            env[i] = (prefix[b] - prefix[a]) / (b - a);
        }
        return env;
    }

    private static int ArgMax(double[] v, int from, int to)
    {
        from = Math.Max(0, from);
        to = Math.Min(v.Length - 1, to);
        int best = from;
        for (int i = from + 1; i <= to; i++)
            if (v[i] > v[best]) best = i;
        return best;
    }
}
