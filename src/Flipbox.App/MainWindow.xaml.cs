using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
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

    public static readonly DependencyProperty IsNarrowProperty =
        DependencyProperty.Register(nameof(IsNarrow), typeof(bool), typeof(MainWindow), new PropertyMetadata(false));

    /// <summary>The window is too narrow for the full layout (the styles in MainWindow.xaml switch on it).</summary>
    public bool IsNarrow
    {
        get => (bool)GetValue(IsNarrowProperty);
        private set => SetValue(IsNarrowProperty, value);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        IsNarrow = ActualWidth < NarrowWidth;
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

    /// <summary>The tile the left button went down on, and where; that tile's drag starts only once the mouse has
    /// moved from there. Cleared on button-up.</summary>
    private (Point Start, ExportTile Tile)? _tilePress;
    /// <summary>A tile is being dragged out, so the window doesn't take its own WAV files as a song to open.</summary>
    private bool _draggingOut;

    private void OnTileMouseDown(object sender, MouseButtonEventArgs e) =>
        _tilePress = sender is FrameworkElement { DataContext: ExportTile tile } ? (e.GetPosition(this), tile) : null;

    private void OnTileMouseUp(object sender, MouseButtonEventArgs e) => _tilePress = null;

    /// <summary>Drags the pressed tile's files out (to FL Studio's playlist or channel rack, Explorer, …) as a file
    /// drop, once the mouse has moved past the system drag distance with the left button held, so a click doesn't.
    /// Not while a save runs (<see cref="MainViewModel.CanDragTiles"/>).</summary>
    private void OnTileMouseMove(object sender, MouseEventArgs e)
    {
        if (!_vm.CanDragTiles) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            _tilePress = null;
            return;
        }
        if (_tilePress is not { } press || sender is not FrameworkElement { DataContext: ExportTile tile } element
            || !ReferenceEquals(tile, press.Tile)) return;
        var moved = e.GetPosition(this) - press.Start;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _tilePress = null;

        var paths = tile.Paths.Where(File.Exists).ToArray();
        if (paths.Length == 0)
        {
            _vm.ErrorMessage = "These files were moved or deleted. Save them again to drag them out.";
            return;
        }
        _draggingOut = true;
        try { DragDrop.DoDragDrop(element, new DataObject(DataFormats.FileDrop, paths), DragDropEffects.Copy); }
        finally { _draggingOut = false; }
    }

    private void OnWaveformRangeSelected(object? sender, Controls.TimeRangeEventArgs e) =>
        _vm.SelectRange(e.StartSec, e.EndSec);

    private void OnWaveformDownbeatTapped(object? sender, double sec)
    {
        if (_vm.SetDownbeatAtCommand.CanExecute(sec)) _vm.SetDownbeatAtCommand.Execute(sec);
    }

    /// <summary>Once a song is open, the space bar plays and stops, and the up and down arrows play the loop above and
    /// below, wherever the keyboard is (Enter still presses the button it is on). An open menu keeps its keys.</summary>
    private void OnKeyPressed(object sender, KeyEventArgs e)
    {
        if (!_vm.HasSession || BeatKeyBox.IsDropDownOpen || Keyboard.Modifiers != ModifierKeys.None) return;
        if (e.Key is not (Key.Space or Key.Up or Key.Down)) return;
        e.Handled = true;
        if (e.OriginalSource == StretchBox) CommitStretchTarget();
        if (e.Key != Key.Space) ShowRow(_vm.StepLoop(e.Key == Key.Down ? 1 : -1));
        else if (!e.IsRepeat) _vm.TogglePreview();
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
