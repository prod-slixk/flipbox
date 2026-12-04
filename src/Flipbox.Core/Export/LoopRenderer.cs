using Flipbox.Core.Analysis;
using Flipbox.Core.Audio;

namespace Flipbox.Core.Export;

public static class LoopRenderer
{
    private const double CrossfadeSec = 0.015;
    /// <summary>With less than this after the loop end (a loop that ends with the file) there is no seam crossfade;
    /// the loop's first and last this-many seconds are faded in and out instead, so the wrap doesn't click.</summary>
    private const double EdgeFadeSec = 0.002;

    /// <summary>
    /// Renders a loop of <see cref="LoopRequest.SongBars"/> song bars from <see cref="LoopRequest.StartBar"/> that is
    /// exactly a whole number of FL bars long at <see cref="LoopRequest.TargetBpm"/>.
    /// <list type="bullet">
    /// <item>Clean (no stretch, no pitch): cut only; <paramref name="processor"/> is not used. The target is the
    /// clean tempo as shown: when it was snapped to a whole BPM the cut is whole FL bars at that BPM and may end a
    /// few ms before or after the song's own bar line.</item>
    /// <item>Stretch: from the clean tempo nearest the target (<see cref="CleanTempoCalculator.PlanStretch"/>),
    /// ratio = target / its exact (unsnapped) tempo.</item>
    /// <item>Pitch only: <see cref="LoopRequest.TargetBpm"/> is the clean tempo, ratio 1.</item>
    /// </list>
    /// Processed renders run the song bars plus one song bar of padding each side (clamped to the file) through
    /// <paramref name="processor"/> and trim the result to the loop. Every render then gets the equal-power seam
    /// crossfade from the audio just after the loop end (up to 15 ms; with under 2 ms left in the file, a 2 ms
    /// fade-in at the start and fade-out at the end instead), and peak gain to the ceiling.
    /// </summary>
    public static RenderedLoop Render(AudioClip source, LoopRequest req, ITimePitchProcessor? processor)
    {
        bool processed = req.Stretch || req.PitchSemitones != 0;
        if (processed && processor is null)
            throw new NotSupportedException("Stretching or pitch-shifting a loop needs a time/pitch processor.");
        if (req.StartBar < 1) throw new ArgumentException("StartBar must be at least 1.", nameof(req));
        if (req.SongBars < 1) throw new ArgumentException("SongBars must be at least 1.", nameof(req));
        if (!(req.TargetBpm > 0)) throw new ArgumentException("TargetBpm must be positive.", nameof(req));

        // Clean: the target is the (snapped) clean tempo and the audio is only cut. Stretch: the base shown is the
        // snapped clean tempo, the ratio comes from its exact tempo, which the song bars really play at.
        var plan = req.Stretch ? CleanTempoCalculator.PlanStretch(req.Grid, req.TargetBpm) : null;
        double cleanBpm = plan?.CleanBpm ?? req.TargetBpm;
        double ratio = plan?.Ratio ?? 1.0;
        if (!CleanTempoCalculator.IsWholeFlBars(req.Grid, req.SongBars, cleanBpm))
            throw new ArgumentException(
                $"{req.SongBars} song bars are not a whole number of FL bars at {CleanTempoCalculator.FormatBpm(cleanBpm)} BPM.",
                nameof(req));

        int sr = source.SampleRate;
        int flBars = (int)Math.Round(CleanTempoCalculator.FlBars(req.Grid, req.SongBars, cleanBpm));
        var (s, songLen) = SourceRange(req, sr);
        if (s < 0 || s + songLen > source.Length)
            throw new ArgumentException("The requested loop extends past the end of the source audio.", nameof(req));

        var stereo = source.ToStereo();
        int length = (int)Math.Round(flBars * 240.0 / req.TargetBpm * sr);
        float[][] audio; // the audio the loop is cut from: it starts at `start`, the seam tail follows it
        int start;
        if (!processed)
        {
            audio = stereo.Channels;
            start = (int)s;
        }
        else
        {
            long pad = (long)Math.Round(req.Grid.BarSec * sr);
            int regionStart = (int)Math.Max(0, s - pad);
            int regionEnd = (int)Math.Min(source.Length, s + songLen + pad);
            var region = stereo.Slice(regionStart, regionEnd - regionStart);
            audio = processor!.Process(region, ratio, req.PitchSemitones).Channels;
            start = (int)Math.Round((s - regionStart) / ratio);
        }

        int end = start + length;
        var raw = new float[2][];
        for (int c = 0; c < 2; c++)
        {
            // A processed region that ends with the file can come up a sample short of the loop end; that gap stays 0.
            raw[c] = new float[length];
            Array.Copy(audio[c], start, raw[c], 0, Math.Clamp(audio[c].Length - start, 0, length));
        }
        int xf = (int)Math.Clamp(Math.Min((long)Math.Round(CrossfadeSec * sr), (long)audio[0].Length - end), 0, length);
        // Too little audio after the loop end (it ends with the file) for a crossfade: fade the edges instead.
        int edge = 0;
        if (xf < (int)Math.Round(EdgeFadeSec * sr))
        {
            xf = 0;
            edge = Math.Min((int)Math.Round(EdgeFadeSec * sr), length / 2);
        }

        var faded = new float[2][];
        for (int c = 0; c < 2; c++)
        {
            var src = audio[c];
            var o = (float[])raw[c].Clone();
            for (int i = 0; i < xf; i++)
            {
                double t = (double)i / xf;
                o[i] = (float)(src[start + i] * Math.Sin(t * Math.PI / 2) + src[end + i] * Math.Cos(t * Math.PI / 2));
            }
            for (int i = 0; i < edge; i++)
            {
                // Raised-cosine: 0 at the first and last sample, so the wrap meets at silence.
                double w = Math.Sin((double)i / edge * Math.PI / 2);
                float f = (float)(w * w);
                o[i] *= f;
                o[length - 1 - i] *= f;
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

        return new RenderedLoop(fadedClip, new AudioClip(raw, sr), gain, xf, req.Grid.BeatSec / ratio, flBars, cleanBpm,
            req.SongBars * req.Grid.BeatsPerBar);
    }

    /// <summary>Whether the song audio a render of <paramref name="req"/> cuts lies inside a source of
    /// <paramref name="sourceLength"/> samples at <paramref name="sampleRate"/> (<see cref="Render"/> throws if not).
    /// A clean cut at a clean tempo snapped down to a whole BPM is a few ms longer than its song bars, so it can run
    /// past the end of the file even when the song bars fit. <paramref name="req"/> must be whole FL bars.</summary>
    public static bool FitsSource(LoopRequest req, long sourceLength, int sampleRate)
    {
        var (s, songLen) = SourceRange(req, sampleRate);
        return s >= 0 && s + songLen <= sourceLength;
    }

    /// <summary>First sample and length of the song audio <paramref name="req"/> cuts: whole FL bars at the clean
    /// tempo as shown (clean), or at the exact clean tempo the song bars play at (stretch).</summary>
    private static (long Start, long Length) SourceRange(LoopRequest req, int sr)
    {
        var plan = req.Stretch ? CleanTempoCalculator.PlanStretch(req.Grid, req.TargetBpm) : null;
        double cleanBpm = plan?.CleanBpm ?? req.TargetBpm;
        double sourceBpm = plan?.ExactCleanBpm ?? req.TargetBpm;
        int flBars = (int)Math.Round(CleanTempoCalculator.FlBars(req.Grid, req.SongBars, cleanBpm));
        return ((long)Math.Round(req.Grid.BarStartSec(req.StartBar) * sr), (long)Math.Round(flBars * 240.0 / sourceBpm * sr));
    }
}
