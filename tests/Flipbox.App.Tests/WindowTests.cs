using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Flipbox.App.Controls;
using Flipbox.App.Services;
using Flipbox.App.ViewModels;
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
            var (window, vm) = Open(TestSignals.ClickTrack(109.5, 3, 0.37, 60));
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

    /// <summary>Lets the window draw for a moment: frames only come while messages are handled.</summary>
    private static void Draw(Window window, double seconds = 0.3)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(TimeSpan.FromSeconds(seconds), DispatcherPriority.Background, (_, _) => frame.Continue = false, window.Dispatcher);
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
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

    [Theory]
    [InlineData(1120, 830, false)]
    [InlineData(720, 560, true)]
    public void NothingIsCutOffSideways(double width, double height, bool narrow) => _ui.Run(() =>
    {
        var (window, vm) = Open(TestSignals.ClickTrack(109.5, 3, 0.37, 60));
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
