using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Flipbox.App.Controls;
using Flipbox.App.Services;
using Flipbox.App.ViewModels;
using Flipbox.Core.Analysis;
using Flipbox.Core.Audio;
using Flipbox.Core.Tests;

namespace Flipbox.App.Tests;

/// <summary>Opens the real window. WPF allows one Application per process, so it lives on one UI thread shared by
/// every test in this class. It's a plain Application with Flipbox's theme: Flipbox's own would also start the app, with
/// the settings of whoever runs the tests.</summary>
public sealed class WindowTests : IClassFixture<WindowTests.Ui>, IDisposable
{
    public sealed class Ui : IDisposable
    {
        private readonly Dispatcher _dispatcher;

        public Ui()
        {
            using var ready = new ManualResetEventSlim();
            Dispatcher? dispatcher = null;
            var thread = new Thread(() =>
            {
                new Application
                {
                    ShutdownMode = ShutdownMode.OnExplicitShutdown,
                    Resources = new ResourceDictionary { Source = new Uri("pack://application:,,,/Flipbox;component/Theme.xaml") },
                };
                dispatcher = Dispatcher.CurrentDispatcher;
                ready.Set();
                Dispatcher.Run();
            }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            ready.Wait();
            _dispatcher = dispatcher!;
        }

        public void Run(Action test) => _dispatcher.Invoke(test);
        public void Dispose() => _dispatcher.InvokeShutdown();
    }

    private sealed class BindingErrors : TraceListener
    {
        public List<string> Messages { get; } = new();
        public override void Write(string? message) { }
        public override void WriteLine(string? message) => Messages.Add(message ?? "");
    }

    private sealed class SilentPlayer : ILoopPlayer
    {
        public double Progress => 0.5;
        public event EventHandler<Exception>? Failed { add { } remove { } }
        public void Play(PreviewMix mix) { }
        public void Stop() { }
        public void Dispose() { }
    }

    private readonly Ui _ui;
    private readonly string _dir = Directory.CreateTempSubdirectory("flipbox-window").FullName;

    public WindowTests(Ui ui) => _ui = ui;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>The window with <paramref name="clip"/> open and its first suggested loop (or first bars) selected.</summary>
    private (MainWindow Window, MainViewModel Vm) Open(AudioClip clip)
    {
        var store = new SettingsStore(Path.Combine(_dir, "settings.json"));
        store.Save(AppSettings.Default with { OutputRoot = Path.Combine(_dir, "out") });
        // Everything inline, so each command has finished when it returns.
        var vm = new MainViewModel(store, work => { work(); return Task.CompletedTask; }, ui => ui(), () => new SilentPlayer());
        var window = new MainWindow(vm) { ShowActivated = false };
        window.Show();
        var song = Path.Combine(_dir, "song.wav");
        WavWriter.Write24(song, clip);
        vm.LoadAsync(song).GetAwaiter().GetResult();
        var grid = vm.Session!.Grid;
        vm.SelectRange(grid.BarStartSec(5), grid.BarStartSec(13));
        return (window, vm);
    }

    private static void Layout(Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); // data bindings and rendering
    }

    [Theory]
    [InlineData("BodyFont", 500, "sofiasans-medium.ttf")]
    [InlineData("BodyFont", 600, "sofiasans-semibold.ttf")]
    [InlineData("DisplayFont", 600, "sofiasanscondensed-semibold.ttf")]
    [InlineData("DisplayFont", 700, "sofiasanscondensed-bold.ttf")]
    public void Text_UsesThePackedFonts(string key, int weight, string file) => _ui.Run(() =>
    {
        var typeface = new Typeface((FontFamily)Application.Current.Resources[key], FontStyles.Normal,
            FontWeight.FromOpenTypeWeight(weight), FontStretches.Normal);
        Assert.True(typeface.TryGetGlyphTypeface(out var glyphs));
        Assert.EndsWith(file, glyphs.FontUri.ToString().ToLowerInvariant());
    });

    [Fact]
    public void EveryPartOfTheWindow_FindsItsData() => _ui.Run(() =>
    {
        var errors = new BindingErrors();
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
        PresentationTraceSources.DataBindingSource.Listeners.Add(errors);
        try
        {
            var (window, vm) = OpenWithLoops();
            vm.BeatKey = MainViewModel.BeatKeys[1];
            Layout(window);
            vm.PlayPreviewCommand.Execute(null);
            vm.SaveLoopCommand.Execute(null);
            ((ToggleButton)window.FindName("EditToggle")).IsChecked = true;
            Layout(window);
            Assert.Single(vm.Tiles);
            window.Close();
        }
        finally { PresentationTraceSources.DataBindingSource.Listeners.Remove(errors); }
        Assert.Empty(errors.Messages);
    });

    [Fact]
    public void EditGrid_ShowsTheBarLines_AndHidesThemAgain() => _ui.Run(() =>
    {
        var (window, _) = Open(TestSignals.ClickTrack(109.5, 3, 0.37, 60));
        var toggle = (ToggleButton)window.FindName("EditToggle");
        var waveform = (WaveformView)window.FindName("Waveform");
        Layout(window);
        Assert.False(waveform.ShowGrid);
        toggle.IsChecked = true;
        Layout(window);
        Assert.True(waveform.ShowGrid);
        window.Close();
    });

    /// <summary>Lets the window draw <paramref name="frames"/> frames: they only come while messages are handled.</summary>
    private static void Draw(Window window, int frames = 5)
    {
        var wait = new DispatcherFrame();
        TimeSpan? last = null;
        void OnFrame(object? sender, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime;
            if (now == last) return; // the same frame again
            last = now;
            if (--frames <= 0) wait.Continue = false;
        }
        var timeout = new DispatcherTimer(TimeSpan.FromSeconds(20), DispatcherPriority.Send, (_, _) => wait.Continue = false, window.Dispatcher);
        CompositionTarget.Rendering += OnFrame;
        Dispatcher.PushFrame(wait);
        CompositionTarget.Rendering -= OnFrame;
        timeout.Stop();
        Assert.True(frames <= 0, "The window did not draw.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // Windows' "Animation effects" setting is off
    public void Record_TurnsWhileTheLoopPlays_AndStaysWhereItStopped(bool animations) => _ui.Run(() =>
    {
        var (window, vm) = Open(TestSignals.ClickTrack(109.5, 3, 0.37, 60));
        window.RecordTurns = animations;
        var playing = (RecordView)window.FindName("PlayingRecord");
        var stopped = (RecordView)window.FindName("StoppedRecord");
        Draw(window);
        Assert.Equal(0, playing.Angle);

        vm.PlayPreviewCommand.Execute(null);
        Draw(window);
        Assert.Equal(animations, playing.Angle > 0);
        Assert.Equal(0.5, playing.Progress); // the ring follows the loop either way

        vm.StopPreviewCommand.Execute(null);
        double angle = playing.Angle;
        Draw(window);
        Assert.Equal(angle, playing.Angle);
        Assert.Equal(angle, stopped.Angle);
        window.Close();
    });

    /// <summary>The window with two suggested loops in its list (bars 2-5 and 8-11) and nothing selected from it.</summary>
    private (MainWindow Window, MainViewModel Vm) OpenWithLoops()
    {
        var (window, vm) = Open(TestSignals.ClickTrack(109.5, 3, 0.37, 60));
        vm.Snapshot = vm.Snapshot! with
        {
            SongKey = new KeyResult(5, true, 1, true),
            Suggestions = new LoopSuggestion[] { new(LoopLabel.DarkCalm, 2, 4, 0.9, 5, false), new(LoopLabel.FullLoud, 8, 4, 0.6, 1, true) },
        };
        Layout(window);
        return (window, vm);
    }

    /// <summary>Presses a key with the keyboard on <paramref name="on"/>; true when the window took it.</summary>
    private static bool Press(Window window, Key key, UIElement? on = null)
    {
        var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        (on ?? window).RaiseEvent(e);
        return e.Handled;
    }

    [Fact]
    public void SpaceBar_PlaysAndStops() => _ui.Run(() =>
    {
        var (window, vm) = OpenWithLoops();
        Assert.True(Press(window, Key.Space));
        Assert.True(vm.IsPreviewOn);
        Assert.True(Press(window, Key.Space, (ToggleButton)window.FindName("EditToggle"))); // wherever the keyboard is
        Assert.False(vm.IsPreviewOn);
        Assert.False(((ToggleButton)window.FindName("EditToggle")).IsChecked);
        window.Close();
    });

    [Fact]
    public void SpaceBar_WhileTypingAStretchTempo_UsesIt() => _ui.Run(() =>
    {
        var (window, vm) = OpenWithLoops();
        var box = (TextBox)window.FindName("StretchBox");
        box.Text = "150";
        Press(window, Key.Space, box);
        Assert.Equal(150, vm.StretchTarget);
        Assert.Equal("150", box.Text);
        Assert.True(vm.IsPreviewOn);
        window.Close();
    });

    [Fact]
    public void ArrowKeys_PlayTheNextAndPreviousLoop() => _ui.Run(() =>
    {
        var (window, vm) = OpenWithLoops();
        Assert.True(Press(window, Key.Down));
        Assert.Equal(2, vm.Selection!.StartBar);
        Assert.True(vm.IsPreviewOn);
        Press(window, Key.Down);
        Assert.Equal(8, vm.Selection.StartBar);
        Press(window, Key.Up);
        Assert.Equal(2, vm.Selection.StartBar);
        window.Close();
    });

    [Fact]
    public void ArrowKeys_TakeTheKeyboardAlong_WhenItIsOnTheList() => _ui.Run(() =>
    {
        var (window, vm) = OpenWithLoops();
        var rows = (ItemsControl)window.FindName("LoopRows");
        Button Line(int i) => Descendants(rows.ItemContainerGenerator.ContainerFromIndex(i)).OfType<Button>().First();
        vm.SelectSuggestion(vm.SuggestionRows[0].Suggestion);
        Keyboard.Focus(Line(0));
        Assert.True(Line(0).IsKeyboardFocused);
        Press(window, Key.Down, Line(0));
        Assert.True(Line(1).IsKeyboardFocused); // or Enter would pick the loop above
        window.Close();
    });

    [Fact]
    public void Enter_StillPressesTheButtonTheKeyboardIsOn() => _ui.Run(() =>
    {
        var (window, _) = OpenWithLoops();
        var edit = (ToggleButton)window.FindName("EditToggle");
        Assert.False(Press(window, Key.Enter, edit));
        edit.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
        Assert.True(edit.IsChecked);
        window.Close();
    });

    [Fact]
    public void Keys_AreLeftAlone_WhileTheKeyMenuIsOpen() => _ui.Run(() =>
    {
        var (window, vm) = OpenWithLoops();
        var menu = (ComboBox)window.FindName("BeatKeyBox");
        menu.IsDropDownOpen = true;
        Assert.False(Press(window, Key.Down, menu));
        Assert.False(Press(window, Key.Space, menu));
        Assert.False(vm.IsPreviewOn);
        menu.IsDropDownOpen = false;
        window.Close();
    });

    [Fact]
    public void KeyMenu_SetsThePitch() => _ui.Run(() =>
    {
        var (window, vm) = OpenWithLoops();
        var menu = (ComboBox)window.FindName("BeatKeyBox");
        Assert.Equal(25, menu.Items.Count);
        string Shown() { Layout(window); return string.Concat(Descendants(menu).OfType<TextBlock>().Select(t => t.Text)); }
        Assert.Equal("Any key", Shown());
        menu.SelectedItem = MainViewModel.BeatKeys.Single(k => k.Text == "G minor");
        Assert.Equal("G minor", Shown());
        Assert.Equal(2, vm.Pitch);
        vm.PitchUpCommand.Execute(null);
        Layout(window);
        Assert.Equal("Any key", ((BeatKeyChoice)menu.SelectedItem).Text);
        window.Close();
    });

    [Fact]
    public void Filters_AreButtonsOverTheList() => _ui.Run(() =>
    {
        var (window, vm) = OpenWithLoops();
        var chips = Descendants((DependencyObject)window.Content).OfType<RadioButton>().Where(b => b.GroupName == "LoopFilter").ToList();
        Assert.Equal(new object[] { "All", "Calm", "Loud", "Sparse" }, chips.Select(c => c.Content));
        Assert.True(chips[0].IsChecked);
        chips[2].IsChecked = true;
        Assert.Equal(LoopFilter.Loud, vm.LoopFilter);
        Assert.False(chips[0].IsChecked);
        Layout(window);
        Assert.Single(Descendants((DependencyObject)window.Content).OfType<LoopWave>());
        window.Close();
    });

    [Fact]
    public void ScrollingOverTheWaveform_ZoomsIt() => _ui.Run(() =>
    {
        var (window, _) = OpenWithLoops();
        var waveform = (WaveformView)window.FindName("Waveform");
        var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, 120) { RoutedEvent = Mouse.MouseWheelEvent };
        waveform.RaiseEvent(wheel);
        Assert.True(wheel.Handled); // or the page would scroll as well
        Assert.True(waveform.VisibleEndSec - waveform.VisibleStartSec < 59);
        window.Close();
    });

    [Theory]
    [InlineData(1120, 830, false)]
    [InlineData(720, 560, true)]
    public void NothingIsCutOffSideways(double width, double height, bool narrow) => _ui.Run(() =>
    {
        var (window, vm) = OpenWithLoops();
        // Enough loops for both scroll bars, each with the longest words a row can have.
        vm.Snapshot = vm.Snapshot! with { Suggestions = Enumerable.Range(2, 9).Select(bar => new LoopSuggestion(LoopLabel.DarkCalm, bar, 8, 0.6, 1, true)).ToList() };
        vm.SaveLoopCommand.Execute(null);
        ((ToggleButton)window.FindName("EditToggle")).IsChecked = true;
        (window.Width, window.Height) = (width, height);
        Layout(window);

        Assert.Equal(narrow, window.IsNarrow);
        var content = (FrameworkElement)window.Content;
        var buttons = Descendants(content).OfType<ButtonBase>().Where(b => b.IsVisible && b is not RepeatButton).ToList();
        Assert.True(buttons.Count > 20);
        foreach (var button in buttons)
        {
            var box = button.TransformToAncestor(content).TransformBounds(new Rect(button.RenderSize));
            Assert.True(box.Left >= 0 && box.Right <= content.ActualWidth + 0.5,
                $"{button.Content} spans {box.Left:0}–{box.Right:0} of {content.ActualWidth:0}");
        }
        var words = Descendants((ItemsControl)window.FindName("LoopRows")).OfType<TextBlock>().Where(t => t.IsVisible).ToList();
        Assert.Contains(words, t => t.Text == "weak seam");
        Assert.All(words, t => Assert.True(LayoutInformation.GetLayoutClip(t) is null, $"\"{t.Text}\" is cut off"));
        window.Close();
    });

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var below in Descendants(child)) yield return below;
        }
    }
}
