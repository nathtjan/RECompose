// SPDX-License-Identifier: AGPL-3.0-or-later
using RECompose.Core.Controls;
using RECompose.Core.Timecode;
using RECompose.Presentation.Mvvm;

namespace RECompose.Presentation.ViewModels;

/// <summary>
/// One level of the timecode and pad choices a song or a service entry can make for itself; every choice starts at "Settings",
/// which follows the next level up (entry, then song, then Settings).
/// </summary>
public sealed class OverridesEditor : ObservableObject
{
    private readonly Func<(TimecodeOverrides? Timecode, TransportOverrides? Transport)?> _read;
    private readonly Action<TimecodeOverrides?, TransportOverrides?> _write;
    private readonly Func<TimecodeRate> _rate;
    private string? _offsetEdit;

    internal OverridesEditor(string title, string explanation, Func<(TimecodeOverrides?, TransportOverrides?)?> read, Action<TimecodeOverrides?, TransportOverrides?> write, Func<TimecodeRate> rate)
    {
        Title = title;
        Explanation = explanation;
        _read = read;
        _write = write;
        _rate = rate;
    }

    public string Title { get; }
    public string Explanation { get; }

    /// <summary>False when there is nothing to edit (no entry loaded).</summary>
    public bool IsAvailable => _read() is not null;

    public static IReadOnlyList<Choice<TimecodeFollows?>> FollowChoices { get; } =
        [new("Settings", null), new("The recording (source time)", TimecodeFollows.AsWritten), new("What is heard (plan time)", TimecodeFollows.AsHeard)];

    public static IReadOnlyList<Choice<TimecodeRate?>> RateChoices { get; } =
        [new Choice<TimecodeRate?>("Settings", null), .. Enum.GetValues<TimecodeRate>().Select(r => new Choice<TimecodeRate?>(Smpte.DisplayName(r), r))];

    public static IReadOnlyList<Choice<PadOnTransport?>> PadChoices { get; } =
        [new("Settings", null), new("Keeps playing", PadOnTransport.Keep), new("Fades out", PadOnTransport.FadeOut), new("Stops", PadOnTransport.Stop)];

    public static IReadOnlyList<Choice<bool?>> PadOnPlayChoices { get; } =
        [new("Settings", null), new("Stays as it is", false), new("Starts in the song's key", true)];

    private TimecodeOverrides Timecode => _read()?.Timecode ?? new TimecodeOverrides();
    private TransportOverrides Transport => _read()?.Transport ?? new TransportOverrides();

    private void Change(Func<TimecodeOverrides, TimecodeOverrides>? timecode, Func<TransportOverrides, TransportOverrides>? transport, string name)
    {
        var tc = timecode?.Invoke(Timecode) ?? Timecode;
        var tr = transport?.Invoke(Transport) ?? Transport;
        // Nothing chosen is nothing stored.
        _write(tc == new TimecodeOverrides() ? null : tc, tr == new TransportOverrides() ? null : tr);
        OnPropertyChanged(name);
    }

    internal void Refresh()
    {
        _offsetEdit = null;
        foreach (var name in new[] { nameof(IsAvailable), nameof(Offset), nameof(OffsetError), nameof(Follows), nameof(Rate), nameof(PadOnPause), nameof(PadOnStop), nameof(PadOnPlay) })
            OnPropertyChanged(name);
    }

    /// <summary>Where this song starts, HH:MM:SS:FF; empty follows the service's timing.</summary>
    public string Offset
    {
        get => _offsetEdit ?? Timecode.Offset ?? string.Empty;
        set
        {
            var text = value?.Trim() ?? string.Empty;
            _offsetEdit = text;
            if (text.Length == 0 || Smpte.Parse(text, Timecode.Rate ?? _rate()) is not null)
            {
                _offsetEdit = null;
                Change(t => t with { Offset = text.Length == 0 ? null : text }, null, nameof(Offset));
            }

            OnPropertyChanged(nameof(OffsetError));
        }
    }

    public string? OffsetError => _offsetEdit is null ? null : "Not a timecode at this frame rate. Use HH:MM:SS:FF.";

    public Choice<TimecodeFollows?> Follows
    {
        get => FollowChoices.First(c => c.Value == Timecode.Follows);
        set => Change(t => t with { Follows = value.Value }, null, nameof(Follows));
    }

    public Choice<TimecodeRate?> Rate
    {
        get => RateChoices.First(c => c.Value == Timecode.Rate);
        set => Change(t => t with { Rate = value.Value }, null, nameof(Rate));
    }

    public Choice<PadOnTransport?> PadOnPause
    {
        get => PadChoices.First(c => c.Value == Transport.PadOnPause);
        set => Change(null, t => t with { PadOnPause = value.Value }, nameof(PadOnPause));
    }

    public Choice<PadOnTransport?> PadOnStop
    {
        get => PadChoices.First(c => c.Value == Transport.PadOnStop);
        set => Change(null, t => t with { PadOnStop = value.Value }, nameof(PadOnStop));
    }

    public Choice<bool?> PadOnPlay
    {
        get => PadOnPlayChoices.First(c => c.Value == Transport.PadStartsOnPlay);
        set => Change(null, t => t with { PadStartsOnPlay = value.Value }, nameof(PadOnPlay));
    }
}
