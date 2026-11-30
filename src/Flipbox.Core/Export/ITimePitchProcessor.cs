using Flipbox.Core.Audio;

namespace Flipbox.Core.Export;

public interface ITimePitchProcessor
{
    AudioClip Process(AudioClip input, double tempoRatio, int semitones);
}
