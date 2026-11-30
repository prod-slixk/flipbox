using System.Text;

namespace Flipbox.Core.Audio;

public static class WavWriter
{
    /// <summary>Clamps to [-1, 1] and scales to a signed 24-bit integer.</summary>
    public static int Quantize24(float x) => (int)Math.Round(Math.Clamp(x, -1f, 1f) * 8388607.0);

    /// <summary>Writes a canonical 44-byte-header PCM WAV with little-endian interleaved 24-bit samples.</summary>
    public static void Write24(string path, AudioClip clip)
    {
        int nc = clip.ChannelCount, n = clip.Length, blockAlign = nc * 3, dataBytes = n * blockAlign;
        using var w = new BinaryWriter(File.Create(path), Encoding.ASCII);
        w.Write(Encoding.ASCII.GetBytes("RIFF"));
        w.Write(36 + dataBytes);
        w.Write(Encoding.ASCII.GetBytes("WAVE"));
        w.Write(Encoding.ASCII.GetBytes("fmt "));
        w.Write(16);
        w.Write((short)1);
        w.Write((short)nc);
        w.Write(clip.SampleRate);
        w.Write(clip.SampleRate * blockAlign);
        w.Write((short)blockAlign);
        w.Write((short)24);
        w.Write(Encoding.ASCII.GetBytes("data"));
        w.Write(dataBytes);
        var buf = new byte[dataBytes];
        int o = 0;
        for (int i = 0; i < n; i++)
            for (int c = 0; c < nc; c++)
            {
                int q = Quantize24(clip.Channels[c][i]);
                buf[o++] = (byte)q;
                buf[o++] = (byte)(q >> 8);
                buf[o++] = (byte)(q >> 16);
            }
        w.Write(buf);
    }
}
