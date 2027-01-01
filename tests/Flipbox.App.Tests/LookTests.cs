using System.Collections;
using System.Resources;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Flipbox.App.Controls;
using Flipbox.App.Services;
using Flipbox.App.ViewModels;
using Flipbox.Core.Analysis;
using Flipbox.Core.Audio;
using Flipbox.Core.Session;
using Flipbox.Core.Tests;

namespace Flipbox.App.Tests;

/// <summary>What the window draws from: the facts line, the waveform bars, the loop ring, the page layout, and the
/// icon and fonts packed into Flipbox.exe.</summary>
public sealed class LookTests
{
    private static SessionSnapshot Snapshot(double bpm, int beatsPerBar, KeyResult key, Confidence confidence, params bool[] steady) =>
        new(new GridAnalysis(new BeatGrid(bpm, beatsPerBar, 0), confidence, 1, steady), Array.Empty<BarFeature>(),
            Array.Empty<LoopSuggestion>(), Array.Empty<CleanTempo>(), key, 120, 170);

    private static readonly KeyResult FMinor = new(5, true, 1, true), Unclear = new(5, true, 0, false);

    [Fact]
    public void Facts_SplitTheHeaderIntoItsParts()
    {
        var facts = SongFacts.From(Snapshot(109.5, 3, FMinor, Confidence.High, true, true));
        Assert.Equal(new SongFacts("109.5", "3/4", "F minor", "likely", CheckGrid: false, HasOffTempoParts: false), facts);
    }

    [Fact]
    public void Facts_WithNoClearKey_SaySo()
    {
        var facts = SongFacts.From(Snapshot(140, 4, Unclear, Confidence.High, true));
        Assert.Equal("Key unclear", facts.Key);
        Assert.Equal("", facts.KeyNote);
    }

    [Fact]
    public void Facts_AskToCheckAnUncertainGrid_UntilTheUserEditsIt()
    {
        var snapshot = Snapshot(140, 4, FMinor, Confidence.Low, true);
        Assert.True(SongFacts.From(snapshot).CheckGrid);
        Assert.False(SongFacts.From(snapshot, gridEditedByUser: true).CheckGrid);
    }

    [Fact]
    public void Facts_KnowWhetherAnyPartIsOffTheTempo() =>
        Assert.True(SongFacts.From(Snapshot(140, 4, FMinor, Confidence.High, true, false, true)).HasOffTempoParts);

    private static AudioClip QuietThenLoud()
    {
        var samples = new float[40_000];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = (i < 20_000 ? 0.1f : 0.8f) * (i % 2 == 0 ? 1 : -1);
        return new AudioClip(new[] { samples }, 8000);
    }

    [Fact]
    public void Bars_FollowTheLoudness()
    {
        var bars = WaveformBars.Compute(WaveformPeaks.Compute(QuietThenLoud()), 10);
        Assert.Equal(10, bars.Length);
        Assert.All(bars, b => Assert.InRange(b, 0, 1));
        Assert.Equal(1, bars[7], 3); // the loudest part fills the height
        Assert.True(bars[2] < 0.4 * bars[7], $"quiet {bars[2]:0.00}, loud {bars[7]:0.00}");
    }

    [Fact]
    public void Bars_OfSilence_AreFlat() =>
        Assert.All(WaveformBars.Compute(WaveformPeaks.Compute(TestSignals.Silence(2)), 20), b => Assert.Equal(0, b));

    [Fact]
    public void Bars_CanOutnumberTheMeasuredColumns()
    {
        var bars = WaveformBars.Compute(WaveformPeaks.Compute(QuietThenLoud(), columns: 4), 10);
        Assert.Equal(10, bars.Length);
        Assert.All(bars, b => Assert.True(b > 0));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1000, 0.25)]   // 1000 frames of 4 bytes into a 4000-frame loop
    [InlineData(4000, 0)]      // back at the start
    [InlineData(9000, 0.25)]   // third time round
    public void LoopRing_FollowsWhatTheDeviceHasPlayed(long framesPlayed, double expected) =>
        Assert.Equal(expected, PreviewPlayer.ProgressAt(framesPlayed * 4, 4, 4000), 6);

    [Fact]
    public void LoopRing_OfAnEmptyLoop_StaysEmpty() => Assert.Equal(0, PreviewPlayer.ProgressAt(1000, 4, 0));

    /// <summary>Runs on an STA thread, as WPF elements need.</summary>
    private static void OnUiThread(Action test)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { test(); }
            catch (Exception e) { error = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }

    [Fact]
    public void Record_TurnsAsFastAsARealOne_AndGoesRoundAndRound() => OnUiThread(() =>
    {
        var record = new RecordView();
        record.Turn(TimeSpan.FromSeconds(0.9)); // 33 1/3 turns a minute: half a turn
        Assert.Equal(180, record.Angle, 6);
        record.Turn(TimeSpan.FromSeconds(1.8 * 10 + 0.45));
        Assert.Equal(270, record.Angle, 6);
    });

    /// <summary>The record's pixels when it has turned by <paramref name="angle"/>.</summary>
    private static byte[] Picture(double angle)
    {
        var record = new RecordView { Angle = angle };
        record.Measure(new Size(222, 222));
        record.Arrange(new Rect(0, 0, 222, 222));
        var bitmap = new RenderTargetBitmap(222, 222, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(record);
        var pixels = new byte[222 * 222 * 4];
        bitmap.CopyPixels(pixels, 222 * 4, 0);
        return pixels;
    }

    [Fact]
    public void Record_LooksDifferentWhenItHasTurned() => OnUiThread(() =>
    {
        var still = Picture(0);
        Assert.Equal(still, Picture(0));
        Assert.NotEqual(still, Picture(90));
    });

    private static (PagePanel Page, Border Lists) Page(double viewport)
    {
        var lists = new Border { Child = new Border { Height = 900 } };
        var page = new PagePanel { Viewport = viewport, MinLastHeight = 200, Children = { new Border { Height = 262 }, new Border { Height = 62 }, lists } };
        page.Measure(new Size(1000, double.PositiveInfinity));
        page.Arrange(new Rect(page.DesiredSize));
        return (page, lists);
    }

    [Fact]
    public void Page_InATallWindow_GivesTheListsTheRest() => OnUiThread(() =>
    {
        var (page, lists) = Page(viewport: 700);
        Assert.Equal(700, page.DesiredSize.Height);
        Assert.Equal(700 - 262 - 62, lists.ActualHeight);
    });

    [Fact]
    public void Page_InAShortWindow_KeepsTheListsUsableAndScrolls() => OnUiThread(() =>
    {
        var (page, lists) = Page(viewport: 400);
        Assert.Equal(262 + 62 + 200, page.DesiredSize.Height);
        Assert.Equal(200, lists.ActualHeight);
    });

    private static Dictionary<string, byte[]> PackedFiles()
    {
        using var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("Flipbox.g.resources")!;
        using var reader = new ResourceReader(stream);
        var files = new Dictionary<string, byte[]>();
        foreach (DictionaryEntry entry in reader)
            if (entry.Value is Stream s)
            {
                using var copy = new MemoryStream();
                s.CopyTo(copy);
                files[(string)entry.Key] = copy.ToArray();
            }
        return files;
    }

    [Fact]
    public void WindowIcon_HasEverySizeWindowsShows()
    {
        var icon = PackedFiles()["icon.ico"];
        int count = BitConverter.ToUInt16(icon, 4);
        var sizes = Enumerable.Range(0, count).Select(i => icon[6 + 16 * i]).Select(s => s == 0 ? 256 : s).ToList();
        foreach (int size in new[] { 16, 20, 24, 32, 40, 48, 256 }) Assert.Contains(size, sizes);
    }

    [Fact]
    public void Fonts_ArePackedIntoTheApp()
    {
        var fonts = PackedFiles().Keys.Where(k => k.EndsWith(".ttf")).ToList();
        Assert.Contains("fonts/sofiasans-medium.ttf", fonts);
        Assert.Contains("fonts/condensed/sofiasanscondensed-bold.ttf", fonts);
    }
}
