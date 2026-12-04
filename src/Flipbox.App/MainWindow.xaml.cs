using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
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
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // Dark title bar to match the theme (Windows 10 20H1 and later; ignored where unsupported).
        int on = 1;
        _ = DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, DwmwaUseImmersiveDarkMode, ref on, sizeof(int));
    }

    private const int DwmwaUseImmersiveDarkMode = 20;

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

    /// <summary>Leaving the Stretch box commits what was typed (as Enter does).</summary>
    private void OnStretchBoxLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_vm.ApplyStretchTargetCommand.CanExecute(null)) _vm.ApplyStretchTargetCommand.Execute(null);
    }

    /// <summary>Stops the preview and closes the audio device.</summary>
    protected override void OnClosed(EventArgs e)
    {
        _vm.Dispose();
        base.OnClosed(e);
    }

    /// <summary>The first dropped file the app can open, or null.</summary>
    private static string? DroppedSong(DragEventArgs e) =>
        e.Data.GetData(DataFormats.FileDrop) is string[] files ? files.FirstOrDefault(MainViewModel.IsSupportedFile) : null;
}
