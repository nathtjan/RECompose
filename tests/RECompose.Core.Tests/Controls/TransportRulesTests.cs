// SPDX-License-Identifier: AGPL-3.0-or-later
using RECompose.Core.Controls;

namespace RECompose.Core.Tests.Controls;

// Idempotent transport commands and the pad's pause and stop rules (M11, LIVE-50…55).
public class TransportRulesTests
{
    private static readonly TransportSettings Defaults = new();

    [Theory]
    [InlineData(TransportCommand.Play, TransportPhase.Stopped, true)]
    [InlineData(TransportCommand.Play, TransportPhase.Paused, true)]
    [InlineData(TransportCommand.Play, TransportPhase.Playing, false)]
    [InlineData(TransportCommand.Pause, TransportPhase.Playing, true)]
    [InlineData(TransportCommand.Pause, TransportPhase.Paused, false)]
    [InlineData(TransportCommand.Pause, TransportPhase.Stopped, false)]
    [InlineData(TransportCommand.Resume, TransportPhase.Paused, true)]
    [InlineData(TransportCommand.Resume, TransportPhase.Stopped, false)]
    [InlineData(TransportCommand.Resume, TransportPhase.Playing, false)]
    [InlineData(TransportCommand.Stop, TransportPhase.Playing, true)]
    [InlineData(TransportCommand.Stop, TransportPhase.Paused, true)]
    [InlineData(TransportCommand.Stop, TransportPhase.Stopped, false)]
    public void A_command_applies_only_when_it_changes_the_transport(TransportCommand command, TransportPhase phase, bool applies)
        => Assert.Equal(applies, TransportRules.Applies(command, phase));

    [Fact]
    public void Sending_a_command_twice_ends_where_sending_it_once_does()
    {
        foreach (var command in Enum.GetValues<TransportCommand>())
            foreach (var start in Enum.GetValues<TransportPhase>())
            {
                var once = TransportRules.After(command, start);
                Assert.Equal(once, TransportRules.After(command, once));
            }
    }

    [Fact]
    public void Resume_never_starts_a_stopped_song_but_Play_does()
    {
        Assert.Equal(TransportPhase.Stopped, TransportRules.After(TransportCommand.Resume, TransportPhase.Stopped));
        Assert.Equal(TransportPhase.Playing, TransportRules.After(TransportCommand.Play, TransportPhase.Stopped));
    }

    [Fact]
    public void By_default_Pause_leaves_the_pad_and_Stop_fades_it()
    {
        Assert.Equal(PadStep.None, TransportRules.Pad(TransportCommand.Pause, TransportPhase.Playing, Defaults));
        Assert.Equal(new PadStep(PadOnTransport.FadeOut, 3), TransportRules.Pad(TransportCommand.Stop, TransportPhase.Playing, Defaults));
    }

    [Fact]
    public void Pause_can_fade_or_stop_the_pad_and_a_stop_pad_is_cut_at_once()
    {
        var fade = Defaults with { PadOnPause = PadOnTransport.FadeOut, PadFadeOutSec = 20 };
        Assert.Equal(new PadStep(PadOnTransport.FadeOut, TransportRules.MaxFadeSec), TransportRules.Pad(TransportCommand.Pause, TransportPhase.Playing, fade));
        var stop = Defaults with { PadOnPause = PadOnTransport.Stop };
        Assert.Equal(new PadStep(PadOnTransport.Stop, 0), TransportRules.Pad(TransportCommand.Pause, TransportPhase.Playing, stop));
    }

    [Fact]
    public void A_command_that_does_not_apply_leaves_the_pad_alone()
    {
        var fade = Defaults with { PadOnPause = PadOnTransport.FadeOut };
        Assert.Equal(PadStep.None, TransportRules.Pad(TransportCommand.Pause, TransportPhase.Paused, fade));
        Assert.Equal(PadStep.None, TransportRules.Pad(TransportCommand.Stop, TransportPhase.Stopped, fade));
    }

    [Fact]
    public void Resume_brings_back_only_a_pad_that_was_cut_and_fades_it_in_unless_told_not_to()
    {
        Assert.Equal(PadStep.None, TransportRules.Pad(TransportCommand.Resume, TransportPhase.Paused, Defaults, padWasCut: false));
        Assert.Equal(new PadStep(PadOnTransport.Keep, 2, FadeIn: true), TransportRules.Pad(TransportCommand.Resume, TransportPhase.Paused, Defaults, padWasCut: true));
        var abrupt = Defaults with { PadFadeInOnResume = false };
        Assert.Equal(new PadStep(PadOnTransport.Keep, 0, FadeIn: true), TransportRules.Pad(TransportCommand.Resume, TransportPhase.Paused, abrupt, padWasCut: true));
    }

    [Fact]
    public void Play_from_a_stop_starts_the_pad_with_the_fade_in_only_when_set()
    {
        Assert.Equal(PadStep.None, TransportRules.Pad(TransportCommand.Play, TransportPhase.Stopped, Defaults));
        var starts = Defaults with { PadStartsOnPlay = true, PadFadeInSec = 5 };
        Assert.Equal(new PadStep(PadOnTransport.Keep, 5, FadeIn: true), TransportRules.Pad(TransportCommand.Play, TransportPhase.Stopped, starts));
        Assert.Equal(PadStep.None, TransportRules.Pad(TransportCommand.Resume, TransportPhase.Paused, starts)); // a pause left the pad as it was
        Assert.True(TransportRules.Resolve(Defaults, new TransportOverrides { PadStartsOnPlay = true }, null).PadStartsOnPlay);
        Assert.False(TransportRules.Resolve(starts, null, new TransportOverrides { PadStartsOnPlay = false }).PadStartsOnPlay);
    }

    [Fact]
    public void A_service_entry_beats_the_song_beats_the_global_setting()
    {
        var global = Defaults with { PadOnPause = PadOnTransport.FadeOut };
        var song = new TransportOverrides { PadOnPause = PadOnTransport.Keep, PadOnStop = PadOnTransport.Stop };
        var entry = new TransportOverrides { PadOnPause = PadOnTransport.Stop };

        Assert.Equal(PadOnTransport.FadeOut, TransportRules.Resolve(global, null, null).PadOnPause);
        Assert.Equal(PadOnTransport.Keep, TransportRules.Resolve(global, song, null).PadOnPause);
        var both = TransportRules.Resolve(global, song, entry);
        Assert.Equal(PadOnTransport.Stop, both.PadOnPause);
        Assert.Equal(PadOnTransport.Stop, both.PadOnStop); // the entry set no stop rule: the song's
    }
}
