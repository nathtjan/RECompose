// SPDX-License-Identifier: AGPL-3.0-or-later
using RECompose.Core.Controls;
using RECompose.Core.Library;
using RECompose.Core.Planning;
using RECompose.Core.Services;
using RECompose.Core.Settings;
using RECompose.Core.Timecode;
using RECompose.Engine;
using RECompose.Presentation.Services;

namespace RECompose.Presentation.ViewModels;

// Transport rules (pad on pause and stop, where Stop goes) and timecode and MIDI clock out (M11).
public sealed partial class MainViewModel
{
    // ---- Pause, stop and the pad ---------------------------------------------------------------------

    private int? _padResumeKey; // the pad a pause took away, to bring back on resume

    internal int? PadResumeKeyForTests => _padResumeKey;

    internal TransportPhase CurrentPhase => State switch
    {
        TransportState.Playing => TransportPhase.Playing,
        TransportState.Paused => TransportPhase.Paused,
        _ => TransportPhase.Stopped,
    };

    /// <summary>The pad and stop rules for the loaded song: its entry beats the song beats the settings.</summary>
    internal TransportSettings TransportNow =>
        TransportRules.Resolve(_settings.Transport ?? new TransportSettings(), _song?.Model.Transport, _song?.Entry?.Transport);

    /// <summary>The pad's part of a transport command, the same whether it came from the screen, keys, MIDI, MMC or voice.</summary>
    internal async Task ApplyPadAsync(TransportCommand command, TransportPhase phase)
    {
        var step = TransportRules.Pad(command, phase, TransportNow, padWasCut: _padResumeKey is not null);
        var normal = (_settings.Pads ?? new PadSettings()).FadeSec;
        if (step.FadeIn)
        {
            // A cut pad comes back in its key; Play from a stop starts one in the song's key when none sounds.
            var key = _padResumeKey ?? (Pads.PlayingKey is null && CurrentPadSet is not null ? Pads.SongKey : null);
            if (key is not null)
            {
                await SendToEngineAsync(e => e.SetPadAsync(fadeSec: Math.Max(0.02, step.FadeSec))); // a fade is fixed when its command arrives
                await Pads.PlayAsync(key.Value);
                await SendToEngineAsync(e => e.SetPadAsync(fadeSec: normal));
            }

            _padResumeKey = null;
            return;
        }

        if (step.Action is PadOnTransport.FadeOut or PadOnTransport.Stop && Pads.PlayingKey is { } playing)
        {
            if (command == TransportCommand.Pause)
                _padResumeKey = playing;
            await SendToEngineAsync(e => e.SetPadAsync(fadeSec: Math.Max(0.02, step.FadeSec)));
            await Pads.StopAsync();
            await SendToEngineAsync(e => e.SetPadAsync(fadeSec: normal));
        }

        if (command == TransportCommand.Stop)
            _padResumeKey = null; // a stop is not a pause: the pad does not come back with Play
    }

    // ---- Timecode and MIDI clock (protocol 20) -----------------------------------------------------

    internal TimecodeSettings TimecodeNow => _settings.Timecode ?? new TimecodeSettings();

    internal MidiControlSettings MidiControlNow => _settings.MidiControl ?? new MidiControlSettings();

    private TimecodeRate _timecodeRate = TimecodeRate.Fps30;
    private string _timecodeText = string.Empty;

    /// <summary>The running timecode as the engine sends it; empty when nothing is sent.</summary>
    public string TimecodeText { get => _timecodeText; private set => Set(ref _timecodeText, value); }

    public bool HasTimecodeReadout => TimecodeNow is { IsOn: true, ShowInPerform: true };

    private long? _lastTimecode;

    internal void ApplyTimecode(long? counter)
    {
        TimecodeText = counter is { } c && HasTimecodeReadout ? Smpte.Format(c, _timecodeRate) : string.Empty;

        // The LOG tab: when timecode starts, when it stops, and when it jumps (a repeat, a skip, a locate).
        var fps = Smpte.Nominal(_timecodeRate);
        if (counter is { } now && _lastTimecode is null)
            AppLog.Entry("Transport", $"Timecode: starts at {Smpte.Format(now, _timecodeRate)} ({Smpte.DisplayName(_timecodeRate)} fps)");
        else if (counter is null && _lastTimecode is not null)
            AppLog.Entry("Transport", "Timecode: stopped");
        else if (counter is { } at && _lastTimecode is { } before && State == TransportState.Playing && (at < before - fps / 4 || at > before + 2 * fps))
            AppLog.Entry("Transport", $"Timecode: jumps to {Smpte.Format(at, _timecodeRate)}");
        _lastTimecode = counter;
    }

    /// <summary>
    /// The timecode map of a plan for the entry it plays: the entry's and the song's own choices over the settings, and
    /// where the song starts (its own offset, else its place in the service).
    /// </summary>
    private (IReadOnlyList<TimecodePiece>? Pieces, TimecodeRate Rate) TimecodeFor(SongPlan plan, Song song, ServiceEntry? entry)
    {
        var global = TimecodeNow;
        if (!global.IsOn)
            return (null, global.Rate);
        var effective = TimecodeOverrides.Resolve(global, song.Timecode, entry?.Timecode);
        var start = TimecodeStart(effective, song, entry);
        return (TimecodeMap.Build(plan, effective.Rate, effective.Follows, effective.TempoMode, start, effective.RelocateOnJump), effective.Rate);
    }

    private long TimecodeStart(TimecodeSettings effective, Song song, ServiceEntry? entry)
    {
        if (TimecodeOverrides.OffsetFrames(effective, song.Timecode, entry?.Timecode) is { } own)
            return own;
        if (entry is null || LoadedService is not { } service)
            return effective.ServiceStartFrames;
        var index = service.Entries.FindIndex(e => e.Id == entry.Id);
        if (index < 0)
            return effective.ServiceStartFrames;

        var songs = service.Entries.Select(e =>
        {
            var s = SongOf(e.SongId);
            var settings = TimecodeOverrides.Resolve(effective, s?.Timecode, e.Timecode);
            var duration = effective.ServiceTiming == TimecodeServiceTiming.Continuous && s is not null ? EntryPlan.Build(e, s).HeardDurationSec : 0;
            return (TimecodeOverrides.OffsetFrames(settings, s?.Timecode, e.Timecode), duration);
        }).ToList();
        return TimecodeMap.Starts(effective.Rate, effective.ServiceTiming, effective.ServiceStartFrames, effective.SongSpacingFrames, songs)[index];
    }

    /// <summary>Tells the engine where LTC, MTC and MIDI clock go (Settings › Timecode and › MIDI).</summary>
    internal async Task OpenTimecodeAsync(EngineClient engine)
    {
        var tc = TimecodeNow;
        var midi = MidiControlNow;
        try
        {
            var mtcOpen = await engine.SetTimecodeAsync(tc.LtcChannel is { } c ? c - 1 : null, tc.LtcLevelDb, tc.MtcPort, tc.WhilePaused, isVirtual: tc.MtcPort is not null && tc.MtcPort.StartsWith("RECompose", StringComparison.Ordinal));
            var clockOpen = await engine.SetMidiClockAsync(midi.ClockPort, midi.SongPositionPointer, isVirtual: midi.ClockPort is not null && midi.ClockPort.StartsWith("RECompose", StringComparison.Ordinal));
            if (!string.IsNullOrEmpty(tc.MtcPort) && !mtcOpen)
                AppLog.Write("Controls", $"MTC out: can't open {tc.MtcPort}");
            if (!string.IsNullOrEmpty(midi.ClockPort) && !clockOpen)
                AppLog.Write("Controls", $"MIDI clock out: can't open {midi.ClockPort}");
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineDisconnectedException or OperationCanceledException)
        {
            AppLog.Error("Controls", ex);
        }
    }

    /// <summary>The timecode or clock settings changed: the outputs and the plan (the map) are sent again.</summary>
    internal void ReopenTimecode()
    {
        OnPropertyChanged(nameof(HasTimecodeReadout));
        if (_engine is not { } engine)
            return;
        _ = OpenTimecodeAsync(engine);
        if (IsPlaying && _sent is { } sent)
        {
            // Playing: the plan in play again (live changes kept), taking effect when the current item ends (ARR-90).
            var index = sent.Plan.ItemIndexAt(_planPosition);
            PlanSend = SendPlanAsync(null, sent.Plan, sent.SwapAt ?? (index >= 0 ? sent.Plan.Items[index].PlanEnd : null));
        }
        else
            PlanSend = SendPlanAsync(_planPosition);
    }

    // ---- A song's and an entry's own choices (the TIMECODE tab) ----------------------------------------------

    private OverridesEditor? _songOverrides, _entryOverrides;

    /// <summary>The loaded song's own choices; an entry's beat them.</summary>
    public OverridesEditor SongOverrides => _songOverrides ??= new OverridesEditor(
        "THIS SONG", "Used in every service that does not say otherwise.",
        () => _song is { } s ? (s.Model.Timecode, s.Model.Transport) : null,
        (timecode, transport) =>
        {
            if (_song is { } s)
                Commit($"Timecode and pad of {s.Model.Title}", s.Model with { Timecode = timecode, Transport = transport, UpdatedAt = DateTimeOffset.UtcNow }, []);
        },
        () => TimecodeNow.Rate);

    /// <summary>The loaded service entry's own choices.</summary>
    public OverridesEditor EntryOverrides => _entryOverrides ??= new OverridesEditor(
        "THIS SERVICE ENTRY", "This song in this service only.",
        () => LoadedEntry is { } e ? (e.Timecode, e.Transport) : null,
        (timecode, transport) =>
        {
            if (LoadedEntry is { } e)
                UpdateServiceEntry(e.Id, "Timecode and pad", x => x with { Timecode = timecode, Transport = transport });
        },
        () => TimecodeNow.Rate);

    public IReadOnlyList<OverridesEditor> OverrideEditors => [SongOverrides, EntryOverrides];

    private void RefreshOverrides()
    {
        _songOverrides?.Refresh();
        _entryOverrides?.Refresh();
    }

    // ---- MIDI Machine Control and program change ------------------------------------------------------

    /// <summary>A desk or a DAW's transport. The same idempotent commands as a binding's, ignored unless MMC is on in Settings › MIDI.</summary>
    internal void HandleMmc(MidiMessage message)
    {
        var midi = MidiControlNow;
        if (!Mmc.IsForUs(message, midi.AcceptMmc, midi.MmcDeviceId) || Mmc.CommandOf(message) is not { } command)
            return;
        AppLog.Write("Controls", $"MMC: {command}");
        _ = command switch
        {
            MmcCommand.Play => TransportAsync(TransportCommand.Play),
            MmcCommand.Pause => TransportAsync(TransportCommand.Pause),
            MmcCommand.Stop => StopFromDeskAsync(),
            _ => LocateFromDeskAsync(message),
        };
    }

    private Task StopFromDeskAsync()
    {
        if (!IsServiceLock)
            return TransportAsync(TransportCommand.Stop);
        ShowToast("Stop needs a held press in Service lock.");
        return Task.CompletedTask;
    }

    /// <summary>A locate to a timecode: the first place at or after the playhead where the map reaches it.</summary>
    private async Task LocateFromDeskAsync(MidiMessage message)
    {
        if (_song is not { } song || IsServiceLock)
            return;
        var effective = TimecodeOverrides.Resolve(TimecodeNow, song.Model.Timecode, song.Entry?.Timecode);
        if (Mmc.LocateFrames(message, effective.Rate) is not { } frames)
            return;
        var (pieces, _) = TimecodeFor(song.Plan, song.Model, song.Entry);
        if (pieces is not null && TimecodeMap.PlanAt(pieces, frames, _planPosition) is { } plan)
            await SeekPlanAsync(plan);
    }

    /// <summary>A program change nothing is bound to picks a song of the service or a variant, as Settings › MIDI says (the first is 0).</summary>
    internal void ProgramChange(int program)
    {
        switch (MidiControlNow.ProgramChange)
        {
            case ProgramChangeTarget.Song when LoadedService?.Entries.ElementAtOrDefault(program) is { } entry:
                if (IsServiceLock && IsPlaying)
                    ShowToast("Changing song needs a held press in Service lock.");
                else
                    _ = LoadEntryAsync(entry.Id);
                break;
            case ProgramChangeTarget.Variant when _song is { } song:
                var variant = program == 0 ? null : song.Model.Arrangements.ElementAtOrDefault(program - 1);
                if (IsServiceLock && IsPlaying)
                    ShowToast("Changing the arrangement needs a held press in Service lock.");
                else if (program == 0 || variant is not null)
                {
                    if (song.Entry is { } entry)
                        SetEntryArrangement(entry.Id, variant is null ? ArrangementChoice.AsWritten : ArrangementChoice.OfVariant(variant.Id), variant?.Name);
                    else
                        SelectVariant(variant?.Id);
                }

                break;
        }
    }
}
