using Flipbox.Core.Audio;

namespace Flipbox.Core.Export;

public static class Gain
{
    public const double CeilingDb = -1;

    /// <summary>One factor for all clips: min(1, 10^(CeilingDb/20) / overall peak). Never boosts; 1 for silence.</summary>
    public static double PeakNormalize(params AudioClip[] clips)
    {
        float peak = 0;
        foreach (var clip in clips)
            foreach (var ch in clip.Channels)
                foreach (float v in ch)
                {
                    float a = Math.Abs(v);
                    if (a > peak) peak = a;
                }
        if (peak <= 0) return 1;
        return Math.Min(1.0, Math.Pow(10, CeilingDb / 20) / peak);
    }
}
