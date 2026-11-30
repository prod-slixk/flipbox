using NAudio.Wave;

namespace Flipbox.Core.Audio;

/// <summary>Decodes audio files (WAV directly; MP3/FLAC/M4A etc. via Windows Media Foundation) into an <see cref="AudioClip"/>.</summary>
public static class AudioLoader
{
    public static AudioClip Load(string path)
    {
        try
        {
            using WaveStream reader = string.Equals(Path.GetExtension(path), ".wav", StringComparison.OrdinalIgnoreCase)
                ? new WaveFileReader(path)
                : new MediaFoundationReader(path);
            var provider = reader.ToSampleProvider();
            int channels = provider.WaveFormat.Channels;
            int rate = provider.WaveFormat.SampleRate;

            var samples = new List<float>();
            var buffer = new float[rate * channels];
            int n;
            while ((n = provider.Read(buffer, 0, buffer.Length)) > 0)
                samples.AddRange(new ArraySegment<float>(buffer, 0, n));

            int frames = samples.Count / channels;
            if (frames == 0) throw new InvalidDataException("The file contains no audio.");
            var planar = new float[channels][];
            for (int ch = 0; ch < channels; ch++) planar[ch] = new float[frames];
            for (int i = 0; i < frames; i++)
                for (int ch = 0; ch < channels; ch++)
                    planar[ch][i] = samples[i * channels + ch];
            return new AudioClip(planar, rate);
        }
        catch (Exception e)
        {
            throw new AudioLoadException($"Couldn't read \"{Path.GetFileName(path)}\" as audio: {e.Message}", e);
        }
    }
}
