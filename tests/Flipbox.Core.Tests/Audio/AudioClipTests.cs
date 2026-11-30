using Flipbox.Core.Audio;

namespace Flipbox.Core.Tests.Audio;

public class AudioClipTests
{
    [Fact]
    public void MixToMono_Averages() =>
        Assert.Equal(new[] { 0.5f }, new AudioClip(new[] { new[] { 1f }, new[] { 0f } }, 44100).MixToMono());

    [Fact]
    public void ToStereo_DuplicatesMono()
    {
        var s = new AudioClip(new[] { new[] { 0.1f, 0.2f } }, 44100).ToStereo();
        Assert.Equal(2, s.ChannelCount);
        Assert.Equal(s.Channels[0], s.Channels[1]);
    }

    [Fact]
    public void Slice_ReturnsRequestedRangeAndProperties()
    {
        var clip = new AudioClip(new[] { new[] { 1f, 2f, 3f, 4f } }, 100);
        var s = clip.Slice(1, 2);
        Assert.Equal(new[] { 2f, 3f }, s.Channels[0]);
        Assert.Equal(2, s.Length);
        Assert.Equal(0.02, s.DurationSec, 9);
        Assert.Equal(100, s.SampleRate);
    }
}
