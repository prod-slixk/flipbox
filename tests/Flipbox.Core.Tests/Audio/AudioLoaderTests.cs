using System.Runtime.InteropServices;
using Flipbox.Core.Audio;
using NAudio.MediaFoundation;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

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

    /// <summary>Final review fix: Media Foundation (MP3/FLAC/M4A…) was asked for PCM and gave 16-bit, so every
    /// decoded sample was a multiple of 1/32768 and a 24-bit source lost its low 8 bits. Asking for float keeps the
    /// decoder's full resolution. An MP3 (encoded here by Windows' own MP3 encoder) decodes to values between the
    /// 16-bit steps.</summary>
    [SkippableFact]
    public void Load_Mp3_DecodesAtFullResolution_Not16Bit()
    {
        var wav = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".wav");
        var mp3 = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".mp3");
        try
        {
            WavWriter.Write24(wav, TestSignals.Sine(440, 0.5, 2));
            try
            {
                using var reader = new WaveFileReader(wav);
                MediaFoundationEncoder.EncodeToMp3(new SampleToWaveProvider16(reader.ToSampleProvider()), mp3, 192000);
            }
            catch (Exception e) when (e is InvalidOperationException or COMException)
            {
                Skip.If(true, "No Media Foundation MP3 encoder on this machine: " + e.Message);
            }

            var c = AudioLoader.Load(mp3);

            Assert.Equal(44100, c.SampleRate);
            var samples = c.Channels.SelectMany(ch => ch).Where(v => Math.Abs(v) > 0.01).ToList();
            Assert.NotEmpty(samples);
            int offStep = samples.Count(v => Math.Abs(v * 32768 - Math.Round(v * 32768)) > 1e-3);
            Assert.True(offStep > samples.Count / 2, $"{offStep} of {samples.Count} samples fall between 16-bit steps");
        }
        finally
        {
            File.Delete(wav);
            File.Delete(mp3);
        }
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
