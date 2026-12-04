using Flipbox.Core.Export;
using NAudio.Wave;

namespace Flipbox.App.Services;

/// <summary>Plays a rendered loop on repeat (the view model talks to this, so tests can stand in a fake).</summary>
public interface ILoopPlayer : IDisposable
{
    /// <summary>Stops whatever is playing and starts <paramref name="loop"/> on repeat, with a click on every beat
    /// at <paramref name="clickBpm"/> (4/4) when <paramref name="click"/> is set.</summary>
    void Play(RenderedLoop loop, double clickBpm, bool click);

    /// <summary>Stops playback and closes the audio device. Safe to call when nothing plays.</summary>
    void Stop();
}

/// <summary>
/// Loop preview through the default audio device (NAudio <see cref="WaveOutEvent"/>). The loop and its optional
/// metronome are mixed once into one buffer whose length is the loop's, so the wrap is sample-exact: the seam is
/// whatever the rendered loop's crossfade made it. The device is opened per <see cref="Play"/> and closed by
/// <see cref="Stop"/> and <see cref="Dispose"/>, so nothing stays open while the preview is off.
/// </summary>
public sealed class PreviewPlayer : ILoopPlayer
{
    /// <summary>Metronome level: -12 dB, low enough that the music stays in front.</summary>
    public const float ClickGain = 0.25f;
    public const double ClickSec = 0.020;
    public const double DownbeatHz = 1500, BeatHz = 1000;
    /// <summary>Raised-cosine fade at each end of a click so the click itself doesn't pop.</summary>
    private const double ClickFadeSec = 0.002;

    private readonly object _lock = new();
    private WaveOutEvent? _out;
    private bool _disposed;

    public void Play(RenderedLoop loop, double clickBpm, bool click)
    {
        ArgumentNullException.ThrowIfNull(loop);
        var provider = new LoopProvider(BuildMix(loop, clickBpm, click), loop.Audio.SampleRate);
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            StopLocked();
            var output = new WaveOutEvent { DesiredLatency = 150 };
            try
            {
                output.Init(provider, convertTo16Bit: true);
                output.Play();
            }
            catch
            {
                output.Dispose();
                throw;
            }
            _out = output;
        }
    }

    public void Stop()
    {
        lock (_lock) StopLocked();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            StopLocked();
            _disposed = true;
        }
    }

    private void StopLocked()
    {
        var output = _out;
        _out = null;
        if (output is null) return;
        output.Stop();
        output.Dispose();
    }

    /// <summary>
    /// The loop interleaved as stereo, with (when <paramref name="click"/>) a <see cref="ClickSec"/> sine on every
    /// beat at <paramref name="clickBpm"/>: <see cref="DownbeatHz"/> on each 4/4 bar's first beat, <see cref="BeatHz"/>
    /// on the others, at <see cref="ClickGain"/>. With the click the music is scaled by 1 / (1 + ClickGain), so a
    /// click on a peak at the loop's -1 dBFS ceiling still can't clip. Beats past the loop end are left out.
    /// </summary>
    public static float[] BuildMix(RenderedLoop loop, double clickBpm, bool click)
    {
        ArgumentNullException.ThrowIfNull(loop);
        var stereo = loop.Audio.ToStereo();
        int n = stereo.Length, sr = stereo.SampleRate;
        var mix = new float[2 * n];
        float music = click ? 1f / (1f + ClickGain) : 1f;
        for (int c = 0; c < 2; c++)
        {
            var ch = stereo.Channels[c];
            for (int i = 0; i < n; i++) mix[2 * i + c] = ch[i] * music;
        }
        if (!click || !(clickBpm > 0)) return mix;

        int len = (int)Math.Round(ClickSec * sr), fade = Math.Max(1, (int)Math.Round(ClickFadeSec * sr));
        double beatSec = 60.0 / clickBpm;
        for (int beat = 0; ; beat++)
        {
            int start = (int)Math.Round(beat * beatSec * sr);
            if (start >= n) break;
            double hz = beat % 4 == 0 ? DownbeatHz : BeatHz;
            for (int i = 0; i < len && start + i < n; i++)
            {
                double env = i < fade ? 0.5 - 0.5 * Math.Cos(Math.PI * i / fade)
                    : i >= len - fade ? 0.5 - 0.5 * Math.Cos(Math.PI * (len - i) / fade) : 1;
                float s = (float)(ClickGain * env * Math.Sin(2 * Math.PI * hz * i / sr));
                mix[2 * (start + i)] += s;
                mix[2 * (start + i) + 1] += s;
            }
        }
        return mix;
    }

    /// <summary>Endless reads over one interleaved stereo buffer, wrapping to its start.</summary>
    private sealed class LoopProvider(float[] interleaved, int sampleRate) : ISampleProvider
    {
        private int _pos;

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2);

        public int Read(float[] buffer, int offset, int count)
        {
            if (interleaved.Length == 0)
            {
                Array.Clear(buffer, offset, count);
                return count;
            }
            int written = 0;
            while (written < count)
            {
                int take = Math.Min(count - written, interleaved.Length - _pos);
                Array.Copy(interleaved, _pos, buffer, offset + written, take);
                written += take;
                _pos += take;
                if (_pos == interleaved.Length) _pos = 0;
            }
            return count;
        }
    }
}
