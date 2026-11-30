using Flipbox.Core.Analysis;
using Flipbox.Core.Audio;

namespace Flipbox.Core.Export;

public static class LoopRenderer
{
    private const double CrossfadeSec = 0.015;

    public static RenderedLoop Render(AudioClip source, LoopRequest req, ITimePitchProcessor? processor)
    {
        if (req.Stretch || req.PitchSemitones != 0)
            throw new NotSupportedException("Only clean renders (no stretch, no pitch shift) are supported by this renderer.");
        if (req.StartBar < 1) throw new ArgumentException("StartBar must be at least 1.", nameof(req));
        if (req.SongBars < 1) throw new ArgumentException("SongBars must be at least 1.", nameof(req));
        if (!(req.TargetBpm > 0)) throw new ArgumentException("TargetBpm must be positive.", nameof(req));
        if (!CleanTempoCalculator.IsWholeFlBars(req.Grid, req.SongBars, req.TargetBpm))
            throw new ArgumentException(
                $"{req.SongBars} song bars are not a whole number of FL bars at {req.TargetBpm} BPM.", nameof(req));

        int sr = source.SampleRate;
        int flBars = (int)Math.Round(CleanTempoCalculator.FlBars(req.Grid, req.SongBars, req.TargetBpm));
        long s = (long)Math.Round(req.Grid.BarStartSec(req.StartBar) * sr);
        long len = (long)Math.Round(flBars * 240.0 / req.TargetBpm * sr);
        if (s < 0 || s + len > source.Length)
            throw new ArgumentException("The requested loop extends past the end of the source audio.", nameof(req));

        int start = (int)s, length = (int)len, end = start + length;
        int xf = (int)Math.Min((long)Math.Round(CrossfadeSec * sr), source.Length - end);

        var stereo = source.ToStereo();
        var raw = stereo.Slice(start, length);
        var faded = new float[2][];
        for (int c = 0; c < 2; c++)
        {
            var src = stereo.Channels[c];
            var o = (float[])raw.Channels[c].Clone();
            for (int i = 0; i < xf; i++)
            {
                double t = (double)i / xf;
                o[i] = (float)(src[start + i] * Math.Sin(t * Math.PI / 2) + src[end + i] * Math.Cos(t * Math.PI / 2));
            }
            faded[c] = o;
        }
        var fadedClip = new AudioClip(faded, sr);
        // Raw is deliberately excluded: the exported loop's peak must land at the ceiling, and a louder sample
        // that only exists in Raw (e.g. a transient replaced by the crossfade) would leave it quieter.
        // Chops compute their own factor from Raw.
        double gain = Gain.PeakNormalize(fadedClip);
        float g = (float)gain;
        foreach (var ch in faded)
            for (int i = 0; i < ch.Length; i++) ch[i] *= g;

        return new RenderedLoop(fadedClip, raw, gain, xf, req.Grid.BeatSec, flBars, req.TargetBpm);
    }
}
