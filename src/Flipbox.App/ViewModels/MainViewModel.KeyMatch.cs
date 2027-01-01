using CommunityToolkit.Mvvm.ComponentModel;
using Flipbox.Core.Analysis;

namespace Flipbox.App.ViewModels;

/// <summary>"My beat is in": sets <see cref="Pitch"/> so the song fits the key of the user's beat.</summary>
public partial class MainViewModel
{
    /// <summary>"Any key", then the 12 minor keys (most trap is in minor) and the 12 major ones.</summary>
    public static IReadOnlyList<BeatKeyChoice> BeatKeys { get; } = new[] { true, false }
        .SelectMany(minor => Enumerable.Range(0, 12).Select(tonic => new KeyResult(tonic, minor, 1, true)))
        .Select(key => new BeatKeyChoice(key.DisplayName, key))
        .Prepend(new BeatKeyChoice("Any key", null)).ToList();

    /// <summary>The beat's key. Choosing one sets <see cref="Pitch"/> by the smallest move from the song's key, and it is
    /// kept for the next song. "Any key" puts the pitch back; changing the pitch by hand to one that doesn't match goes
    /// back to "Any key".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsKeyMatched))]
    [NotifyPropertyChangedFor(nameof(BeatKeyNote))]
    private BeatKeyChoice _beatKey = BeatKeys[0];

    /// <summary>Set while the key sets the pitch or the other way round, so neither answers the other's change.</summary>
    private bool _matchingKey;

    /// <summary>A key is chosen and the pitch fits the song to it.</summary>
    public bool IsKeyMatched => MatchingPitch(BeatKey) is not null;

    /// <summary>Why a chosen key changes nothing; "" when it does, or when none is chosen.</summary>
    public string BeatKeyNote =>
        BeatKey.Key is not null && Snapshot is { SongKey.Clear: false } ? "The song’s key is unclear" : "";

    /// <summary>The pitch that fits the song to <paramref name="beat"/>; null for "Any key" and when the song's key is
    /// unclear (then there is nothing to count from).</summary>
    private int? MatchingPitch(BeatKeyChoice beat) =>
        beat.Key is { } key && Snapshot is { SongKey: { Clear: true } songKey } ? songKey.SemitonesTo(key) : null;

    partial void OnBeatKeyChanged(BeatKeyChoice? oldValue, BeatKeyChoice newValue)
    {
        if (_matchingKey) return;
        if (MatchingPitch(newValue) is { } pitch) SetMatched(() => Pitch = pitch);
        else if (newValue.Key is null && oldValue is not null && MatchingPitch(oldValue) is not null) SetMatched(() => Pitch = 0);
    }

    /// <summary>The pitch was changed by hand. Octaves (12 semitones) still match.</summary>
    private void LetGoOfKeyIfOff()
    {
        if (!_matchingKey && MatchingPitch(BeatKey) is { } pitch && (Pitch - pitch) % 12 != 0)
            SetMatched(() => BeatKey = BeatKeys[0]);
    }

    /// <summary>The song, or its key after a grid edit, may have changed: fit it to the chosen key again.</summary>
    private void MatchKeyAgain()
    {
        if (MatchingPitch(BeatKey) is { } pitch && (Pitch - pitch) % 12 != 0) SetMatched(() => Pitch = pitch);
        OnPropertyChanged(nameof(IsKeyMatched));
        OnPropertyChanged(nameof(BeatKeyNote));
    }

    private void SetMatched(Action change)
    {
        _matchingKey = true;
        try { change(); }
        finally { _matchingKey = false; }
    }
}
