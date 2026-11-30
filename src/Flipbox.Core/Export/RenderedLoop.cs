using Flipbox.Core.Audio;

namespace Flipbox.Core.Export;

/// <summary>A finished loop. <paramref name="Raw"/> is the processed region before crossfade and gain (chops use it).</summary>
public sealed record RenderedLoop(AudioClip Audio, AudioClip Raw, double Gain, int CrossfadeSamples,
    double OutputBeatSec, int FlBars, double CleanBpm);
