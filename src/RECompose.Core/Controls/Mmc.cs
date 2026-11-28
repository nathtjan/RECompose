// SPDX-License-Identifier: AGPL-3.0-or-later
using RECompose.Core.Timecode;

namespace RECompose.Core.Controls;

public enum MmcCommand
{
    Stop,
    Play,
    Pause,
    Locate,
}

/// <summary>MIDI Machine Control in (M11): what a desk or a DAW can ask for, and who it may ask.</summary>
public static class Mmc
{
    /// <summary>The device id that means every device.</summary>
    public const int AllCall = 127;

    /// <summary>Null for a message that is not MMC or a command RECompose does not take. Deferred Play plays.</summary>
    public static MmcCommand? CommandOf(MidiMessage message) => message.Kind != ControlKind.Mmc ? null : message.Number switch
    {
        0x01 => MmcCommand.Stop,
        0x02 or 0x03 => MmcCommand.Play,
        0x09 => MmcCommand.Pause,
        0x44 => MmcCommand.Locate,
        _ => null,
    };

    /// <summary>MMC is heard when it is on and the message is for this device or for all of them (no device set: any).</summary>
    public static bool IsForUs(MidiMessage message, bool accept, int? deviceId) =>
        accept && message.Kind == ControlKind.Mmc && (deviceId is null || message.Channel == deviceId || message.Channel == AllCall);

    /// <summary>A locate's time as the engine packs it, as a label at <paramref name="rate"/>; null when it is not valid there.</summary>
    public static long? LocateFrames(MidiMessage message, TimecodeRate rate) =>
        Smpte.Parse($"{(message.Value >> 24) & 0x1f:00}:{(message.Value >> 16) & 0x7f:00}:{(message.Value >> 8) & 0x7f:00}:{message.Value & 0x7f:00}", rate);
}
