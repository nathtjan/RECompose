// SPDX-License-Identifier: AGPL-3.0-or-later
namespace RECompose.Core.Controls;

/// <summary>Where the transport is. Play, Pause, Resume and Stop are idempotent against it: a doubled or lost message from a desk never flips it.</summary>
public enum TransportPhase
{
    Stopped,
    Playing,
    Paused,
}

public enum TransportCommand
{
    /// <summary>Starts from stopped, continues from paused.</summary>
    Play,
    Pause,

    /// <summary>Continues from paused only; never starts a stopped song.</summary>
    Resume,
    Stop,
}

public enum PadOnTransport
{
    Keep,
    FadeOut,
    Stop,
}

public enum StopReturnsTo
{
    StartOfSong,
    StartOfSection,
    StayWhereItIs,
}

/// <summary>What Pause, Stop and Resume do to the pad and where Stop goes. Applies to every source: screen, keys, MIDI, MMC, voice.</summary>
public sealed record TransportSettings
{
    public PadOnTransport PadOnPause { get; init; } = PadOnTransport.Keep;
    public PadOnTransport PadOnStop { get; init; } = PadOnTransport.FadeOut;

    /// <summary>Play from a stop starts the pad in the song's key, with the pad fade-in, when no pad sounds.</summary>
    public bool PadStartsOnPlay { get; init; }

    /// <summary>0.5–10 s.</summary>
    public double PadFadeOutSec { get; init; } = 3;

    /// <summary>On resume, a pad that Pause faded or stopped comes back with a fade; false starts it at full level.</summary>
    public bool PadFadeInOnResume { get; init; } = true;

    /// <summary>0.5–10 s.</summary>
    public double PadFadeInSec { get; init; } = 2;

    public StopReturnsTo StopReturnsTo { get; init; } = StopReturnsTo.StartOfSong;
}

/// <summary>A song's or a service entry's own choices; null takes the next level up.</summary>
public sealed record TransportOverrides
{
    public PadOnTransport? PadOnPause { get; init; }
    public PadOnTransport? PadOnStop { get; init; }
    public bool? PadStartsOnPlay { get; init; }
}

/// <summary>What the pad does for a command: nothing, or a fade (0 s = at once) to silence, or a fade back in.</summary>
public readonly record struct PadStep(PadOnTransport Action, double FadeSec, bool FadeIn = false)
{
    public static PadStep None { get; } = new(PadOnTransport.Keep, 0);
}

public static class TransportRules
{
    public const double MinFadeSec = 0.5;
    public const double MaxFadeSec = 10;

    /// <summary>Entry beats song beats global (the order key and tempo use).</summary>
    public static TransportSettings Resolve(TransportSettings global, TransportOverrides? song, TransportOverrides? entry) => global with
    {
        PadOnPause = entry?.PadOnPause ?? song?.PadOnPause ?? global.PadOnPause,
        PadOnStop = entry?.PadOnStop ?? song?.PadOnStop ?? global.PadOnStop,
        PadStartsOnPlay = entry?.PadStartsOnPlay ?? song?.PadStartsOnPlay ?? global.PadStartsOnPlay,
    };

    /// <summary>False when the command changes nothing in this phase: the caller does nothing at all.</summary>
    public static bool Applies(TransportCommand command, TransportPhase phase) => command switch
    {
        TransportCommand.Play => phase != TransportPhase.Playing,
        TransportCommand.Pause => phase == TransportPhase.Playing,
        TransportCommand.Resume => phase == TransportPhase.Paused,
        TransportCommand.Stop => phase != TransportPhase.Stopped,
        _ => false,
    };

    /// <summary>The phase after the command, which is the same phase when it does not apply.</summary>
    public static TransportPhase After(TransportCommand command, TransportPhase phase) => !Applies(command, phase) ? phase : command switch
    {
        TransportCommand.Play or TransportCommand.Resume => TransportPhase.Playing,
        TransportCommand.Pause => TransportPhase.Paused,
        _ => TransportPhase.Stopped,
    };

    /// <summary>
    /// The pad's part of a command. <paramref name="padWasCut"/> says whether the pause or stop before it faded or stopped the pad,
    /// so a resume brings back only what was taken away.
    /// </summary>
    public static PadStep Pad(TransportCommand command, TransportPhase phase, TransportSettings s, bool padWasCut = false)
    {
        if (!Applies(command, phase))
            return PadStep.None;
        switch (command)
        {
            case TransportCommand.Pause:
                return Cut(s.PadOnPause, s.PadFadeOutSec);
            case TransportCommand.Stop:
                return Cut(s.PadOnStop, s.PadFadeOutSec);
            default: // Play, Resume
                if (padWasCut)
                    return new PadStep(PadOnTransport.Keep, s.PadFadeInOnResume ? Clamp(s.PadFadeInSec) : 0, FadeIn: true);
                return command == TransportCommand.Play && phase == TransportPhase.Stopped && s.PadStartsOnPlay
                    ? new PadStep(PadOnTransport.Keep, Clamp(s.PadFadeInSec), FadeIn: true)
                    : PadStep.None;
        }
    }

    private static PadStep Cut(PadOnTransport action, double fadeSec) => action switch
    {
        PadOnTransport.FadeOut => new PadStep(action, Clamp(fadeSec)),
        PadOnTransport.Stop => new PadStep(action, 0),
        _ => PadStep.None,
    };

    private static double Clamp(double sec) => Math.Clamp(sec, MinFadeSec, MaxFadeSec);
}
