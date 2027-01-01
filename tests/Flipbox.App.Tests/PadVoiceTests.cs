using Flipbox.App.Services;
using Flipbox.Core.Audio;

namespace Flipbox.App.Tests;

/// <summary>What the pads send to the audio device.</summary>
public class PadVoiceTests
{
    private const int Rate = 1000; // so the 5 ms fade is 5 frames
    private readonly List<AudioClip> _finished = new();

    private PadVoice Voice() => new(Rate, _finished.Add);

    private static AudioClip Chop(int frames, float left, float right) =>
        new(new[] { Enumerable.Repeat(left, frames).ToArray(), Enumerable.Repeat(right, frames).ToArray() }, Rate);

    private static float[] Read(PadVoice voice, int frames)
    {
        var buffer = Enumerable.Repeat(9f, 2 * frames + 2).ToArray();
        Assert.Equal(2 * frames, voice.Read(buffer, 2, 2 * frames));
        Assert.Equal(new[] { 9f, 9f }, buffer[..2]); // only its own part of the buffer
        return buffer[2..];
    }

    private static IEnumerable<float> Left(float[] stereo) => stereo.Where((_, i) => i % 2 == 0);

    [Fact]
    public void PlaysTheChopOnce_ThenSilence()
    {
        var voice = Voice();
        var chop = Chop(3, 0.5f, -0.25f);
        voice.Start(chop);
        Assert.Equal(new[] { 0.5f, -0.25f, 0.5f, -0.25f }, Read(voice, 2));
        Assert.Empty(_finished);
        Assert.Equal(new[] { 0.5f, -0.25f, 0, 0, 0, 0 }, Read(voice, 3));
        Assert.Same(chop, Assert.Single(_finished));
        Assert.All(Read(voice, 50), v => Assert.Equal(0, v));
        Assert.Single(_finished);
    }

    [Fact]
    public void ANewChop_StartsAtOnce_WhileTheOldOneFadesOut()
    {
        var voice = Voice();
        voice.Start(Chop(100, 0.5f, 0.5f));
        Read(voice, 10);
        var next = Chop(8, 0.1f, 0.1f);
        voice.Start(next);
        Assert.Equal(new[] { 0.6f, 0.5f, 0.4f, 0.3f, 0.2f, 0.1f, 0.1f, 0.1f, 0f }, Left(Read(voice, 9)).Select(v => MathF.Round(v, 4)));
        Assert.Same(next, Assert.Single(_finished)); // the one cut off never finished
    }

    [Fact]
    public void Stop_FadesTheChopOut()
    {
        var voice = Voice();
        voice.Start(Chop(100, 0.5f, 0.5f));
        Read(voice, 10);
        voice.Stop();
        Assert.Equal(new[] { 0.5f, 0.4f, 0.3f, 0.2f, 0.1f, 0f, 0f }, Left(Read(voice, 7)).Select(v => MathF.Round(v, 4)));
        Assert.Empty(_finished);
    }

    /// <summary>So the audio device isn't kept open for nothing.</summary>
    [Fact]
    public void EndsAfterSecondsOfSilence_ButNotWhileChopsPlay()
    {
        var voice = Voice();
        int idle = (int)(PadVoice.IdleSec * Rate);
        voice.Start(Chop(2 * idle, 0.5f, 0.5f));
        Read(voice, 2 * idle);
        Read(voice, idle - 1);
        voice.Start(Chop(10, 0.5f, 0.5f));
        Read(voice, 10);
        Read(voice, idle);
        Assert.False(voice.Ended);
        Assert.Equal(0, voice.Read(new float[20], 0, 20));
        Assert.True(voice.Ended);
    }
}
