using Flipbox.Core.Audio;
using NAudio.Wave;

namespace Flipbox.App.Services;

/// <summary>Plays chops, one at a time (the view model talks to this, so tests can stand in a fake).</summary>
public interface IPadPlayer : IDisposable
{
    /// <summary>Plays <paramref name="chop"/> once, cutting off the one playing.</summary>
    void Play(AudioClip chop);

    /// <summary>Cuts off the chop playing, if any.</summary>
    void Stop();

    /// <summary>A chop played to its end. May be raised on any thread; not raised for one that was cut off.</summary>
    event EventHandler<AudioClip>? Finished;

    /// <summary>Playback stopped on its own (e.g. the audio device was unplugged). May be raised on any thread.</summary>
    event EventHandler<Exception>? Failed;
}

/// <summary>
/// Chops through the default audio device (NAudio <see cref="WaveOutEvent"/>). Opening a device takes long enough to hear,
/// so the first chop opens it and it stays open, playing silence, for the ones after it. It closes after
/// <see cref="PadVoice.IdleSec"/> without a chop.
/// </summary>
public sealed class PadPlayer : IPadPlayer
{
    /// <summary>Time from a press to its sound: short enough to play by feel, long enough not to stutter.</summary>
    private const int LatencyMs = 75;

    private readonly object _lock = new();
    private WaveOutEvent? _out;
    private PadVoice? _voice;
    private bool _disposed;

    public event EventHandler<AudioClip>? Finished;
    public event EventHandler<Exception>? Failed;

    public void Play(AudioClip chop)
    {
        ArgumentNullException.ThrowIfNull(chop);
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_voice is { Ended: false } open && open.WaveFormat.SampleRate == chop.SampleRate)
            {
                open.Start(chop);
                return;
            }
            CloseLocked();
            var voice = new PadVoice(chop.SampleRate, played => Finished?.Invoke(this, played));
            voice.Start(chop);
            var output = new WaveOutEvent { DesiredLatency = LatencyMs, NumberOfBuffers = 3 };
            output.PlaybackStopped += OnPlaybackStopped;
            try
            {
                output.Init(voice, convertTo16Bit: true);
                output.Play();
            }
            catch
            {
                output.PlaybackStopped -= OnPlaybackStopped;
                output.Dispose();
                throw;
            }
            (_out, _voice) = (output, voice);
        }
    }

    public void Stop()
    {
        lock (_lock) _voice?.Stop();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            CloseLocked();
            _disposed = true;
        }
    }

    /// <summary>The voice ended after its idle time, or the device failed: either way it is closed here.</summary>
    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        lock (_lock)
        {
            if (_out is null || !ReferenceEquals(sender, _out)) return;
            bool idle = _voice is { Ended: true } && e.Exception is null;
            try { CloseLocked(); }
            catch (Exception) { /* the device is gone already; nothing more to close */ }
            if (idle) return;
        }
        Failed?.Invoke(this, e.Exception ?? new InvalidOperationException("Playback stopped unexpectedly."));
    }

    private void CloseLocked()
    {
        var output = _out;
        (_out, _voice) = (null, null);
        if (output is null) return;
        output.PlaybackStopped -= OnPlaybackStopped; // a deliberate stop is not a failure
        output.Stop();
        output.Dispose();
    }
}

/// <summary>What the pads sound like: the last chop started, in stereo, then silence. The chop it cuts off fades out in
/// <see cref="FadeSec"/>, so it doesn't click. After <see cref="IdleSec"/> of silence it ends.</summary>
/// <param name="sampleRate">Of the chops and of the sound.</param>
/// <param name="finished">Called when a chop has been read to its end, on the reading thread.</param>
public sealed class PadVoice(int sampleRate, Action<AudioClip> finished) : ISampleProvider
{
    public const double FadeSec = 0.005, IdleSec = 5;

    private readonly object _lock = new();
    private readonly int _fadeFrames = (int)Math.Round(FadeSec * sampleRate), _idleFrames = (int)(IdleSec * sampleRate);
    /// <summary>The chop playing as it was given, and in stereo; the one fading out.</summary>
    private AudioClip? _given, _chop, _fading;
    private int _chopAt, _fadingAt, _fadeLeft, _silent;

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2);

    /// <summary>It ended and plays nothing more: a chop needs a new one.</summary>
    public bool Ended { get; private set; }

    public void Start(AudioClip chop)
    {
        var stereo = chop.ToStereo();
        lock (_lock)
        {
            FadeOutLocked();
            (_given, _chop, _chopAt, _silent) = (chop, stereo, 0, 0);
        }
    }

    public void Stop()
    {
        lock (_lock) FadeOutLocked();
    }

    private void FadeOutLocked()
    {
        if (_chop is null) return;
        (_fading, _fadingAt, _fadeLeft) = (_chop, _chopAt, _fadeFrames);
        _chop = null;
    }

    public int Read(float[] buffer, int offset, int count)
    {
        AudioClip? done = null;
        Array.Clear(buffer, offset, count);
        lock (_lock)
        {
            if (_chop is null && _fading is null && _silent >= _idleFrames) Ended = true;
            if (Ended) return 0;
            int frames = count / 2, sounding = 0;
            if (_fading is { } old)
            {
                int n = Math.Min(Math.Min(frames, _fadeLeft), old.Length - _fadingAt);
                for (int i = 0; i < n; i++) Add(old, _fadingAt + i, i, (float)(_fadeLeft - i) / _fadeFrames);
                _fadingAt += n;
                _fadeLeft -= n;
                sounding = n;
                if (_fadeLeft == 0 || _fadingAt == old.Length) _fading = null;
            }
            if (_chop is { } chop)
            {
                int n = Math.Min(frames, chop.Length - _chopAt);
                for (int i = 0; i < n; i++) Add(chop, _chopAt + i, i, 1);
                _chopAt += n;
                sounding = Math.Max(sounding, n);
                if (_chopAt == chop.Length) (done, _chop) = (_given, null);
            }
            _silent = sounding > 0 ? frames - sounding : _silent + frames;
        }
        if (done is not null) finished(done);
        return count;

        void Add(AudioClip clip, int from, int frame, float gain)
        {
            buffer[offset + 2 * frame] += gain * clip.Channels[0][from];
            buffer[offset + 2 * frame + 1] += gain * clip.Channels[1][from];
        }
    }
}
