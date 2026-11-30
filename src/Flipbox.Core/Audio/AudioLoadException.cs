namespace Flipbox.Core.Audio;

public sealed class AudioLoadException : Exception
{
    public AudioLoadException(string message, Exception? inner = null) : base(message, inner) { }
}
