// SPDX-License-Identifier: AGPL-3.0-or-later
namespace RECompose.Core.Timecode;

/// <summary>What the timecode does while the transport waits: no new frames, the last frame again, or on as if playing.</summary>
public enum TimecodeWhilePaused
{
    Stops,
    RepeatsLastFrame,
    KeepsRunning,
}

/// <summary>Settings › Timecode. Off until an output is chosen: nothing reaches an output by surprise.</summary>
public sealed record TimecodeSettings
{
    /// <summary>The output channel (1-based) that carries LTC; null = no LTC.</summary>
    public int? LtcChannel { get; init; }

    /// <summary>−30…0 dBFS.</summary>
    public double LtcLevelDb { get; init; } = -12;

    /// <summary>The MIDI port that carries MTC; null = no MTC.</summary>
    public string? MtcPort { get; init; }

    public TimecodeRate Rate { get; init; } = TimecodeRate.Fps30;
    public TimecodeFollows Follows { get; init; } = TimecodeFollows.AsWritten;
    public TimecodeTempoMode TempoMode { get; init; } = TimecodeTempoMode.FollowTempo;
    public TimecodeServiceTiming ServiceTiming { get; init; } = TimecodeServiceTiming.EachSongFromItsOwnStart;

    /// <summary>The first song's start, as a label at <see cref="Rate"/>.</summary>
    public string ServiceStart { get; init; } = "01:00:00:00";

    /// <summary>One song's start to the next's with <see cref="TimecodeServiceTiming.EachSongFromItsOwnStart"/>.</summary>
    public string SongSpacing { get; init; } = "01:00:00:00";

    /// <summary>0–10 s of timecode before the song starts (kept in settings; the lead-in itself is the count-in).</summary>
    public double PreRollSec { get; init; } = 2;

    public TimecodeWhilePaused WhilePaused { get; init; } = TimecodeWhilePaused.Stops;

    /// <summary>A jump (a repeat, a skip) sends the new time; false keeps counting from where it was.</summary>
    public bool RelocateOnJump { get; init; } = true;

    public bool ShowInPerform { get; init; } = true;

    public bool IsOn => LtcChannel is not null || MtcPort is not null;

    /// <summary>The start of the first song, or midnight when the label is not valid at the rate.</summary>
    public long ServiceStartFrames => Smpte.Parse(ServiceStart, Rate) ?? 0;

    /// <summary>The spacing in frames; an hour when the label is not valid.</summary>
    public long SongSpacingFrames => Smpte.Parse(SongSpacing, Rate) ?? 3600L * Smpte.Nominal(Rate);
}

/// <summary>A song's or a service entry's own timecode choices; null takes the next level up.</summary>
public sealed record TimecodeOverrides
{
    /// <summary>Where this song starts, as a label at the effective rate.</summary>
    public string? Offset { get; init; }
    public TimecodeFollows? Follows { get; init; }
    public TimecodeRate? Rate { get; init; }

    /// <summary>The settings for one song: the entry beats the song beats the global setting.</summary>
    public static TimecodeSettings Resolve(TimecodeSettings global, TimecodeOverrides? song, TimecodeOverrides? entry) => global with
    {
        Rate = entry?.Rate ?? song?.Rate ?? global.Rate,
        Follows = entry?.Follows ?? song?.Follows ?? global.Follows,
    };

    /// <summary>The song's own start in frames at the rate in <paramref name="effective"/>; null = no offset of its own.</summary>
    public static long? OffsetFrames(TimecodeSettings effective, TimecodeOverrides? song, TimecodeOverrides? entry) =>
        Smpte.Parse(entry?.Offset ?? song?.Offset, effective.Rate);
}

/// <summary>Settings › MIDI: control messages in, the controller's lights, and MIDI clock out.</summary>
public sealed record MidiControlSettings
{
    /// <summary>Play, Stop, Pause and Locate from MIDI Machine Control. Off by default.</summary>
    public bool AcceptMmc { get; init; }

    /// <summary>The MMC device id to listen to, 0–126; 127 (all call) is always heard.</summary>
    public int? MmcDeviceId { get; init; }

    /// <summary>What a program change picks: nothing, the song in the service, or an arrangement variant.</summary>
    public ProgramChangeTarget ProgramChange { get; init; }

    /// <summary>The port that carries MIDI clock; null = none.</summary>
    public string? ClockPort { get; init; }

    public bool SongPositionPointer { get; init; } = true;
}

public enum ProgramChangeTarget
{
    Nothing,
    Song,
    Variant,
}
