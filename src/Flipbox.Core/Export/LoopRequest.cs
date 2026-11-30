using Flipbox.Core.Analysis;

namespace Flipbox.Core.Export;

/// <summary>Which song bars to turn into a loop, and at what FL tempo. For a clean render
/// <paramref name="TargetBpm"/> is the clean tempo.</summary>
public sealed record LoopRequest(BeatGrid Grid, int StartBar, int SongBars, double TargetBpm, bool Stretch, int PitchSemitones);
