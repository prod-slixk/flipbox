using Flipbox.App.Services;
using Flipbox.App.ViewModels;
using Flipbox.Core.Analysis;
using Flipbox.Core.Audio;
using Flipbox.Core.Session;
using Flipbox.Core.Tests;

namespace Flipbox.App.Tests;

/// <summary>The suggested loops' pictures, keys and filters, moving through them, matching the beat's key, and opening
/// the save folder.</summary>
public sealed class LoopListTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("flipbox-list").FullName;
    private readonly List<PreviewMix> _plays = new();
    private readonly List<string> _openedFolders = new();
    private Action<string>? _openFolder;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static readonly LoopSuggestion
        Calm = new(LoopLabel.DarkCalm, 2, 4, 0.9, 5, false), Calm2 = new(LoopLabel.DarkCalm, 8, 4, 0.86, 4, false),
        Loud = new(LoopLabel.FullLoud, 14, 4, 0.81, 3, false);

    private static readonly KeyResult FMinor = new(5, true, 1, true), GMajor = new(7, false, 1, true), Unclear = new(0, false, 0, false);

    /// <summary>A snapshot with these suggestions: bars 1-7 sound in F minor, bars 8-12 in G major, the rest in no key.</summary>
    private static SessionSnapshot With(SessionSnapshot snapshot, KeyResult songKey, params LoopSuggestion[] suggestions)
    {
        double[] minor = { 6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17 },
            major = { 6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88 };
        double[] In(double[] profile, int tonic) => Enumerable.Range(0, 12).Select(pc => profile[(pc - tonic + 12) % 12]).ToArray();
        var features = snapshot.Features.Select(f => f with
        {
            Chroma = f.Bar < 8 ? In(minor, 5) : f.Bar < 13 ? In(major, 7) : Enumerable.Repeat(1.0, 12).ToArray(),
        }).ToList();
        return snapshot with { SongKey = songKey, Suggestions = suggestions, Features = features };
    }

    private async Task LoadAsync(MainViewModel vm, AudioClip clip)
    {
        var song = Path.Combine(_dir, "song.wav");
        WavWriter.Write24(song, clip);
        await vm.LoadAsync(song);
        Assert.NotNull(vm.Session);
    }

    private static AudioClip Clicks() => TestSignals.ClickTrack(109.5, 3, 0.37, 40);

    /// <summary>A click track with <paramref name="suggestions"/> in the list, and F minor as the song's key unless given.</summary>
    private async Task<MainViewModel> Loaded(KeyResult? songKey = null, params LoopSuggestion[] suggestions)
    {
        var store = new SettingsStore(Path.Combine(_dir, "settings.json"));
        store.Save(AppSettings.Default with { OutputRoot = Path.Combine(_dir, "out") });
        var vm = new MainViewModel(store, work => { work(); return Task.CompletedTask; }, ui => ui(), () => new Player(_plays),
            folder => { _openedFolders.Add(folder); _openFolder?.Invoke(folder); });
        await LoadAsync(vm, Clicks());
        vm.Snapshot = With(vm.Snapshot!, songKey ?? FMinor, suggestions);
        return vm;
    }

    private static BeatKeyChoice Key(string name) => MainViewModel.BeatKeys.Single(k => k.Text == name);

    // --- The rows

    [Fact]
    public async Task Row_ShowsTheLoopsOwnKey()
    {
        var vm = await Loaded(null, Calm, Calm2, Loud);
        Assert.Equal(new[] { "Fmin", "Gmaj", "unclear" }, vm.SuggestionRows.Select(r => r.KeyText));
        Assert.Equal(new[] { "F minor", "G major", "key unclear" }, vm.SuggestionRows.Select(r => r.KeyName));
    }

    [Fact]
    public async Task Row_SaysWhereTheLoopStarts()
    {
        var vm = await Loaded(null, Calm);
        Assert.Equal("from 0:02", vm.SuggestionRows.Single().TimeText); // bar 2: 0.37 + 1.64 s
    }

    [Fact]
    public async Task Row_PicturesJustItsOwnBars_AsLoudAsTheyAreInTheSong()
    {
        var vm = await Loaded();
        var g = vm.Snapshot!.Grid;
        // Silent but for bars 8-11, which are half as loud as bar 20.
        int At(int bar) => (int)(g.BarStartSec(bar) * 44100);
        var samples = new float[40 * 44100];
        for (int i = At(8); i < At(12); i++) samples[i] = i % 2 == 0 ? 0.4f : -0.4f;
        for (int i = At(20); i < At(21); i++) samples[i] = i % 2 == 0 ? 0.8f : -0.8f;
        vm.Peaks = Controls.WaveformPeaks.Compute(new AudioClip(new[] { samples }, 44100));

        vm.Snapshot = With(vm.Snapshot, FMinor, Calm, Calm2);

        Assert.All(vm.SuggestionRows[0].Wave, h => Assert.Equal(0, h, 2));
        Assert.All(vm.SuggestionRows[1].Wave, h => Assert.InRange(h, 0.45, 0.55));
    }

    [Fact]
    public async Task PickingALoop_LightsItsRow_WithoutMakingNewRows()
    {
        var vm = await Loaded(null, Calm, Calm2);
        var rows = vm.SuggestionRows.ToList(); // new ones would take the keyboard focus away from the list
        vm.SelectSuggestion(Calm2);
        Assert.Equal(new[] { false, true }, vm.SuggestionRows.Select(r => r.IsSelected));
        vm.SelectSuggestion(Calm);
        Assert.Equal(new[] { true, false }, vm.SuggestionRows.Select(r => r.IsSelected));
        Assert.Equal(rows, vm.SuggestionRows);
        vm.SelectRange(20, 25);
        Assert.DoesNotContain(vm.SuggestionRows, r => r.IsSelected);
    }

    // --- The filters

    [Fact]
    public async Task Filter_ShowsOnlyThatKindOfLoop()
    {
        var vm = await Loaded(null, Calm, Calm2, Loud);
        Assert.Equal(LoopFilter.All, vm.LoopFilter);
        vm.LoopFilter = LoopFilter.Calm;
        Assert.Equal(new[] { Calm, Calm2 }, vm.SuggestionRows.Select(r => r.Suggestion));
        vm.LoopFilter = LoopFilter.Loud;
        Assert.Equal(new[] { Loud }, vm.SuggestionRows.Select(r => r.Suggestion));
        Assert.Equal("", vm.LoopListNote);
        vm.LoopFilter = LoopFilter.All;
        Assert.Equal(3, vm.SuggestionRows.Count);
    }

    [Fact]
    public async Task Filter_WithNothingToShow_SaysSo()
    {
        var vm = await Loaded(null, Calm);
        vm.LoopFilter = LoopFilter.Sparse;
        Assert.Empty(vm.SuggestionRows);
        Assert.Equal("No sparse loops in this song.", vm.LoopListNote);
        vm.Snapshot = With(vm.Snapshot!, FMinor);
        vm.LoopFilter = LoopFilter.All;
        Assert.Equal("No loops to suggest in this song. Drag on the waveform to pick your own.", vm.LoopListNote);
    }

    [Fact]
    public async Task Filter_KeepsTheSelection_AndLightsItAgain()
    {
        var vm = await Loaded(null, Calm, Loud);
        vm.SelectSuggestion(Calm);
        vm.LoopFilter = LoopFilter.Loud;
        Assert.Equal(2, vm.Selection!.StartBar);
        vm.LoopFilter = LoopFilter.All;
        Assert.True(vm.SuggestionRows[0].IsSelected);
    }

    [Fact]
    public async Task Filter_GoesBackToAll_ForANewSong()
    {
        var vm = await Loaded(null, Calm);
        vm.LoopFilter = LoopFilter.Sparse;
        await LoadAsync(vm, Clicks());
        Assert.Equal(LoopFilter.All, vm.LoopFilter);
    }

    // --- Moving through the list

    [Fact]
    public async Task Step_PlaysTheNextLoop_AndStopsAtTheEnds()
    {
        var vm = await Loaded(null, Calm, Calm2, Loud);
        Assert.Same(vm.SuggestionRows[0], vm.StepLoop(1)); // nothing picked yet: the first one
        Assert.True(vm.IsPreviewOn);
        Assert.Equal(2, vm.Selection!.StartBar);
        Assert.Single(_plays);

        vm.StepLoop(1);
        Assert.Equal(8, vm.Selection.StartBar);
        vm.StepLoop(1);
        Assert.Equal(14, vm.Selection.StartBar);
        int plays = _plays.Count;
        Assert.Null(vm.StepLoop(1)); // the last one goes on playing
        Assert.Equal(plays, _plays.Count);
        Assert.True(vm.IsPreviewOn);

        vm.StepLoop(-1);
        Assert.Equal(8, vm.Selection.StartBar);
    }

    [Fact]
    public async Task Step_StaysInsideTheFilter()
    {
        var vm = await Loaded(null, Calm, Loud, Calm2);
        vm.SelectSuggestion(Calm);
        vm.LoopFilter = LoopFilter.Calm;
        vm.StepLoop(1);
        Assert.Equal(Calm2, vm.SuggestionRows.Single(r => r.IsSelected).Suggestion);
    }

    [Fact]
    public async Task StepUp_FromYourOwnSelection_StartsAtTheBottom()
    {
        var vm = await Loaded(null, Calm, Calm2);
        vm.SelectRange(20, 25);
        vm.StepLoop(-1);
        Assert.Equal(8, vm.Selection!.StartBar);
    }

    [Fact]
    public async Task Step_WithNoLoops_DoesNothing()
    {
        var vm = await Loaded();
        Assert.Null(vm.StepLoop(1));
        Assert.Null(vm.Selection);
    }

    [Fact]
    public async Task TogglePreview_PlaysAndStops()
    {
        var vm = await Loaded(null, Calm);
        vm.TogglePreview(); // nothing to play yet
        Assert.False(vm.IsPreviewOn);
        vm.SelectSuggestion(Calm);
        vm.TogglePreview();
        Assert.True(vm.IsPreviewOn);
        vm.TogglePreview();
        Assert.False(vm.IsPreviewOn);
    }

    // --- My beat is in

    [Fact]
    public void BeatKeys_AreAnyKeyAndTheTwentyFourKeys()
    {
        Assert.Equal(25, MainViewModel.BeatKeys.Count);
        Assert.Equal(("Any key", null), (MainViewModel.BeatKeys[0].Text, MainViewModel.BeatKeys[0].Key));
        Assert.Equal(24, MainViewModel.BeatKeys.Skip(1).Select(k => k.Key!.Value.DisplayName).Distinct().Count());
    }

    [Fact]
    public async Task BeatKey_SetsThePitchByTheSmallestMove()
    {
        var vm = await Loaded(FMinor, Calm);
        Assert.Equal("Any key", vm.BeatKey.Text);
        Assert.False(vm.IsKeyMatched);
        vm.BeatKey = Key("G minor");
        Assert.Equal(2, vm.Pitch);
        Assert.True(vm.IsKeyMatched);
        Assert.Equal("", vm.BeatKeyNote);
        vm.BeatKey = Key("E minor");
        Assert.Equal(-1, vm.Pitch); // counted from the song's own key, not from where the last match left it
    }

    [Fact]
    public async Task BeatKey_BackToAnyKey_PutsThePitchBack()
    {
        var vm = await Loaded(FMinor);
        vm.BeatKey = Key("G minor");
        vm.BeatKey = Key("Any key");
        Assert.Equal(0, vm.Pitch);
        Assert.False(vm.IsKeyMatched);
    }

    [Fact]
    public async Task BeatKey_WithAnUnclearSongKey_SaysSo_AndLeavesThePitch()
    {
        var vm = await Loaded(Unclear, Calm);
        vm.Pitch = 1;
        vm.BeatKey = Key("G minor");
        Assert.Equal(1, vm.Pitch);
        Assert.False(vm.IsKeyMatched);
        Assert.Equal("The song’s key is unclear", vm.BeatKeyNote);
        vm.BeatKey = Key("Any key");
        Assert.Equal("", vm.BeatKeyNote);
        Assert.Equal(1, vm.Pitch); // it was never changed, so there is nothing to put back
    }

    [Fact]
    public async Task ChangingThePitchByHand_LetsGoOfTheKey_UnlessItStillMatches()
    {
        var vm = await Loaded(FMinor);
        vm.BeatKey = Key("G minor");
        vm.Pitch = -10; // an octave lower is still G minor
        Assert.Equal("G minor", vm.BeatKey.Text);
        vm.PitchUpCommand.Execute(null);
        Assert.Equal("Any key", vm.BeatKey.Text);
        Assert.Equal(-9, vm.Pitch); // what was set by hand stays
    }

    [Fact]
    public async Task BeatKey_IsKeptForTheNextSong()
    {
        var vm = await Loaded(FMinor);
        vm.BeatKey = Key("G minor");
        await LoadAsync(vm, Clicks()); // a click track has no clear key
        Assert.False(vm.Snapshot!.SongKey.Clear);
        Assert.Equal(("G minor", 0), (vm.BeatKey.Text, vm.Pitch));
        Assert.Equal("The song’s key is unclear", vm.BeatKeyNote);
        vm.Snapshot = With(vm.Snapshot, new KeyResult(4, true, 1, true)); // E minor
        Assert.Equal(("G minor", 3, ""), (vm.BeatKey.Text, vm.Pitch, vm.BeatKeyNote));
    }

    [Fact]
    public async Task BeatKey_IsHeardAtOnce()
    {
        var vm = await Loaded(FMinor, Calm);
        vm.StepLoop(1);
        vm.BeatKey = Key("G minor");
        Assert.Equal(2, _plays.Count);
    }

    // --- Open folder

    [Fact]
    public async Task OpenFolder_OpensTheSaveFolder_EvenBeforeTheFirstSave()
    {
        var vm = await Loaded();
        Assert.False(Directory.Exists(vm.OutputRoot));
        vm.OpenOutputFolderCommand.Execute(null);
        Assert.Equal(new[] { vm.OutputRoot }, _openedFolders);
        Assert.True(Directory.Exists(vm.OutputRoot));
    }

    [Fact]
    public async Task OpenFolder_ThatCantBeOpened_SaysWhy()
    {
        var vm = await Loaded();
        _openFolder = _ => throw new System.ComponentModel.Win32Exception("No program for it.");
        vm.OpenOutputFolderCommand.Execute(null);
        Assert.Equal($"Couldn't open {vm.OutputRoot}: No program for it.", vm.ErrorMessage);

        var file = Path.Combine(_dir, "file.exe"); // never something to run
        File.WriteAllText(file, "");
        vm.SetOutputRoot(file);
        _openedFolders.Clear();
        vm.OpenOutputFolderCommand.Execute(null);
        Assert.Empty(_openedFolders);
        Assert.StartsWith($"Couldn't open {file}: ", vm.ErrorMessage);
    }

    private sealed class Player(List<PreviewMix> plays) : ILoopPlayer
    {
        public double Progress => 0;
        public event EventHandler<Exception>? Failed { add { } remove { } }
        public void Play(PreviewMix mix) => plays.Add(mix);
        public void Stop() { }
        public void Dispose() { }
    }
}
