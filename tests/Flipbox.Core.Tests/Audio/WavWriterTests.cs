using System.Text;
using Flipbox.Core.Audio;

namespace Flipbox.Core.Tests.Audio;

public class WavWriterTests
{
    [Fact]
    public void Quantize24_ClampsAndScales()
    {
        Assert.Equal(2097152, WavWriter.Quantize24(0.25f));
        Assert.Equal(8388607, WavWriter.Quantize24(1.5f));
        Assert.Equal(-8388607, WavWriter.Quantize24(-1.0f));
    }

    [Fact]
    public void Write24_WritesPcm24Header()
    {
        var clip = new AudioClip(new[] { new float[] { 0, 0.25f, -1 }, new float[] { 0, 0.25f, -1 } }, 48000);
        var path = Path.GetTempFileName();
        try
        {
            WavWriter.Write24(path, clip);
            var b = File.ReadAllBytes(path);
            Assert.Equal("RIFF", Encoding.ASCII.GetString(b, 0, 4));
            Assert.Equal("WAVE", Encoding.ASCII.GetString(b, 8, 4));
            Assert.Equal(1, BitConverter.ToInt16(b, 20));
            Assert.Equal(2, BitConverter.ToInt16(b, 22));
            Assert.Equal(48000, BitConverter.ToInt32(b, 24));
            Assert.Equal(6, BitConverter.ToInt16(b, 32));
            Assert.Equal(24, BitConverter.ToInt16(b, 34));
            Assert.Equal(3 * 6, BitConverter.ToInt32(b, 40));
            Assert.Equal(44 + 18, b.Length);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Write24_EncodesSamplesLittleEndianInterleaved()
    {
        var clip = new AudioClip(new[] { new float[] { 0.25f, -1 }, new float[] { 0, 1 } }, 44100);
        var path = Path.GetTempFileName();
        try
        {
            WavWriter.Write24(path, clip);
            var b = File.ReadAllBytes(path);
            // frame0 L = 2097152 = 0x200000, R = 0
            Assert.Equal(new byte[] { 0x00, 0x00, 0x20, 0, 0, 0 }, b[44..50]);
            // frame1 L = -8388607 = 0x800001, R = 8388607 = 0x7FFFFF
            Assert.Equal(new byte[] { 0x01, 0x00, 0x80, 0xFF, 0xFF, 0x7F }, b[50..56]);
        }
        finally { File.Delete(path); }
    }
}
