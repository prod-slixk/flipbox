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

    private static KeyResult Key(int tonic, bool minor) => new(tonic, minor, 1, true);

    [Theory]
    [InlineData(5, 7, 2)]    // F minor to G minor: up 2
    [InlineData(5, 5, 0)]    // already there
    [InlineData(5, 4, -1)]
    [InlineData(11, 0, 1)]   // B to C is one up, not eleven down
    [InlineData(0, 11, -1)]
    [InlineData(0, 5, 5)]
    [InlineData(0, 7, -5)]   // down 5 is shorter than up 7
    [InlineData(0, 6, -6)]   // as far up as down: down
    public void SemitonesTo_IsTheSmallestMove(int from, int to, int expected)
    {
        Assert.Equal(expected, Key(from, true).SemitonesTo(Key(to, true)));
        Assert.Equal(expected, Key(from, false).SemitonesTo(Key(to, false)));
    }

    [Theory]
    [InlineData(8, false, 7, true, 2)]   // G# major has F minor's notes, so it goes to A# major, which has G minor's
    [InlineData(5, true, 8, false, 0)]   // F minor and G# major: the same notes already
    [InlineData(9, true, 0, false, 0)]   // A minor and C major
    [InlineData(0, false, 0, true, 3)]   // C major to C minor's notes (D# major)
    public void SemitonesTo_BetweenMajorAndMinor_MatchesTheNotes(int from, bool fromMinor, int to, bool toMinor, int expected) =>
        Assert.Equal(expected, Key(from, fromMinor).SemitonesTo(Key(to, toMinor)));
}
