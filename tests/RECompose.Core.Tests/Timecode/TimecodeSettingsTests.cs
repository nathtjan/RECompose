// SPDX-License-Identifier: AGPL-3.0-or-later
using RECompose.Core.Controls;
using RECompose.Core.Persistence;
using RECompose.Core.Settings;
using RECompose.Core.Timecode;

namespace RECompose.Core.Tests.Timecode;

// The M11 settings: saved with the app settings, absent from older files, and overridden song by song.
public sealed class TimecodeSettingsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rec-tc-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) // Windows: a file still open
        {
        }
    }

    [Fact]
    public void The_timecode_transport_and_midi_settings_round_trip()
    {
        var store = new DataStore(_root);
        store.SaveSettings(new AppSettings
        {
            Transport = new TransportSettings { PadOnPause = PadOnTransport.FadeOut, PadFadeOutSec = 5, StopReturnsTo = StopReturnsTo.StayWhereItIs },
            Timecode = new TimecodeSettings { LtcChannel = 8, MtcPort = "Desk", Rate = TimecodeRate.Fps2997Drop, Follows = TimecodeFollows.AsHeard, WhilePaused = TimecodeWhilePaused.RepeatsLastFrame },
            MidiControl = new MidiControlSettings { AcceptMmc = true, MmcDeviceId = 5, ProgramChange = ProgramChangeTarget.Song, ClockPort = "Clock" },
        });

        var back = store.LoadSettings();
        Assert.Equal(PadOnTransport.FadeOut, back.Transport!.PadOnPause);
        Assert.Equal(StopReturnsTo.StayWhereItIs, back.Transport.StopReturnsTo);
        Assert.Equal(8, back.Timecode!.LtcChannel);
        Assert.Equal(TimecodeRate.Fps2997Drop, back.Timecode.Rate);
        Assert.Equal(TimecodeWhilePaused.RepeatsLastFrame, back.Timecode.WhilePaused);
        Assert.True(back.MidiControl!.AcceptMmc);
        Assert.Equal(ProgramChangeTarget.Song, back.MidiControl.ProgramChange);
    }

    [Fact]
    public void Settings_written_before_milestone_11_load_with_everything_off()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "settings.json"), """{ "schemaVersion": 2, "appearance": "dark" }""");
        var settings = new DataStore(_root).LoadSettings();
        Assert.Null(settings.Timecode);
        Assert.Null(settings.Transport);
        Assert.False((settings.Timecode ?? new TimecodeSettings()).IsOn);
    }

    [Fact]
    public void The_defaults_are_off_source_time_and_one_hour_between_songs()
    {
        var s = new TimecodeSettings();
        Assert.False(s.IsOn);
        Assert.Equal(TimecodeFollows.AsWritten, s.Follows);
        Assert.Equal(TimecodeTempoMode.FollowTempo, s.TempoMode);
        Assert.Equal(108000, s.ServiceStartFrames);
        Assert.Equal(108000, s.SongSpacingFrames);
        Assert.Equal(107892, (s with { Rate = TimecodeRate.Fps2997Drop }).SongSpacingFrames);
    }

    [Fact]
    public void An_entry_beats_the_song_beats_the_global_timecode_setting_and_the_offset_is_read_at_the_effective_rate()
    {
        var global = new TimecodeSettings { Follows = TimecodeFollows.AsWritten, Rate = TimecodeRate.Fps30 };
        var song = new TimecodeOverrides { Follows = TimecodeFollows.AsHeard, Offset = "03:10:00:00" };
        var entry = new TimecodeOverrides { Rate = TimecodeRate.Fps25 };

        Assert.Equal(TimecodeFollows.AsHeard, TimecodeOverrides.Resolve(global, song, null).Follows);
        var both = TimecodeOverrides.Resolve(global, song, entry);
        Assert.Equal(TimecodeRate.Fps25, both.Rate);
        Assert.Equal(3 * 3600 * 25 + 10 * 60 * 25, TimecodeOverrides.OffsetFrames(both, song, entry));
        Assert.Null(TimecodeOverrides.OffsetFrames(both, null, null));
    }
}
