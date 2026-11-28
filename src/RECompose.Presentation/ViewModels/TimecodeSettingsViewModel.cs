// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;
using RECompose.Core.Controls;
using RECompose.Core.Settings;
using RECompose.Core.Timecode;
using RECompose.Presentation.Mvvm;

namespace RECompose.Presentation.ViewModels;

/// <summary>A value with the words the Settings window shows for it.</summary>
public sealed record Choice<T>(string Name, T Value)
{
    public override string ToString() => Name;
}

/// <summary>
/// Settings for milestone 11, changed as they are edited: what Pause and Stop do to the pad (Controls), MMC, program change
/// and MIDI clock (MIDI), and timecode out (Timecode). Each change is saved and, where it reaches the engine, sent at once.
/// </summary>
public sealed class TimecodeSettingsViewModel : ObservableObject
{
    private readonly MainViewModel _main;

    internal TimecodeSettingsViewModel(MainViewModel main)
    {
        _main = main;
        main.Controls.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ControlsViewModel.MidiPorts))
                OnPropertyChanged(nameof(MidiPorts));
        };
    }

    /// <summary>"None", then the outputs the engine can open.</summary>
    public IReadOnlyList<string> MidiPorts => _main.Controls.MidiPorts;

    private static IReadOnlyList<Choice<T>> Choices<T>(params (string, T)[] values) => values.Select(v => new Choice<T>(v.Item1, v.Item2)).ToList();

    private static Choice<T> Pick<T>(IReadOnlyList<Choice<T>> choices, T value) => choices.FirstOrDefault(c => EqualityComparer<T>.Default.Equals(c.Value, value)) ?? choices[0];

    // ---- Pause and stop (Settings › Controls) --------------------------------------------------------

    private TransportSettings Transport => _main.CurrentSettings.Transport ?? new TransportSettings();

    private void ChangeTransport(Func<TransportSettings, TransportSettings> change, string name)
    {
        _main.UpdateSettings(s => s with { Transport = change(s.Transport ?? new TransportSettings()) });
        OnPropertyChanged(name);
    }

    public static IReadOnlyList<Choice<PadOnTransport>> PadActions { get; } =
        Choices(("Keeps playing", PadOnTransport.Keep), ("Fades out", PadOnTransport.FadeOut), ("Stops", PadOnTransport.Stop));

    public static IReadOnlyList<Choice<bool>> PadComesBack { get; } = Choices(("Fades back in", true), ("Starts at full level", false));

    public static IReadOnlyList<Choice<double>> FadeSeconds { get; } =
        Choices(("0.5 s", 0.5), ("1 s", 1.0), ("2 s", 2.0), ("3 s", 3.0), ("5 s", 5.0), ("8 s", 8.0), ("10 s", 10.0));

    public static IReadOnlyList<Choice<StopReturnsTo>> StopTargets { get; } =
        Choices(("Start of song", StopReturnsTo.StartOfSong), ("Start of section", StopReturnsTo.StartOfSection), ("Stays where it is", StopReturnsTo.StayWhereItIs));

    public Choice<PadOnTransport> PadOnPause
    {
        get => Pick(PadActions, Transport.PadOnPause);
        set => ChangeTransport(t => t with { PadOnPause = value.Value }, nameof(PadOnPause));
    }

    public Choice<PadOnTransport> PadOnStop
    {
        get => Pick(PadActions, Transport.PadOnStop);
        set => ChangeTransport(t => t with { PadOnStop = value.Value }, nameof(PadOnStop));
    }

    public Choice<double> PadFadeOut
    {
        get => Pick(FadeSeconds, Transport.PadFadeOutSec);
        set => ChangeTransport(t => t with { PadFadeOutSec = value.Value }, nameof(PadFadeOut));
    }

    public Choice<bool> PadOnResume
    {
        get => Pick(PadComesBack, Transport.PadFadeInOnResume);
        set => ChangeTransport(t => t with { PadFadeInOnResume = value.Value }, nameof(PadOnResume));
    }

    public Choice<double> PadFadeIn
    {
        get => Pick(FadeSeconds, Transport.PadFadeInSec);
        set => ChangeTransport(t => t with { PadFadeInSec = value.Value }, nameof(PadFadeIn));
    }

    public Choice<StopReturnsTo> StopTarget
    {
        get => Pick(StopTargets, Transport.StopReturnsTo);
        set => ChangeTransport(t => t with { StopReturnsTo = value.Value }, nameof(StopTarget));
    }

    // ---- MMC, program change and MIDI clock (Settings › MIDI) ---------------------------------------------

    private MidiControlSettings Midi => _main.CurrentSettings.MidiControl ?? new MidiControlSettings();

    private void ChangeMidi(Func<MidiControlSettings, MidiControlSettings> change, string name, bool reopen = false)
    {
        _main.UpdateSettings(s => s with { MidiControl = change(s.MidiControl ?? new MidiControlSettings()) });
        OnPropertyChanged(name);
        if (reopen)
            _main.ReopenTimecode();
    }

    public static IReadOnlyList<Choice<ProgramChangeTarget>> ProgramChangeTargets { get; } =
        Choices(("Nothing", ProgramChangeTarget.Nothing), ("A song in the service", ProgramChangeTarget.Song), ("An arrangement variant", ProgramChangeTarget.Variant));

    public static IReadOnlyList<Choice<int?>> MmcDevices { get; } =
        [new Choice<int?>("Any device", null), .. Enumerable.Range(0, 127).Select(i => new Choice<int?>($"Device {i.ToString(CultureInfo.InvariantCulture)}", i))];

    public bool AcceptMmc
    {
        get => Midi.AcceptMmc;
        set => ChangeMidi(m => m with { AcceptMmc = value }, nameof(AcceptMmc));
    }

    public Choice<int?> MmcDevice
    {
        get => MmcDevices.FirstOrDefault(c => c.Value == Midi.MmcDeviceId) ?? MmcDevices[0];
        set => ChangeMidi(m => m with { MmcDeviceId = value.Value }, nameof(MmcDevice));
    }

    public Choice<ProgramChangeTarget> ProgramChange
    {
        get => Pick(ProgramChangeTargets, Midi.ProgramChange);
        set => ChangeMidi(m => m with { ProgramChange = value.Value }, nameof(ProgramChange));
    }

    public string ClockPort
    {
        get => Midi.ClockPort ?? "None";
        set => ChangeMidi(m => m with { ClockPort = value is null or "None" ? null : value }, nameof(ClockPort), reopen: true);
    }

    public bool SongPositionPointer
    {
        get => Midi.SongPositionPointer;
        set => ChangeMidi(m => m with { SongPositionPointer = value }, nameof(SongPositionPointer), reopen: true);
    }

    // ---- Timecode (Settings › Timecode) ------------------------------------------------------------------

    private TimecodeSettings Timecode => _main.CurrentSettings.Timecode ?? new TimecodeSettings();

    private void ChangeTimecode(Func<TimecodeSettings, TimecodeSettings> change, string name)
    {
        _main.UpdateSettings(s => s with { Timecode = change(s.Timecode ?? new TimecodeSettings()) });
        OnPropertyChanged(name);
        _main.ReopenTimecode();
    }

    public static IReadOnlyList<Choice<int?>> LtcChannels { get; } =
        [new Choice<int?>("Off", null), .. Enumerable.Range(1, 32).Select(i => new Choice<int?>($"Output {i.ToString(CultureInfo.InvariantCulture)}", i))];

    public static IReadOnlyList<Choice<double>> LtcLevels { get; } =
        Choices(("−24 dBFS", -24.0), ("−18 dBFS", -18.0), ("−12 dBFS", -12.0), ("−6 dBFS", -6.0), ("0 dBFS", 0.0));

    public static IReadOnlyList<Choice<TimecodeRate>> Rates { get; } =
        Enum.GetValues<TimecodeRate>().Select(r => new Choice<TimecodeRate>(Smpte.DisplayName(r), r)).ToList();

    public static IReadOnlyList<Choice<TimecodeFollows>> FollowChoices { get; } =
        Choices(("The recording (source time)", TimecodeFollows.AsWritten), ("What is heard (plan time)", TimecodeFollows.AsHeard));

    public static IReadOnlyList<Choice<TimecodeTempoMode>> TempoModes { get; } =
        Choices(("Speed follows the tempo", TimecodeTempoMode.FollowTempo), ("Normal speed, relocated each section", TimecodeTempoMode.Normal));

    public static IReadOnlyList<Choice<TimecodeServiceTiming>> ServiceTimings { get; } =
        Choices(("Each song from its own start", TimecodeServiceTiming.EachSongFromItsOwnStart), ("Continuous through the service", TimecodeServiceTiming.Continuous));

    public static IReadOnlyList<Choice<double>> PreRolls { get; } =
        Choices(("None", 0.0), ("1 s", 1.0), ("2 s", 2.0), ("3 s", 3.0), ("5 s", 5.0), ("10 s", 10.0));

    public static IReadOnlyList<Choice<TimecodeWhilePaused>> PauseBehaviours { get; } =
        Choices(("Timecode stops", TimecodeWhilePaused.Stops), ("Last frame repeats", TimecodeWhilePaused.RepeatsLastFrame), ("Keeps running", TimecodeWhilePaused.KeepsRunning));

    public static IReadOnlyList<Choice<bool>> JumpBehaviours { get; } = Choices(("Jumps to the new time", true), ("Keeps counting", false));

    public Choice<int?> LtcChannel
    {
        get => LtcChannels.FirstOrDefault(c => c.Value == Timecode.LtcChannel) ?? LtcChannels[0];
        set => ChangeTimecode(t => t with { LtcChannel = value.Value }, nameof(LtcChannel));
    }

    public Choice<double> LtcLevel
    {
        get => Pick(LtcLevels, Timecode.LtcLevelDb);
        set => ChangeTimecode(t => t with { LtcLevelDb = value.Value }, nameof(LtcLevel));
    }

    public string MtcPort
    {
        get => Timecode.MtcPort ?? "None";
        set => ChangeTimecode(t => t with { MtcPort = value is null or "None" ? null : value }, nameof(MtcPort));
    }

    public Choice<TimecodeRate> Rate
    {
        get => Pick(Rates, Timecode.Rate);
        set
        {
            // The labels are kept when the rate changes: 01:00:00:00 stays 01:00:00:00 where it is a valid label.
            ChangeTimecode(t => t with { Rate = value.Value }, nameof(Rate));
            OnPropertyChanged(nameof(ServiceStartError));
            OnPropertyChanged(nameof(SongSpacingError));
        }
    }

    public Choice<TimecodeFollows> Follows
    {
        get => Pick(FollowChoices, Timecode.Follows);
        set => ChangeTimecode(t => t with { Follows = value.Value }, nameof(Follows));
    }

    public Choice<TimecodeTempoMode> TempoMode
    {
        get => Pick(TempoModes, Timecode.TempoMode);
        set => ChangeTimecode(t => t with { TempoMode = value.Value }, nameof(TempoMode));
    }

    public Choice<TimecodeServiceTiming> ServiceTiming
    {
        get => Pick(ServiceTimings, Timecode.ServiceTiming);
        set => ChangeTimecode(t => t with { ServiceTiming = value.Value }, nameof(ServiceTiming));
    }

    /// <summary>Saved only when it is a valid label at the rate; <see cref="ServiceStartError"/> says when it is not.</summary>
    public string ServiceStart
    {
        get => _serviceStartEdit ?? Timecode.ServiceStart;
        set
        {
            _serviceStartEdit = value;
            if (Smpte.Parse(value, Timecode.Rate) is not null)
            {
                _serviceStartEdit = null;
                ChangeTimecode(t => t with { ServiceStart = value.Trim() }, nameof(ServiceStart));
            }

            OnPropertyChanged(nameof(ServiceStartError));
        }
    }

    private string? _serviceStartEdit;
    private string? _spacingEdit;

    public string? ServiceStartError => _serviceStartEdit is null ? null : "Not a timecode at this frame rate. Use HH:MM:SS:FF.";

    public string SongSpacing
    {
        get => _spacingEdit ?? Timecode.SongSpacing;
        set
        {
            _spacingEdit = value;
            if (Smpte.Parse(value, Timecode.Rate) is not null)
            {
                _spacingEdit = null;
                ChangeTimecode(t => t with { SongSpacing = value.Trim() }, nameof(SongSpacing));
            }

            OnPropertyChanged(nameof(SongSpacingError));
        }
    }

    public string? SongSpacingError => _spacingEdit is null ? null : "Not a timecode at this frame rate. Use HH:MM:SS:FF.";

    public Choice<double> PreRoll
    {
        get => Pick(PreRolls, Timecode.PreRollSec);
        set => ChangeTimecode(t => t with { PreRollSec = value.Value }, nameof(PreRoll));
    }

    public Choice<TimecodeWhilePaused> WhilePaused
    {
        get => Pick(PauseBehaviours, Timecode.WhilePaused);
        set => ChangeTimecode(t => t with { WhilePaused = value.Value }, nameof(WhilePaused));
    }

    public Choice<bool> OnJump
    {
        get => Pick(JumpBehaviours, Timecode.RelocateOnJump);
        set => ChangeTimecode(t => t with { RelocateOnJump = value.Value }, nameof(OnJump));
    }

    public bool ShowInPerform
    {
        get => Timecode.ShowInPerform;
        set => ChangeTimecode(t => t with { ShowInPerform = value }, nameof(ShowInPerform));
    }
}
