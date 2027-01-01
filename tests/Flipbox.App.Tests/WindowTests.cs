using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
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

    private sealed class SilentPadPlayer : IPadPlayer
    {
        public event EventHandler<AudioClip>? Finished { add { } remove { } }
        public event EventHandler<Exception>? Failed { add { } remove { } }
        public void Play(AudioClip chop) { }
        public void Stop() { }
        public void Dispose() { }
    }

    private readonly Ui _ui;
    private readonly string _dir = Directory.CreateTempSubdirectory("flipbox-window").FullName;

    public WindowTests(Ui ui) => _ui = ui;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>The window with <paramref name="clip"/> open and its first suggested loop (or first bars) selected.</summary>
    private (MainWindow Window, MainViewModel Vm) Open(AudioClip clip, Func<Action, Task>? background = null)
    {
        var store = new SettingsStore(Path.Combine(_dir, "settings.json"));
        store.Save(AppSettings.Default with { OutputRoot = Path.Combine(_dir, "out") });
        // Everything inline, so each command has finished when it returns.
        var vm = new MainViewModel(store, background ?? (work => { work(); return Task.CompletedTask; }), ui => ui(), () => new SilentPlayer(),
            padPlayerFactory: () => new SilentPadPlayer());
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

    // --- Chop pads

    private static ChopPad Pad(MainViewModel vm, string key) => vm.Pads.Single(p => p.KeyText == key);

    /// <summary>The button that plays a pad, and the small one that leaves its chop out.</summary>
    private static (Button Play, Button LeaveOut) PadButtons(Window window, ChopPad pad)
    {
        var buttons = Descendants((ItemsControl)window.FindName("PadGrid")).OfType<Button>().Where(b => b.DataContext == pad).ToList();
        return (buttons[0], buttons[1]);
    }

    private static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));

    [DllImport("user32.dll")] private static extern bool SetKeyboardState(byte[] keys);

    private static void HoldShift(bool down)
    {
        var keys = new byte[256];
        if (down) keys[0x10] = keys[0xA0] = 0x80; // Shift, left Shift
        SetKeyboardState(keys);
    }

    [Fact]
    public void PadKeys_PlayThePads() => _ui.Run(() =>
    {
        var (window, vm) = OpenWithLoops();
        vm.PlayPreviewCommand.Execute(null);
        foreach (var (key, pad) in new[] { (Key.D1, "1"), (Key.W, "W"), (Key.D, "D"), (Key.V, "V") })
        {
            Assert.True(Press(window, key));
            Assert.Equal(new[] { pad }, vm.Pads.Where(p => p.IsPlaying).Select(p => p.KeyText));
        }
        Assert.False(vm.IsPreviewOn);
        Assert.False(Press(window, Key.T)); // not a pad
        window.Close();
    });

    /// <summary>The key menu keeps the keyboard after a key is picked. A, C, D, E and F are names of keys as well as pads.</summary>
    [Fact]
    public void PadKeys_WorkAfterPickingAKey_ButNotWhileTyping() => _ui.Run(() =>
    {
        var (window, vm) = OpenWithLoops();
        var menu = (ComboBox)window.FindName("BeatKeyBox");
        Assert.True(Press(window, Key.D, menu));
        Assert.True(Pad(vm, "D").IsPlaying);

        menu.IsDropDownOpen = true;
        Assert.False(Press(window, Key.F, menu));
        menu.IsDropDownOpen = false;
        Assert.False(Press(window, Key.D1, (TextBox)window.FindName("StretchBox")));
        Assert.True(Pad(vm, "D").IsPlaying);
        window.Close();
    });

    [Fact]
    public void ShiftAndAPadKey_LeavesItsChopOut() => _ui.Run(() =>
    {
        var (window, vm) = OpenWithLoops();
        HoldShift(true);
        try { Assert.True(Press(window, Key.W)); }
        finally { HoldShift(false); }
        Assert.True(Pad(vm, "W").IsLeftOut);
        Assert.False(Pad(vm, "W").IsPlaying);
        window.Close();
    });

    [Fact]
    public void ClickingAPad_PlaysIt_AndItsCornerLeavesItOut() => _ui.Run(() =>
    {
        var (window, vm) = OpenWithLoops();
        var pad = Pad(vm, "E");
        var (play, leaveOut) = PadButtons(window, pad);
        Assert.Equal(ClickMode.Press, play.ClickMode); // it sounds as the button goes down
        Click(play);
        Assert.True(pad.IsPlaying);

        int count = vm.Pads.Count(p => p.HasChop);
        Assert.Equal("Leave out chop 7", AutomationProperties.GetName(leaveOut));
        Click(leaveOut);
        Assert.True(pad.IsLeftOut);
        Layout(window);
        Assert.Equal("Put back chop 7", AutomationProperties.GetName(leaveOut));
        Assert.Equal("Chop 7, key E, left out", AutomationProperties.GetName(play));
        window.Close();
    });

    /// <summary>The dots are for dragging, so taking hold of them makes no sound.</summary>
    [Fact]
    public void PressingAPadsDots_DoesNotPlayIt() => _ui.Run(() =>
    {
        var (window, vm) = OpenWithLoops();
        var (play, _) = PadButtons(window, Pad(vm, "E"));
        static MouseButtonEventArgs Down() => new(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent };
        var dots = Descendants(play).OfType<FrameworkElement>().Single(d => d.Name == "Dots");
        dots.RaiseEvent(Down());
        Assert.DoesNotContain(vm.Pads, p => p.IsPlaying);
        window.Close();
    });

    [Fact]
    public void ChopButtons_ChooseTheCut_AndOneButtonSavesWhatIsLeft() => _ui.Run(() =>
    {
        var (window, vm) = OpenWithLoops();
        var content = (DependencyObject)window.Content;
        var chips = Descendants(content).OfType<RadioButton>().Where(b => b.GroupName == "ChopMode").ToList();
        string[] Texts() { Layout(window); return chips.Select(c => string.Concat(Descendants(c).OfType<TextBlock>().Select(t => t.Text))).ToArray(); }
        chips[1].IsChecked = true;
        Assert.Equal(new[] { "Beats", "Bars 8", "Hits" }, Texts());
        chips[0].IsChecked = true;
        Assert.Equal(new[] { "Beats 24", "Bars", "Hits" }, Texts());

        vm.ToggleLeftOut(Pad(vm, "1"));
        var save = (Button)window.FindName("SaveChopsButton");
        Layout(window);
        Assert.Equal("Save 23 chops", save.Content);
        save.Command.Execute(save.CommandParameter);
        Assert.Equal(23, vm.Tiles.Single().Paths.Count);
        window.Close();
    });

    [Theory]
    [InlineData(1120, 830, false)]
    [InlineData(1040, 830, false)]
    [InlineData(1000, 830, true)]
    [InlineData(720, 560, true)]
    public void Pads_AreBesideTheLoops_OrUnderThemInANarrowWindow(double width, double height, bool under) => _ui.Run(() =>
    {
        var (window, vm) = OpenWithLoops();
        vm.ChopMode = Flipbox.Core.Export.ChopMode.Beat; // 24 chops, so there are pages to turn
        vm.NextPadsCommand.Execute(null);
        (window.Width, window.Height) = (width, height);
        Layout(window);
        var content = (FrameworkElement)window.Content;
        Rect Place(string name)
        {
            var part = (FrameworkElement)window.FindName(name);
            return part.TransformToAncestor(content).TransformBounds(new Rect(part.RenderSize));
        }
        var arrows = Descendants((DependencyObject)window.FindName("PadPanel")).OfType<System.Windows.Shapes.Path>()
            .Where(a => a.Name == "Arrow" && a.IsVisible).ToList();
        Assert.Equal(2, arrows.Count);
        Assert.All(arrows, a => Assert.False(a.Data?.Bounds.IsEmpty ?? true));
        Rect loops = Place("LoopList"), pads = Place("PadGrid");
        if (under) Assert.True(pads.Top >= loops.Bottom && pads.Width > width - 80, $"loops {loops}, pads {pads}");
        else Assert.True(pads.Left >= loops.Right && Math.Abs(pads.Top - loops.Top) < 12, $"loops {loops}, pads {pads}");

        var buttons = vm.Pads.Select(p => PadButtons(window, p).Play).ToList();
        Assert.All(buttons, b => Assert.Same(Application.Current.Resources["TextBrush"], b.Foreground));
        Assert.All(buttons, b => Assert.True(b.ActualWidth >= 80 && b.ActualHeight >= 40, $"a pad is {b.ActualWidth:0}×{b.ActualHeight:0}"));
        Assert.All(Descendants((DependencyObject)window.FindName("PadPanel")).OfType<TextBlock>().Where(t => t.IsVisible),
            t => Assert.True(LayoutInformation.GetLayoutClip(t) is null, $"\"{t.Text}\" is cut off"));
        window.Close();
    });

    // --- Dragging out

    [Fact]
    public void TheWords_FitAnyDaw() => _ui.Run(() =>
    {
        var (window, vm) = OpenWithLoops();
        vm.SaveLoopCommand.Execute(null);
        ((ToggleButton)window.FindName("EditToggle")).IsChecked = true;
        Layout(window);
        var parts = Descendants((DependencyObject)window.Content).ToList();
        var texts = parts.OfType<TextBlock>().Select(t => t.Text.Length > 0 ? t.Text : string.Concat(t.Inlines.OfType<Run>().Select(r => r.Text)))
            .Concat(parts.OfType<FrameworkElement>().Select(p => p.ToolTip as string ?? "")).ToList();
        Assert.Contains("Drag into your DAW", texts);
        Assert.Contains(texts, t => t.Contains("plays at 146 in your DAW"));
        Assert.DoesNotContain(texts, t => t.Contains("FL Studio"));
        window.Close();
    });

    /// <summary>A quick pull leaves the tile between two mouse moves, and without the mouse held it wouldn't notice. A row
    /// and a pad have a button that needs the mouse for its click.</summary>
    [Fact]
    public void PressingWhatCanBeDragged_HoldsTheMouse_ButLeavesItToAButton() => _ui.Run(() =>
    {
        var (window, vm) = OpenWithLoops();
        vm.SaveLoopCommand.Execute(null);
        Layout(window);
        void Send(UIElement to, RoutedEvent what) =>
            to.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = what });
        var pad = PadButtons(window, vm.Pads[0]).Play;
        var tile = Descendants((DependencyObject)window.Content).OfType<Border>().First(b => b.DataContext is ExportTile && b.Child is not null);
        var dots = Descendants(pad).OfType<Border>().Single(b => b.Name == "Dots");
        foreach (var held in new[] { tile, dots })
        {
            Send(held, UIElement.PreviewMouseLeftButtonDownEvent);
            Send(held, UIElement.MouseLeftButtonDownEvent);
            Assert.True(held.IsMouseCaptured);
            Send(held, UIElement.MouseLeftButtonUpEvent);
            Assert.Null(Mouse.Captured);
        }

        var row = Descendants((DependencyObject)window.FindName("LoopRows")).OfType<Button>().First();
        foreach (var button in new[] { row, pad })
        {
            Send(button, UIElement.PreviewMouseLeftButtonDownEvent);
            Assert.Null(Mouse.Captured);
        }
        window.Close();
    });

    /// <summary>It takes room at the top, so for a quick save the page would jump under the mouse, mid-drag.</summary>
    [Fact]
    public void Progress_ShowsOnlyWhenTheWorkTakesAWhile() => _ui.Run(() =>
    {
        TaskCompletionSource? saving = null;
        var (window, vm) = Open(TestSignals.ClickTrack(109.5, 3, 0.37, 60), work => { work(); return saving?.Task ?? Task.CompletedTask; });
        var progress = (FrameworkElement)window.FindName("BusyStrip");
        Layout(window);
        saving = new();
        vm.SaveLoopCommand.Execute(null);
        window.UpdateLayout();
        Assert.True(vm.IsBusy);
        Assert.False(progress.IsVisible);
        for (int i = 0; i < 100 && !progress.IsVisible; i++) Draw(window);
        Assert.True(progress.IsVisible);

        saving.SetResult();
        Layout(window);
        Assert.False(vm.IsBusy);
        Assert.False(progress.IsVisible);
        window.Close();
    });

    [Fact]
    public void DragNotWorking_ExplainsTheAdministratorSetting() => _ui.Run(() =>
    {
        var (window, _) = OpenWithLoops();
        var tip = (Popup)window.FindName("DragTip");
        Assert.False(tip.IsOpen);
        Click((Button)window.FindName("DragHelp"));
        Assert.True(tip.IsOpen);
        Assert.Contains("administrator", string.Concat(Descendants(tip.Child).OfType<TextBlock>().Select(t => t.Text)));
        Assert.True(Press(window, Key.Escape));
        Assert.False(tip.IsOpen);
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
