using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Flipbox.App.ViewModels;
using Microsoft.Win32;

namespace Flipbox.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;

    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        DataContext = _vm = vm;
        // Fit small screens (e.g. 1366×768, whose work area is under 800 px tall).
        var area = SystemParameters.WorkArea;
        Width = Math.Min(Width, area.Width);
        Height = Math.Min(Height, area.Height);
        vm.PropertyChanged += OnViewModelChanged;
    }

    /// <summary>Below this width the record and waveform shrink and the saved files get a row of their own.</summary>
    private const double NarrowWidth = 900;
    /// <summary>Below this width the chop pads go under the loops: a loop's row needs the room.</summary>
    private const double PadsBesideWidth = 1040;

    public static readonly DependencyProperty IsNarrowProperty =
        DependencyProperty.Register(nameof(IsNarrow), typeof(bool), typeof(MainWindow), new PropertyMetadata(false));

    /// <summary>The window is too narrow for the full layout (the styles in MainWindow.xaml switch on it).</summary>
    public bool IsNarrow
    {
        get => (bool)GetValue(IsNarrowProperty);
        private set => SetValue(IsNarrowProperty, value);
    }

    public static readonly DependencyProperty ArePadsUnderProperty =
        DependencyProperty.Register(nameof(ArePadsUnder), typeof(bool), typeof(MainWindow), new PropertyMetadata(false));

    /// <summary>The chop pads are under the loops and not beside them.</summary>
    public bool ArePadsUnder
    {
        get => (bool)GetValue(ArePadsUnderProperty);
        private set => SetValue(ArePadsUnderProperty, value);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        IsNarrow = ActualWidth < NarrowWidth;
        ArePadsUnder = ActualWidth < PadsBesideWidth;
    }

    /// <summary>The record turns while a loop plays. Off when Windows' "Animation effects" setting is off.</summary>
    public bool RecordTurns { get; set; } = SystemParameters.ClientAreaAnimation;

    /// <summary>When the last frame was drawn; null before the first one since the preview was turned on.</summary>
    private TimeSpan? _lastFrame;

    /// <summary>While the preview is on, the record and the ring around it follow the loop, once per frame.</summary>
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainViewModel.IsPreviewOn)) return;
        CompositionTarget.Rendering -= OnFrame;
        _lastFrame = null;
        if (_vm.IsPreviewOn) CompositionTarget.Rendering += OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        PlayingRecord.Progress = _vm.LoopProgress;
        if (RecordTurns && _vm.IsLoopPlaying && _lastFrame is { } last) PlayingRecord.Turn(now - last);
        _lastFrame = now;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // Dark title bar (Windows 10 20H1 and later) in the window's own colour (Windows 11); ignored where unsupported.
        var handle = new WindowInteropHelper(this).Handle;
        int on = 1, caption = 0x130A03; // #030A13, as 0x00BBGGRR
        _ = DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref on, sizeof(int));
        _ = DwmSetWindowAttribute(handle, DwmwaCaptionColor, ref caption, sizeof(int));
    }

    private const int DwmwaUseImmersiveDarkMode = 20, DwmwaCaptionColor = 35;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private async void OnOpenClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open a song",
            Filter = "Audio files (*.mp3;*.wav;*.flac;*.m4a;*.aac)|*.mp3;*.wav;*.flac;*.m4a;*.aac",
        };
        if (dialog.ShowDialog(this) == true) await _vm.LoadAsync(dialog.FileName);
    }

    private void OnChooseOutputFolderClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Where to save loops (each song gets its own folder inside)",
            InitialDirectory = Directory.Exists(_vm.OutputRoot) ? _vm.OutputRoot : "",
        };
        if (dialog.ShowDialog(this) == true) _vm.SetOutputRoot(dialog.FolderName);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = !_draggingOut && _vm.CanLoad && DroppedSong(e) is not null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (!_draggingOut && _vm.CanLoad && DroppedSong(e) is { } path) await _vm.LoadAsync(path);
    }

    /// <summary>What the left button went down on (a loop's row, a pad or a saved tile), and where: it is dragged once the
    /// mouse has moved from there.</summary>
    private (Point Start, object Item)? _press;
    /// <summary>Something is being dragged out, so the window doesn't take its own WAV files as a song to open.</summary>
    private bool _draggingOut;

    private void OnDragSourceDown(object sender, MouseButtonEventArgs e)
    {
        if (!_draggingOut && sender is FrameworkElement { DataContext: { } item }) _press = (e.GetPosition(this), item);
    }

    /// <summary>Holds the mouse, or a quick pull would leave a tile or a pad's dots unnoticed. Buttons do that themselves.
    /// The press ends here, so a pad's dots don't play it.</summary>
    private void OnDragHandleDown(object sender, MouseButtonEventArgs e)
    {
        ((UIElement)sender).CaptureMouse();
        e.Handled = true;
    }

    private void OnDragHandleUp(object sender, MouseButtonEventArgs e) => ((UIElement)sender).ReleaseMouseCapture();

    /// <summary>Drags what was pressed out once the mouse has moved past the system drag distance with the left button
    /// held, so a click doesn't.</summary>
    private async void OnDragSourceMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) _press = null;
        if (_press is not { } press || sender is not FrameworkElement source || source.DataContext != press.Item) return;
        var moved = e.GetPosition(this) - press.Start;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _press = null;
        await DragOutAsync(source, press.Item);
    }

    /// <summary>Saves <paramref name="item"/> if it needs to be, and then drags its files out (to a DAW, File Explorer, …) as
    /// a file drop. If the button was let go in the meantime they are just saved.</summary>
    private async Task DragOutAsync(FrameworkElement source, object item)
    {
        if (_draggingOut) return;
        _draggingOut = true;
        // Saving a stretched loop can take a moment. With the mouse captured, letting go is noticed even outside the window,
        // and the button the drag began on isn't clicked.
        source.CaptureMouse();
        Mouse.OverrideCursor = Cursors.AppStarting;
        try
        {
            var files = await _vm.FilesToDragAsync(item);
            bool held = source.IsMouseCaptured && Mouse.LeftButton == MouseButtonState.Pressed;
            source.ReleaseMouseCapture();
            Mouse.OverrideCursor = null;
            if (held && files is not null)
                DragDrop.DoDragDrop(source, new DataObject(DataFormats.FileDrop, files.ToArray()), DragDropEffects.Copy);
        }
        finally
        {
            source.ReleaseMouseCapture();
            Mouse.OverrideCursor = null;
            _draggingOut = false;
        }
    }

    private void OnPadClick(object sender, RoutedEventArgs e) => _vm.PlayPad((ChopPad)((FrameworkElement)sender).DataContext);

    private void OnLeaveOutClick(object sender, RoutedEventArgs e) => _vm.ToggleLeftOut((ChopPad)((FrameworkElement)sender).DataContext);

    private void OnDragHelpClick(object sender, RoutedEventArgs e) => DragTip.IsOpen = true;

    private void OnWaveformRangeSelected(object? sender, Controls.TimeRangeEventArgs e) =>
        _vm.SelectRange(e.StartSec, e.EndSec);

    private void OnWaveformDownbeatTapped(object? sender, double sec)
    {
        if (_vm.SetDownbeatAtCommand.CanExecute(sec)) _vm.SetDownbeatAtCommand.Execute(sec);
    }

    /// <summary>Once a song is open, the space bar plays and stops, the up and down arrows play the loop above and below,
    /// and the pads' keys play the pads (with Shift, leave them out), wherever the keyboard is. Enter still presses the
    /// button it is on, a text box gets what is typed, and an open menu keeps its keys.</summary>
    private void OnKeyPressed(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DragTip.IsOpen)
        {
            DragTip.IsOpen = false;
            e.Handled = true;
            return;
        }
        if (!_vm.HasSession || BeatKeyBox.IsDropDownOpen) return;
        var modifiers = Keyboard.Modifiers;
        if (modifiers is ModifierKeys.None or ModifierKeys.Shift && PadFor(e.Key) is { } pad && e.OriginalSource is not TextBoxBase)
        {
            e.Handled = true;
            if (e.IsRepeat) return;
            if (modifiers == ModifierKeys.Shift) _vm.ToggleLeftOut(pad);
            else _vm.PlayPad(pad);
            return;
        }
        if (modifiers != ModifierKeys.None || e.Key is not (Key.Space or Key.Up or Key.Down)) return;
        e.Handled = true;
        if (e.OriginalSource == StretchBox) CommitStretchTarget();
        if (e.Key != Key.Space) ShowRow(_vm.StepLoop(e.Key == Key.Down ? 1 : -1));
        else if (!e.IsRepeat) _vm.TogglePreview();
    }

    private ChopPad? PadFor(Key key)
    {
        char letter = key switch
        {
            >= Key.D1 and <= Key.D4 => (char)('1' + (key - Key.D1)),
            >= Key.A and <= Key.Z => (char)('A' + (key - Key.A)),
            _ => ' ',
        };
        int at = MainViewModel.PadKeys.IndexOf(letter);
        return at < 0 ? null : _vm.Pads[at];
    }

    /// <summary>Scrolls the row into view, and brings the keyboard along if it is on the list.</summary>
    private void ShowRow(SuggestionRow? row)
    {
        if (row is null || LoopRows.ItemContainerGenerator.ContainerFromItem(row) is not FrameworkElement line) return;
        line.BringIntoView();
        if (LoopRows.IsKeyboardFocusWithin) line.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    /// <summary>At either end of the list the wheel scrolls the page, in case the window is too short to show it all.</summary>
    private void OnListMouseWheel(object sender, MouseWheelEventArgs e)
    {
        bool atEnd = e.Delta > 0 ? LoopList.VerticalOffset <= 0 : LoopList.VerticalOffset >= LoopList.ScrollableHeight;
        if (!atEnd) return;
        e.Handled = true;
        Page.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
    }

    /// <summary>Leaving the Stretch box commits what was typed (as Enter does).</summary>
    private void OnStretchBoxLostFocus(object sender, KeyboardFocusChangedEventArgs e) => CommitStretchTarget();

    private void CommitStretchTarget()
    {
        if (_vm.ApplyStretchTargetCommand.CanExecute(null)) _vm.ApplyStretchTargetCommand.Execute(null);
    }

    /// <summary>Stops the preview and closes the audio device.</summary>
    protected override void OnClosed(EventArgs e)
    {
        CompositionTarget.Rendering -= OnFrame;
        _vm.PropertyChanged -= OnViewModelChanged;
        _vm.Dispose();
        base.OnClosed(e);
    }

    /// <summary>The first dropped file the app can open, or null.</summary>
    private static string? DroppedSong(DragEventArgs e) =>
        e.Data.GetData(DataFormats.FileDrop) is string[] files ? files.FirstOrDefault(MainViewModel.IsSupportedFile) : null;
}
