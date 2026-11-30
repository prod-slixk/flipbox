using Flipbox.Core.Analysis;

namespace Flipbox.Core.Tests.Analysis;

public class KeyDetectorTests
{
    static readonly double[] Minor = { 6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17 };
    static readonly double[] Major = { 6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88 };

    [Fact]
    public void Detect_RotatedMinorProfile_IsAMinor()
    {
        var chroma = Enumerable.Range(0, 12).Select(pc => Minor[(pc - 9 + 12) % 12]).ToArray();
        var k = KeyDetector.Detect(chroma);
        Assert.Equal(9, k.Tonic); Assert.True(k.Minor); Assert.True(k.Clear); Assert.Equal("A minor", k.DisplayName);
    }

    [Fact]
    public void Detect_RotatedMajorProfile_IsFSharpMajor()
    {
        var chroma = Enumerable.Range(0, 12).Select(pc => Major[(pc - 6 + 12) % 12]).ToArray();
        var k = KeyDetector.Detect(chroma);
        Assert.Equal(6, k.Tonic); Assert.False(k.Minor); Assert.True(k.Clear); Assert.Equal("F# major", k.DisplayName);
    }

    [Fact]
    public void Detect_FlatChroma_IsUnclear()
    {
        var k = KeyDetector.Detect(Enumerable.Repeat(1.0, 12).ToArray());
        Assert.False(k.Clear); Assert.False(double.IsNaN(k.Confidence));
    }

    [Fact]
    public void Detect_ZeroChroma_IsUnclearAndFinite()
    {
        var k = KeyDetector.Detect(new double[12]);
        Assert.False(k.Clear); Assert.False(double.IsNaN(k.Confidence));
    }

    [Fact]
    public void Names_And_Transpose()
    {
        Assert.Equal("Dmin", new KeyResult(2, true, 1, true).ShortName);
        Assert.Equal("F#maj", new KeyResult(6, false, 1, true).ShortName);
        Assert.Equal("C#min", new KeyResult(11, true, 1, true).Transposed(2).ShortName);
        Assert.Equal("Bmaj", new KeyResult(0, false, 1, true).Transposed(-1).ShortName);
    }
}
