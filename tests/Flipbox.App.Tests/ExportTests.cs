using Flipbox.App.Services;
using Flipbox.App.ViewModels;
using Flipbox.Core.Analysis;
using Flipbox.Core.Audio;
using Flipbox.Core.Export;
using Flipbox.Core.Tests;

namespace Flipbox.App.Tests;

public sealed class ExportTests : IDisposable
{
    private readonly List<string> _temp = new();
    private readonly List<string> _dirs = new();
    private string _settingsPath = "";

    public void Dispose()
    {
        foreach (var p in _temp) File.Delete(p);
        foreach (var d in _dirs.Where(Directory.Exists)) Directory.Delete(d, recursive: true);
    }

    private string TempPath(string ext)
    {
        var p = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ext);
        _temp.Add(p);
        return p;
    }

    private string TempDir()
    {
        var d = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        _dirs.Add(d);
        return d;
    }

    private static Task Inline(Action work)
    {
        try { work(); return Task.CompletedTask; }
        catch (Exception e) { return Task.FromException(e); }
    }

    private async Task<MainViewModel> LoadedClip(AudioClip clip, string outputRoot)
    {
        var settings = _settingsPath = TempPath(".json");
        new SettingsStore(settings).Save(AppSettings.Default with { OutputRoot = outputRoot });
        var song = TempPath(".wav");
        WavWriter.Write24(song, clip);
        var vm = new MainViewModel(new SettingsStore(settings), Inline, ui => ui(), () => new NullPlayer());
        await vm.LoadAsync(song);
        Assert.NotNull(vm.Session);
        return vm;
    }

    private Task<MainViewModel> Loaded(double bpm, int beatsPerBar, string outputRoot) =>
        LoadedClip(TestSignals.ClickTrack(bpm, beatsPerBar, 0.37, 60), outputRoot);

    [Fact]
    public async Task SaveLoop_WritesNamedFileAndTile()
    {
        var root = TempDir();
        var vm = await Loaded(109.5, 3, outputRoot: root); var g = vm.Session!.Grid;
        vm.SelectRange(g.BarStartSec(5), g.BarStartSec(13));
        var busy = new List<bool>();
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.IsBusy)) busy.Add(vm.IsBusy); };

        vm.SaveLoopCommand.Execute(null);

        var tile = Assert.Single(vm.Tiles);
        var path = Assert.Single(tile.Paths);
        Assert.True(File.Exists(path));
        var name = Path.GetFileName(path);
        Assert.StartsWith(FileNamer.Sanitize(vm.Session.SongName) + " - custom 8 bars ", name);
        Assert.Contains($" {CleanTempoCalculator.FormatBpm(vm.ChosenClean!.Bpm)}bpm ", name);
        Assert.Matches(@" - custom 8 bars [0-9.]+bpm .*\[clean\]\.wav$", name);
        Assert.Equal(Path.Combine(root, FileNamer.Sanitize(vm.Session.SongName)), Path.GetDirectoryName(path));
        Assert.Equal(new[] { true, false }, busy);
        Assert.Equal("", vm.ErrorMessage);

        // The file is the loop exactly as rendered: 8 FL bars at the clean tempo, 24-bit stereo.
        var saved = AudioLoader.Load(path);
        Assert.Equal(vm.RenderCurrent()!.Audio.Length, saved.Length);
        Assert.Equal(2, saved.ChannelCount);
    }

    [Fact]
    public async Task SaveLoop_SirAlonneLikeTempo_IsNamedAndCutAtWhole146()
    {
        var root = TempDir();
        var vm = await LoadedClip(TestSignals.ClickTrack(109.494, 3, 0.37, 60), root); var g = vm.Session!.Grid;
        Assert.Equal(146.0, vm.ChosenClean!.Bpm);
        vm.SelectRange(g.BarStartSec(5), g.BarStartSec(13));
        Assert.Contains("8 FL bars at 146 BPM", vm.SelectionText);
        Assert.Equal("146", vm.CleanTempoRows.Single(r => r.Tempo.Primary).Text);

        vm.SaveLoopCommand.Execute(null);

        var name = Path.GetFileName(Assert.Single(Assert.Single(vm.Tiles).Paths));
        Assert.Contains(" 8 bars 146bpm ", name);
        var saved = AudioLoader.Load(Path.Combine(root, FileNamer.Sanitize(vm.Session.SongName), name));
        Assert.Equal((int)Math.Round(8 * 240 / 146.0 * saved.SampleRate), saved.Length);
    }

    [Fact]
    public async Task SaveChops_Beat_WritesNumberedFiles()
    {
        var root = TempDir();
        var vm = await Loaded(109.5, 3, outputRoot: root); var g = vm.Session!.Grid;
        vm.SelectRange(g.BarStartSec(5), g.BarStartSec(9)); // 4 bars of 3 beats

        vm.SaveChopsCommand.Execute(ChopMode.Beat);

        var tile = Assert.Single(vm.Tiles);
        Assert.Equal(12, tile.Paths.Count);
        Assert.Equal(Enumerable.Range(1, 12).Select(i => $"{i:00}.wav"), tile.Paths.Select(Path.GetFileName));
        Assert.All(tile.Paths, p => Assert.True(File.Exists(p)));
        var folder = Path.GetFileName(Path.GetDirectoryName(tile.Paths[0]))!;
        Assert.Matches(@" - custom chops \(beat\) 146bpm from 0m[0-9]{2}s \[clean\]$", folder);
        Assert.Equal(FileNamer.ChopFolderName(vm.Session.SongName, LoopLabel.Custom, ChopMode.Beat,
            vm.ChosenClean!.Bpm, false, 0, g.BarStartSec(5)), folder);
    }

    /// <summary>Regression: the folder name had no tempo or pitch, so the second set replaced the first.</summary>
    [Fact]
    public async Task SaveChops_AtAnotherPitchOrTempo_KeepsEverySet()
    {
        var vm = await Loaded(109.5, 3, outputRoot: TempDir()); var g = vm.Session!.Grid;
        vm.SelectRange(g.BarStartSec(5), g.BarStartSec(9));

        vm.SaveChopsCommand.Execute(ChopMode.Beat);
        vm.Pitch = 3;
        vm.SaveChopsCommand.Execute(ChopMode.Beat);
        vm.Pitch = -2;
        vm.UseStretch = true;
        vm.StretchTarget = 150;
        vm.SaveChopsCommand.Execute(ChopMode.Beat);
        vm.SaveChopsCommand.Execute(ChopMode.Beat); // the same again: no new set

        Assert.Equal("", vm.ErrorMessage);
        Assert.Equal(3, vm.Tiles.Count);
        Assert.All(vm.Tiles, t => Assert.All(t.Paths, p => Assert.True(File.Exists(p))));
        var folders = vm.Tiles.Select(t => Path.GetFileName(Path.GetDirectoryName(t.Paths[0]))!).ToList();
        Assert.Matches(@" - custom chops \(beat\) 150bpm from 0m[0-9]{2}s \[stretched -2st\]$", folders[0]);
        Assert.Matches(@" - custom chops \(beat\) 146bpm from 0m[0-9]{2}s \[clean \+3st\]$", folders[1]);
        Assert.Matches(@" - custom chops \(beat\) 146bpm from 0m[0-9]{2}s \[clean\]$", folders[2]);
        // A tile cuts off long text, so what tells the sets apart comes first.
        Assert.Matches("^12 beats · 150bpm -2st · from 0m[0-9]{2}s$", vm.Tiles[0].Title);
        Assert.Matches(@"^12 beats · 146bpm \+3st · from 0m[0-9]{2}s$", vm.Tiles[1].Title);
        Assert.Matches("^12 beats · 146bpm · from 0m[0-9]{2}s$", vm.Tiles[2].Title);
    }

    /// <summary>Regression: a chop open in another program stopped the save halfway, with the set half new and half old
    /// and only "Access to the path is denied." to go by.</summary>
    [Fact]
    public async Task SaveChops_AChopIsOpenElsewhere_ChangesNothing_AndSaysWhichOne()
    {
        var vm = await Loaded(109.5, 3, outputRoot: TempDir()); var g = vm.Session!.Grid;
        vm.ChopMode = ChopMode.Beat;
        vm.SelectRange(g.BarStartSec(5), g.BarStartSec(9));
        vm.SaveChopsCommand.Execute(ChopMode.Beat);
        var tile = vm.Tiles.Single();
        var before = tile.Paths.Select(File.ReadAllBytes).ToList();
        vm.ToggleLeftOut(vm.Pads[0]); // every file after the first gets the next chop

        using (new FileStream(tile.Paths[3], FileMode.Open, FileAccess.Read, FileShare.Read))
            vm.SaveChopsCommand.Execute(ChopMode.Beat);

        Assert.Equal("Couldn't save the chops: 04.wav is open in another program, so your earlier chops were left as they "
                     + "were. Close it there, then save again.", vm.ErrorMessage);
        Assert.Equal(before, tile.Paths.Select(File.ReadAllBytes));
        Assert.Same(tile, vm.Tiles.Single());

        vm.SaveChopsCommand.Execute(ChopMode.Beat); // closed there
        Assert.Equal("", vm.ErrorMessage);
        Assert.Equal(11, vm.Tiles.Single().Paths.Count);
        Assert.Equal(11, Directory.GetFiles(Path.GetDirectoryName(tile.Paths[0])!).Length);
        Assert.Empty(Directory.GetDirectories(Path.GetDirectoryName(Path.GetDirectoryName(tile.Paths[0]))!, "~flipbox-*"));
    }

    [Fact]
    public async Task SaveLoop_Stretched_NamesTheTargetTempo_AndTiles_NewestFirst()
    {
        var vm = await Loaded(109.5, 3, outputRoot: TempDir()); var g = vm.Session!.Grid;
        vm.SelectRange(g.BarStartSec(5), g.BarStartSec(9));
        vm.SaveLoopCommand.Execute(null);
        vm.UseStretch = true;
        vm.StretchTarget = 150;

        vm.SaveLoopCommand.Execute(null);

        Assert.Equal(2, vm.Tiles.Count);
        var name = Path.GetFileName(vm.Tiles[0].Paths.Single());
        Assert.Matches(@" - custom 4 bars 150bpm .*\[stretched\]\.wav$", name); // FL bars from the clean base
        Assert.EndsWith("[clean].wav", vm.Tiles[1].Paths.Single());
    }

    [Fact]
    public async Task Tiles_CannotBeDragged_WhileASaveRuns()
    {
        var vm = await Loaded(109.5, 3, outputRoot: TempDir()); var g = vm.Session!.Grid;
        vm.SelectRange(g.BarStartSec(5), g.BarStartSec(9));
        vm.SaveLoopCommand.Execute(null);
        Assert.True(vm.CanDragTiles);
        var seen = new List<(bool Busy, bool CanDrag)>();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.CanDragTiles)) seen.Add((vm.IsBusy, vm.CanDragTiles));
        };

        vm.SaveChopsCommand.Execute(ChopMode.Beat); // rewrites files while the loop's tile is on show

        Assert.Equal(new[] { (true, false), (false, true) }, seen);
        Assert.True(vm.CanDragTiles);
    }

    [Fact]
    public void RenderErrorText_MissingSoundTouch_SaysWhichFile()
    {
        // The published app, with SoundTouch.Net.dll removed, showed "Couldn't save the loop: " and nothing more: the
        // runtime's exception had an empty Message. Only its FileName says which assembly is missing.
        var missing = new FileNotFoundException("",
            "SoundTouch.Net, Version=2.3.0.0, Culture=neutral, PublicKeyToken=fd94608088498f78");
        Assert.Contains("SoundTouch.Net.dll", MainViewModel.RenderErrorText(missing));
        Assert.Contains("SoundTouch.Net.dll", MainViewModel.RenderErrorText(
            new FileLoadException("", "SoundTouch.Net, Version=9.0.0.0")));

        Assert.Equal("Disk full", MainViewModel.RenderErrorText(new IOException("Disk full")));
        Assert.Equal("FileNotFoundException", MainViewModel.RenderErrorText(new FileNotFoundException("", "other.dll")));
    }

    /// <summary>Regression: two different sections with the same label and length used to get the same loop
    /// name and chop folder, so the second save overwrote the first loop, deleted the first chop set and dropped
    /// its tile.</summary>
    [Fact]
    public async Task Save_TwoDifferentSelections_SameLabelAndLength_KeepBoth()
    {
        var vm = await Loaded(109.5, 3, outputRoot: TempDir()); var g = vm.Session!.Grid;
        vm.SelectRange(g.BarStartSec(5), g.BarStartSec(9));
        vm.SaveLoopCommand.Execute(null);
        vm.SaveChopsCommand.Execute(ChopMode.Beat);
        vm.SelectRange(g.BarStartSec(13), g.BarStartSec(17));
        vm.SaveLoopCommand.Execute(null);
        vm.SaveChopsCommand.Execute(ChopMode.Beat);

        Assert.Equal("", vm.ErrorMessage);
        Assert.Equal(4, vm.Tiles.Count);
        var loops = vm.Tiles.Where(t => t.Paths.Count == 1).Select(t => t.Paths[0]).ToList();
        Assert.Equal(2, loops.Count);
        Assert.NotEqual(loops[0], loops[1]);
        Assert.All(loops, p => Assert.True(File.Exists(p)));
        Assert.All(loops, p => Assert.Matches(@" - custom 4 bars 146bpm .*from 0m[0-9]{2}s \[clean\]\.wav$", Path.GetFileName(p)));

        var sets = vm.Tiles.Where(t => t.Paths.Count > 1).ToList();
        Assert.Equal(2, sets.Count);
        var folders = sets.Select(t => Path.GetDirectoryName(t.Paths[0])!).ToList();
        Assert.NotEqual(folders[0], folders[1]);
        foreach (var (set, folder) in sets.Zip(folders))
        {
            Assert.Equal(12, set.Paths.Count);
            Assert.All(set.Paths, p => Assert.True(File.Exists(p)));
            Assert.Equal(12, Directory.GetFiles(folder, "*.wav").Length);
        }
    }

    [Fact]
    public async Task Save_NothingFitsBeforeTheSongsEnd_SaysSo_AndWritesNothing()
    {
        var root = TempDir();
        var vm = await Loaded(109.5, 3, outputRoot: root);
        vm.ChosenClean = vm.Session!.CleanTempos.Single(t => Math.Abs(t.Bpm - 73) < 0.1);
        var g = vm.Session.Grid;
        int last = g.BarCount(vm.Session.Clip.DurationSec);
        vm.SelectRange(g.BarStartSec(last) + 0.1, g.BarStartSec(last) + 0.1);

        vm.SaveLoopCommand.Execute(null);
        Assert.Contains("end of the song", vm.ErrorMessage);
        Assert.DoesNotContain("extends past", vm.ErrorMessage);
        vm.SaveChopsCommand.Execute(ChopMode.Bar);
        Assert.Contains("end of the song", vm.ErrorMessage);

        Assert.Empty(vm.Tiles);
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public async Task SaveLoop_SameFileAgain_ReplacesItsTile()
    {
        var vm = await Loaded(109.5, 3, outputRoot: TempDir()); var g = vm.Session!.Grid;
        vm.SelectRange(g.BarStartSec(5), g.BarStartSec(9));
        vm.SaveLoopCommand.Execute(null);
        vm.SaveLoopCommand.Execute(null);
        Assert.Single(vm.Tiles);
    }

    /// <summary>The 109.5 BPM 3/4 clicks over a held C major chord: all 12 pitch classes, each as loud as the
    /// Krumhansl major profile weights it above its quietest note, so the key is clear (and the song has suggestions).</summary>
    private Task<MainViewModel> LoadedInCMajor(string outputRoot)
    {
        double[] profile = { 6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88 };
        var clicks = TestSignals.ClickTrack(109.5, 3, 0.37, 30);
        var tones = profile.Select((w, pc) => TestSignals.Sine(261.63 * Math.Pow(2, pc / 12.0), 0.025 * (w - 2.23), 30))
            .ToArray();
        var mixed = new AudioClip(clicks.Channels.Select((ch, c) =>
            ch.Select((x, i) => x + tones.Sum(t => t.Channels[c][i])).ToArray()).ToArray(), clicks.SampleRate);
        return LoadedClip(mixed, outputRoot);
    }

    [Fact]
    public async Task SaveLoop_FromASuggestion_UsesItsLabel()
    {
        var vm = await LoadedInCMajor(TempDir());
        var s = vm.Snapshot!.Suggestions.First();
        vm.SelectSuggestion(s);

        vm.SaveLoopCommand.Execute(null);

        Assert.Contains($" - {FileNamer.LabelText(s.Label)} ", Path.GetFileName(vm.Tiles.Single().Paths.Single()));
    }

    [Fact]
    public async Task SaveLoop_KeyOfTheSelection_TransposedByPitch()
    {
        var vm = await LoadedInCMajor(TempDir()); var g = vm.Session!.Grid;
        vm.SelectRange(g.BarStartSec(5), g.BarStartSec(9));
        var key = vm.Snapshot!.KeyFor(5, 4);
        Assert.Equal((0, false, true), (key.Tonic, key.Minor, key.Clear)); // C major
        vm.Pitch = 2;

        vm.SaveLoopCommand.Execute(null);

        var expected = FileNamer.LoopFileName(vm.Session.SongName, LoopLabel.Custom, 4, vm.ChosenClean!.Bpm,
            key.Transposed(2), false, 2, g.BarStartSec(5));
        Assert.Equal(expected, Path.GetFileName(vm.Tiles.Single().Paths.Single()));
        Assert.Matches(@" Dmaj from 0m[0-9]{2}s \[clean \+2st\]\.wav$", expected);
    }

    [Fact]
    public async Task Save_WithoutASelection_CannotRun()
    {
        var vm = await Loaded(109.5, 3, outputRoot: TempDir());
        Assert.False(vm.SaveLoopCommand.CanExecute(null));
        Assert.False(vm.SaveChopsCommand.CanExecute(ChopMode.Beat));
        var g = vm.Session!.Grid;
        vm.SelectRange(g.BarStartSec(5), g.BarStartSec(9));
        Assert.True(vm.SaveLoopCommand.CanExecute(null));
        Assert.True(vm.SaveChopsCommand.CanExecute(ChopMode.Bar));
    }

    [Fact]
    public async Task Save_IntoAnUnwritableFolder_ShowsTheError()
    {
        var blocker = TempPath(".txt"); // a file where the output folder should be
        File.WriteAllText(blocker, "not a folder");
        var vm = await Loaded(109.5, 3, outputRoot: blocker); var g = vm.Session!.Grid;
        vm.SelectRange(g.BarStartSec(5), g.BarStartSec(9));

        vm.SaveLoopCommand.Execute(null);

        Assert.StartsWith("Couldn't save the loop: ", vm.ErrorMessage);
        Assert.Empty(vm.Tiles);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task SetOutputRoot_IsUsedAndRemembered()
    {
        var vm = await Loaded(109.5, 3, outputRoot: TempDir());
        var other = TempDir();

        vm.SetOutputRoot(other);

        Assert.Equal(other, vm.OutputRoot);
        Assert.Equal(other, new SettingsStore(_settingsPath).Load().OutputRoot);
        var g = vm.Session!.Grid;
        vm.SelectRange(g.BarStartSec(5), g.BarStartSec(9));
        vm.SaveLoopCommand.Execute(null);
        Assert.StartsWith(other, vm.Tiles.Single().Paths.Single());
    }

    private sealed class NullPlayer : ILoopPlayer
    {
        public double Progress => 0;
        public event EventHandler<Exception>? Failed { add { } remove { } }
        public void Play(PreviewMix mix) { }
        public void Stop() { }
        public void Dispose() { }
    }
}
