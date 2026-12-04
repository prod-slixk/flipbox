using Flipbox.Core.Audio;

namespace Flipbox.Core.Export;

/// <summary>A finished loop. <paramref name="Raw"/> is the processed region before crossfade and gain (chops use it).
/// <paramref name="SongBeats"/> is the number of song beats the loop covers (song bars x beats per bar): beat and bar
/// chops stop there, since a loop cut at a snapped clean tempo can run a few ms past its last song beat.</summary>
public sealed record RenderedLoop(AudioClip Audio, AudioClip Raw, double Gain, int CrossfadeSamples,
    double OutputBeatSec, int FlBars, double CleanBpm, int SongBeats);
