using System.Windows.Media;

namespace Flipbox.App.Controls;

/// <summary>The colours the drawn controls use. Theme.xaml has the same ones for the XAML: change both together.</summary>
internal static class Theme
{
    public static readonly Color GradientStart = Color.FromRgb(0x4C, 0xD9, 0xDF), GradientEnd = Color.FromRgb(0x18, 0x86, 0xAA);

    public static readonly Brush Text = Solid(0xEF, 0xF5, 0xF7);
    public static readonly Brush Accent = Solid(0x2B, 0xC3, 0xD5);
    public static readonly Brush Selected = Solid(0x0F, 0x3E, 0x52);
    public static readonly Brush Line = Solid(0x1D, 0x3D, 0x53);
    public static readonly Brush Wave = Solid(0x7D, 0x9D, 0xAC);
    public static readonly Brush DimWave = Solid(0x35, 0x56, 0x6A);
    /// <summary>Amber, only for what needs care: parts off the song's tempo, and big stretches.</summary>
    public static readonly Brush Warning = Solid(0xE9, 0xA2, 0x3B);

    public static Brush Solid(byte r, byte g, byte b, byte a = 0xFF)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}
