using Flipbox.Core.Analysis;
using Flipbox.Core.Export;

namespace Flipbox.Core.Tests.Export;

public class FileNamerTests
{
    private const string Song = "Dark Souls II Scholar of the First Sin OST - Sir Alonne (Title)";

    [Fact] public void LoopName_Clean() => Assert.Equal(
        Song + " - dark-calm 8 bars 146bpm Dmin from 1m17s [clean].wav",
        FileNamer.LoopFileName(Song, LoopLabel.DarkCalm, 8, 145.996, new KeyResult(2, true, 0.2, true), false, 0, 77.2));

    [Fact] public void LoopName_StretchedPitchedKeyUnclear() => Assert.Equal(
        Song + " - full-loud 8 bars 150bpm from 0m05s [stretched -3st].wav",
        FileNamer.LoopFileName(Song, LoopLabel.FullLoud, 8, 150, new KeyResult(0, false, 0.01, false), true, -3, 4.6));

    [Fact] public void LoopName_CleanPitchUp() => Assert.EndsWith("Emin from 2m00s [clean +2st].wav",
        FileNamer.LoopFileName("x", LoopLabel.Custom, 4, 146, new KeyResult(2, true, 0.2, true).Transposed(2), false, 2, 119.6));

    [Fact] public void LoopName_NullKeyOmitsKeyToken() => Assert.Equal(
        "x - sparse 4 bars 146.50bpm from 0m00s [clean].wav",
        FileNamer.LoopFileName("x", LoopLabel.Sparse, 4, 146.5, null, false, 0, 0));

    [Fact] public void LoopName_SanitizesSong() => Assert.StartsWith("What_ A_Song_ - ",
        FileNamer.LoopFileName("What? A:Song*", LoopLabel.Custom, 4, 146, null, false, 0, 10));

    /// <summary>Regression: two sections with the same label, length, tempo and key got the same name (Sir
    /// Alonne's bars 71-74 and 26-29), so saving one overwrote the other. The section's start tells them apart.</summary>
    [Fact] public void LoopName_DifferentStarts_DifferentNames()
    {
        var key = new KeyResult(5, true, 0.2, true);
        var a = FileNamer.LoopFileName(Song, LoopLabel.FullLoud, 4, 146, key, false, 0, 115.07);
        var b = FileNamer.LoopFileName(Song, LoopLabel.FullLoud, 4, 146, key, false, 0, 41.10);
        Assert.NotEqual(a, b);
        Assert.Equal(a, FileNamer.LoopFileName(Song, LoopLabel.FullLoud, 4, 146, key, false, 0, 115.07));
        Assert.EndsWith(" - full-loud 4 bars 146bpm Fmin from 1m55s [clean].wav", a);
        Assert.EndsWith(" - full-loud 4 bars 146bpm Fmin from 0m41s [clean].wav", b);
    }

    /// <summary>Whole seconds as the suggestion list shows them (rounded), seconds always two digits.</summary>
    [Theory]
    [InlineData(0.0, "from 0m00s")]
    [InlineData(5.4, "from 0m05s")]
    [InlineData(59.6, "from 1m00s")]
    [InlineData(77.0, "from 1m17s")]
    [InlineData(725.2, "from 12m05s")]
    [InlineData(-0.3, "from 0m00s")]
    public void FromToken_MinutesAndTwoDigitSeconds(double sec, string expected) =>
        Assert.Equal(expected, FileNamer.FromToken(sec));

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
        Assert.NotEqual(FileNamer.ChopFolderName(Song, LoopLabel.Sparse, ChopMode.Beat, 146, false, 0, 41.1),
            FileNamer.ChopFolderName(Song, LoopLabel.Sparse, ChopMode.Beat, 146, false, 0, 115.07));
        Assert.Equal("01.wav", FileNamer.ChopFileName(1, 12));
        Assert.Equal("007.wav", FileNamer.ChopFileName(7, 120));
    }

    /// <summary>As with a loop, everything that changes how the chops sound is in the folder's name, so a set at another
    /// tempo or pitch never replaces one already used in a project.</summary>
    [Theory]
    [InlineData(ChopMode.Transient, 145.996, false, 0, "chops (hits) 146bpm from 1m17s [clean]")]
    [InlineData(ChopMode.Beat, 146, false, 3, "chops (beat) 146bpm from 1m17s [clean +3st]")]
    [InlineData(ChopMode.Bar, 170, true, -3, "chops (bar) 170bpm from 1m17s [stretched -3st]")]
    public void ChopFolderNames(ChopMode mode, double bpm, bool stretched, int pitch, string expected) => Assert.Equal(
        Song + " - sparse " + expected, FileNamer.ChopFolderName(Song, LoopLabel.Sparse, mode, bpm, stretched, pitch, 77.2));

    /// <summary>A tile cuts off long text, so what tells two sets of a section apart comes first.</summary>
    [Theory]
    [InlineData(ChopMode.Transient, 56, 184, 3, "56 hits · 184bpm +3st · from 1m17s")]
    [InlineData(ChopMode.Beat, 32, 145.996, -2, "32 beats · 146bpm -2st · from 1m17s")]
    [InlineData(ChopMode.Bar, 1, 170, 0, "1 bar · 170bpm · from 1m17s")]
    public void ChopTileTitles(ChopMode mode, int count, double bpm, int pitch, string expected) =>
        Assert.Equal(expected, FileNamer.ChopTileTitle(mode, count, bpm, pitch, 77.2));

    /// <summary>A chop saved by itself goes beside the loops. Its name has everything that changes its sound, so the same
    /// chop at another pitch or tempo never replaces one already used in a project.</summary>
    [Theory]
    [InlineData(ChopMode.Transient, 12, 52, false, 0, "hit 12 of 52 146bpm from 1m17s [clean].wav")]
    [InlineData(ChopMode.Beat, 3, 32, false, 2, "beat 3 of 32 146bpm from 1m17s [clean +2st].wav")]
    [InlineData(ChopMode.Bar, 1, 8, true, -1, "bar 1 of 8 146bpm from 1m17s [stretched -1st].wav")]
    public void SingleChopNames(ChopMode mode, int number, int count, bool stretched, int pitch, string expected) => Assert.Equal(
        Song + " - dark-calm " + expected, FileNamer.SingleChopFileName(Song, LoopLabel.DarkCalm, mode, number, count, 145.996, stretched, pitch, 77.2));
}
