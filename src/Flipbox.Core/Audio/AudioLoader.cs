using NAudio.Wave;

namespace Flipbox.Core.Audio;

/// <summary>Decodes audio files (WAV directly; MP3/FLAC/M4A etc. via Windows Media Foundation) into an <see cref="AudioClip"/>.</summary>
public static class AudioLoader
{
    public static AudioClip Load(string path)
    {
        try
        {
            // Media Foundation is asked for float: asked for PCM it gives 16-bit, which truncates 24-bit sources.
            using WaveStream reader = string.Equals(Path.GetExtension(path), ".wav", StringComparison.OrdinalIgnoreCase)
                ? new WaveFileReader(path)
                : new MediaFoundationReader(path,
                    new MediaFoundationReader.MediaFoundationReaderSettings { RequestFloatOutput = true });
            var provider = reader.ToSampleProvider();
            int channels = provider.WaveFormat.Channels;
            int rate = provider.WaveFormat.SampleRate;

            // Interleaved samples, pre-sized from the stream length (a hint only: it grows if the decoder delivers more).
            int bytesPerSample = Math.Max(1, reader.WaveFormat.BitsPerSample / 8);
            long hint = reader.Length / bytesPerSample;
            var samples = new float[(int)Math.Clamp(hint + rate * channels, rate * channels, Array.MaxLength)];
            int count = 0, n;
            var buffer = new float[rate * channels];
            while ((n = provider.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (count + n > samples.Length)
                    Array.Resize(ref samples, (int)Math.Min(Array.MaxLength, Math.Max((long)samples.Length * 2, (long)count + n)));
                Array.Copy(buffer, 0, samples, count, n);
                count += n;
            }

            int frames = count / channels;
            if (frames == 0) throw new InvalidDataException("The file contains no audio.");
            var planar = new float[channels][];
            for (int ch = 0; ch < channels; ch++)
            {
                var p = planar[ch] = new float[frames];
                for (int i = 0, j = ch; i < frames; i++, j += channels) p[i] = samples[j];
            }
            return new AudioClip(planar, rate);
        }
        catch (Exception e)
        {
            throw new AudioLoadException($"Couldn't read \"{Path.GetFileName(path)}\" as audio: {e.Message}", e);
        }
    }
}
