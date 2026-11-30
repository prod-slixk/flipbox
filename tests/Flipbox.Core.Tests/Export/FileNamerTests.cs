using Flipbox.Core.Analysis;
using Flipbox.Core.Export;

namespace Flipbox.Core.Tests.Export;

public class FileNamerTests
{
    private const string Song = "Dark Souls II Scholar of the First Sin OST - Sir Alonne (Title)";

    [Fact] public void LoopName_Clean() => Assert.Equal(
        Song + " - dark-calm 8 bars 146bpm Dmin [clean].wav",
        FileNamer.LoopFileName(Song, LoopLabel.DarkCalm, 8, 145.996, new KeyResult(2, true, 0.2, true), false, 0));

    [Fact] public void LoopName_StretchedPitchedKeyUnclear() => Assert.Equal(
        Song + " - full-loud 8 bars 150bpm [stretched -3st].wav",
        FileNamer.LoopFileName(Song, LoopLabel.FullLoud, 8, 150, new KeyResult(0, false, 0.01, false), true, -3));

    [Fact] public void LoopName_CleanPitchUp() => Assert.EndsWith("Emin [clean +2st].wav",
        FileNamer.LoopFileName("x", LoopLabel.Custom, 4, 146, new KeyResult(2, true, 0.2, true).Transposed(2), false, 2));

    [Fact] public void LoopName_NullKeyOmitsKeyToken() => Assert.Equal(
        "x - sparse 4 bars 146.50bpm [clean].wav",
        FileNamer.LoopFileName("x", LoopLabel.Sparse, 4, 146.5, null, false, 0));

    [Fact] public void LoopName_SanitizesSong() => Assert.StartsWith("What_ A_Song_ - ",
        FileNamer.LoopFileName("What? A:Song*", LoopLabel.Custom, 4, 146, null, false, 0));

    [Fact] public void Sanitize_ReplacesInvalidAndTruncates()
    {
        Assert.Equal("What_ A_Song_", FileNamer.Sanitize("What? A:Song*"));
        Assert.Equal(80, FileNamer.Sanitize(new string('a', 200)).Length);
    }

    [Fact] public void Sanitize_TrimsTrailingSpaceAndDotAfterTruncation()
    {
        Assert.Equal(new string('a', 79), FileNamer.Sanitize(new string('a', 79) + " bbb"));
        Assert.Equal(new string('a', 78), FileNamer.Sanitize(new string('a', 78) + ".. x"));
        Assert.Equal("abc", FileNamer.Sanitize("  abc.  "));
    }

    [Theory] [InlineData("")] [InlineData(".")] [InlineData("..")] [InlineData("  . ")]
    public void Sanitize_EmptyResultBecomesUntitled(string song) => Assert.Equal("untitled", FileNamer.Sanitize(song));

    [Fact] public void ChopNames()
    {
        Assert.Equal(Song + " - sparse chops (transient)", FileNamer.ChopFolderName(Song, LoopLabel.Sparse, ChopMode.Transient));
        Assert.Equal("01.wav", FileNamer.ChopFileName(1, 12));
        Assert.Equal("007.wav", FileNamer.ChopFileName(7, 120));
    }
}
