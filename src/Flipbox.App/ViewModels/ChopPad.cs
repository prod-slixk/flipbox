using CommunityToolkit.Mvvm.ComponentModel;

namespace Flipbox.App.ViewModels;

/// <summary>One of the 16 pads. The pads stay; the chops on them change with the loop and the page.</summary>
public sealed partial class ChopPad(char key) : ObservableObject
{
    /// <summary>The key that plays it: "1" … "V".</summary>
    public string KeyText { get; } = key.ToString();

    /// <summary>Which of the loop's chops it holds, counted from 1; 0 when it is empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChop))]
    [NotifyPropertyChangedFor(nameof(Name))]
    [NotifyPropertyChangedFor(nameof(LeaveOutName))]
    private int _number;

    /// <summary>The chop isn't saved with the others.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name))]
    [NotifyPropertyChangedFor(nameof(LeaveOutName))]
    private bool _isLeftOut;

    [ObservableProperty]
    private bool _isPlaying;

    /// <summary>The picture of its chop: bar heights, 0 to 1 for the loudest part of any chop of this loop.</summary>
    [ObservableProperty]
    private IReadOnlyList<double> _wave = Array.Empty<double>();

    public bool HasChop => Number > 0;

    /// <summary>For screen readers.</summary>
    public string Name => !HasChop ? $"Key {KeyText}, empty" : $"Chop {Number}, key {KeyText}{(IsLeftOut ? ", left out" : "")}";
    /// <summary>What its corner button does, for screen readers.</summary>
    public string LeaveOutName => $"{(IsLeftOut ? "Put back" : "Leave out")} chop {Number}";

    public string ToolTip { get; } = $"Click or press {key} to play it, or drag it into your DAW";
    public string LeaveOutToolTip { get; } = $"Leave it out of “Save chops”, or put it back (Shift+{key})";
}
