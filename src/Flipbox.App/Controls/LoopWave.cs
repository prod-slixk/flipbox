using System.Windows;
using System.Windows.Media;

namespace Flipbox.App.Controls;

/// <summary>A small still waveform.</summary>
public abstract class SmallWave : FrameworkElement
{
    public static readonly DependencyProperty BarsProperty = DependencyProperty.Register(nameof(Bars),
        typeof(IReadOnlyList<double>), typeof(SmallWave), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsLitProperty = DependencyProperty.Register(nameof(IsLit),
        typeof(bool), typeof(SmallWave), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Bar heights, 0 to 1 (<see cref="WaveformBars"/>).</summary>
    public IReadOnlyList<double>? Bars
    {
        get => (IReadOnlyList<double>?)GetValue(BarsProperty);
        set => SetValue(BarsProperty, value);
    }

    /// <summary>Draw it in <see cref="LitBrush"/>.</summary>
    public bool IsLit
    {
        get => (bool)GetValue(IsLitProperty);
        set => SetValue(IsLitProperty, value);
    }

    protected abstract Brush LitBrush { get; }

    private const double Fill = 0.58;

    protected override void OnRender(DrawingContext dc)
    {
        if (Bars is not { Count: > 0 } bars || !(ActualWidth > 0) || !(ActualHeight > 0)) return;
        double pitch = ActualWidth / bars.Count, width = pitch * Fill;
        for (int i = 0; i < bars.Count; i++)
            WaveformView.DrawBar(dc, IsLit ? LitBrush : Theme.Wave, i * pitch, pitch, width, bars[i], ActualHeight);
    }
}

/// <summary>The picture of a suggested loop, in the accent colour when it is the selection.</summary>
public sealed class LoopWave : SmallWave
{
    protected override Brush LitBrush => Theme.Accent;
}

/// <summary>The picture of a chop, in white while its pad is lit up.</summary>
public sealed class PadWave : SmallWave
{
    protected override Brush LitBrush => Theme.Text;
}
