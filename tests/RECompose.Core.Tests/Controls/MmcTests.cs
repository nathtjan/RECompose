// SPDX-License-Identifier: AGPL-3.0-or-later
using RECompose.Core.Controls;
using RECompose.Core.Timecode;

namespace RECompose.Core.Tests.Controls;

// MIDI Machine Control in (M11).
public class MmcTests
{
    private static MidiMessage Message(int device, int command, int value = 0) => new(ControlKind.Mmc, device, command, value);

    [Theory]
    [InlineData(0x01, MmcCommand.Stop)]
    [InlineData(0x02, MmcCommand.Play)]
    [InlineData(0x03, MmcCommand.Play)]
    [InlineData(0x09, MmcCommand.Pause)]
    [InlineData(0x44, MmcCommand.Locate)]
    public void The_commands_a_desk_sends_become_transport_commands(int command, MmcCommand expected)
        => Assert.Equal(expected, Mmc.CommandOf(Message(1, command)));

    [Fact]
    public void Other_commands_and_other_messages_are_not_MMC_commands()
    {
        Assert.Null(Mmc.CommandOf(Message(1, 0x04))); // fast forward
        Assert.Null(Mmc.CommandOf(new MidiMessage(ControlKind.Note, 1, 0x02, 100)));
    }

    [Fact]
    public void MMC_is_heard_only_when_it_is_on_and_for_this_device_or_every_device()
    {
        Assert.False(Mmc.IsForUs(Message(1, 2), accept: false, deviceId: null));
        Assert.True(Mmc.IsForUs(Message(1, 2), accept: true, deviceId: null));
        Assert.True(Mmc.IsForUs(Message(5, 2), accept: true, deviceId: 5));
        Assert.False(Mmc.IsForUs(Message(6, 2), accept: true, deviceId: 5));
        Assert.True(Mmc.IsForUs(Message(Mmc.AllCall, 2), accept: true, deviceId: 5));
        Assert.False(Mmc.IsForUs(new MidiMessage(ControlKind.Note, 5, 2, 100), accept: true, deviceId: 5));
    }

    [Fact]
    public void A_locate_time_is_a_label_at_the_rate_and_not_a_label_that_does_not_exist()
    {
        var onePm = (1 << 24) | (0 << 16) | (0 << 8) | 0;
        Assert.Equal(108000, Mmc.LocateFrames(Message(1, 0x44, onePm), TimecodeRate.Fps30));
        Assert.Equal(90000, Mmc.LocateFrames(Message(1, 0x44, onePm), TimecodeRate.Fps25));
        var frame28 = (0 << 24) | (0 << 16) | (1 << 8) | 28;
        Assert.Null(Mmc.LocateFrames(Message(1, 0x44, frame28), TimecodeRate.Fps25)); // 25 fps has no frame 28
        var dropped = (0 << 24) | (1 << 16) | (0 << 8) | 1;
        Assert.Null(Mmc.LocateFrames(Message(1, 0x44, dropped), TimecodeRate.Fps2997Drop));
    }
}
