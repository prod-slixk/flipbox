using Flipbox.Core.Audio;

namespace Flipbox.Core.Tests.Audio;

public class AudioLoaderTests
{
    [Fact]
    public void Load_Wav24_MatchesWrittenSamples()
    {
        var src = new AudioClip(new[] { new[] { 0.5f, -0.25f, 0.125f }, new[] { 0f, 0.75f, -0.5f } }, 44100);
        var p = Path.ChangeExtension(Path.GetTempFileName(), ".wav");
        try
        {
            WavWriter.Write24(p, src);
            var c = AudioLoader.Load(p);
            Assert.Equal(44100, c.SampleRate);
            Assert.Equal(2, c.ChannelCount);
            Assert.Equal(3, c.Length);
            for (int ch = 0; ch < 2; ch++)
                for (int i = 0; i < 3; i++)
                    Assert.InRange(c.Channels[ch][i] - src.Channels[ch][i], -2e-7, 2e-7);
        }
        finally { File.Delete(p); }
    }

    [Fact]
    public void Load_MonoWav_KeepsOneChannel()
    {
        var src = new AudioClip(new[] { new[] { 0.5f, -0.25f, 0.125f } }, 48000);
        var p = Path.ChangeExtension(Path.GetTempFileName(), ".wav");
        try
        {
            WavWriter.Write24(p, src);
            var c = AudioLoader.Load(p);
            Assert.Equal(1, c.ChannelCount);
            Assert.Equal(48000, c.SampleRate);
        }
        finally { File.Delete(p); }
    }

    [Fact]
    public void Load_NotAudio_ThrowsAudioLoadException()
    {
        var p = Path.ChangeExtension(Path.GetTempFileName(), ".mp3");
        try
        {
            File.WriteAllText(p, "not audio");
            var ex = Assert.Throws<AudioLoadException>(() => AudioLoader.Load(p));
            Assert.Contains(Path.GetFileName(p), ex.Message);
        }
        finally { File.Delete(p); }
    }

    [SkippableFact]
    public void Load_ReferenceMp3()
    {
        Skip.If(RefSong.Path is null, "FLIPBOX_REF_SIR_ALONNE not set");
        var c = AudioLoader.Load(RefSong.Path!);
        Assert.Equal(48000, c.SampleRate);
        Assert.Equal(2, c.ChannelCount);
        Assert.InRange(c.DurationSec, 188.39, 188.59);
    }
}
