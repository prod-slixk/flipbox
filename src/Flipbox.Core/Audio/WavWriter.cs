using System.Text;

namespace Flipbox.Core.Audio;

public static class WavWriter
{
    /// <summary>Clamps to [-1, 1] and scales to a signed 24-bit integer.</summary>
    public static int Quantize24(float x) => (int)Math.Round(Math.Clamp(x, -1f, 1f) * 8388607.0);

    /// <summary>Temporary files and folders made while saving start with this (and are removed when done).</summary>
    internal const string TempPrefix = "~flipbox-";

    /// <summary>
    /// Writes a canonical 44-byte-header PCM WAV with little-endian interleaved 24-bit samples. The file is written
    /// in full to a temporary file next to <paramref name="path"/> and then moved over it, so a failure (a full disk,
    /// an I/O error) leaves an earlier file at <paramref name="path"/> as it was.
    /// </summary>
    public static void Write24(string path, AudioClip clip) => WriteReplacing(path, TempSibling(path), s => Write24(s, clip));

    /// <summary>Whether the file at <paramref name="path"/> is exactly what <see cref="Write24(string, AudioClip)"/> would
    /// write for <paramref name="clip"/>. False if it can't be read.</summary>
    internal static bool IsSaved(string path, AudioClip clip)
    {
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (f.Length != 44 + (long)clip.Length * clip.ChannelCount * 3) return false;
            using var wanted = new MemoryStream((int)f.Length);
            Write24(wanted, clip);
            var saved = new byte[f.Length];
            f.ReadExactly(saved);
            return saved.AsSpan().SequenceEqual(wanted.GetBuffer().AsSpan(0, (int)wanted.Length));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>A new temporary file path in the folder of <paramref name="path"/>, shorter than any real name.</summary>
    internal static string TempSibling(string path) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, TempPrefix + Guid.NewGuid().ToString("N") + ".tmp");

    /// <summary>Writes <paramref name="tmp"/> with <paramref name="write"/>, flushes it to disk and moves it over
    /// <paramref name="path"/>. On any failure <paramref name="tmp"/> is deleted and <paramref name="path"/> is untouched.</summary>
    internal static void WriteReplacing(string path, string tmp, Action<Stream> write)
    {
        try
        {
            using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                write(f);
                f.Flush(flushToDisk: true);
            }
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>Writes <paramref name="clip"/> as a 24-bit PCM WAV to <paramref name="stream"/> (left open).</summary>
    internal static void Write24(Stream stream, AudioClip clip)
    {
        int nc = clip.ChannelCount, n = clip.Length, blockAlign = nc * 3, dataBytes = n * blockAlign;
        using var w = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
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
