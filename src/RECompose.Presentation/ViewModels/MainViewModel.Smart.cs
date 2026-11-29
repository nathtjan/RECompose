// SPDX-License-Identifier: AGPL-3.0-or-later
using RECompose.Core.Analysis;
using RECompose.Core.Library;
using RECompose.Presentation.Mvvm;
using RECompose.Presentation.Services;

namespace RECompose.Presentation.ViewModels;

/// <summary>
/// Milestone 12 on the Prepare screen: key, tempo and loudness from the audio after the click and the guide, the SONG
/// tab's suggestions, Accept, Clear detected values and the song's own switches. Every path asks
/// <see cref="AnalysisPolicy"/>, so a switch set to Off stops the job before it starts.
/// </summary>
public sealed partial class MainViewModel
{
    public AnalysisSettings AnalysisNow => _settings.Analysis ?? new AnalysisSettings();

    public RelayCommand AcceptKeyCommand => _acceptKey ??= new RelayCommand(AcceptKey, () => _song?.CanUseKey == true);
    public RelayCommand AcceptTempoCommand => _acceptTempo ??= new RelayCommand(AcceptTempo, () => _song?.CanUseTempo == true);
    public RelayCommand AcceptTempoMapCommand => _acceptMap ??= new RelayCommand(AcceptTempoMap, () => _song?.CanUseTempoMap == true);
    private RelayCommand? _acceptMap;

    public RelayCommand AcceptTrimCommand => _acceptTrim ??= new RelayCommand(AcceptTrim, () => _song?.CanTrim == true);
    public RelayCommand ClearDetectedCommand => _clearDetected ??= new RelayCommand(ClearDetected, () => _song?.CanClearDetected == true);
    public RelayCommand ReanalyseSmartCommand => _reanalyseSmart ??= new RelayCommand(() => _song is { } s ? SmartAnalyseAsync(s.Id, byHand: true) : Task.CompletedTask, () => _song is not null);

    private RelayCommand? _acceptKey, _acceptTempo, _acceptTrim, _clearDetected, _reanalyseSmart;

    /// <summary>Settings › Analysis changed: saved, and the loaded song's suggestions and the library's dots follow at once.</summary>
    internal void SetAnalysisSettings(AnalysisSettings settings)
    {
        UpdateSettings(s => s with { Analysis = settings });
        _song?.RefreshAnalysis();
        Sections.Refresh();
        foreach (var item in _allSongs)
            item.RefreshSuggestion();
        RaiseAnalysisCommands();
    }

    /// <summary>A library row whose suggestion dot follows Settings › Analysis.</summary>
    private SongItemViewModel NewSongItem(SongSummary summary) => new(summary) { AnalysisSettings = () => _settings.Analysis };

    /// <summary>Settings › Analysis "Re-analyse songs": every library song the switches let run, one after another.</summary>
    internal async Task ReanalyseAllSmartAsync()
    {
        foreach (var id in _allSongs.Select(s => s.Id).ToList())
            await SmartAnalyseAsync(id, byHand: false);
    }

    /// <summary>
    /// Key, tempo and loudness for one song, after the click and the guide and never while playing or in Perform (a
    /// queued job waits). With every feature off for the song nothing runs and nothing is logged.
    /// </summary>
    internal async Task SmartAnalyseAsync(string songId, bool byHand)
    {
        if (CurrentSong(songId) is not { } song || !AnalysisService.SmartRuns(song, _settings.Analysis))
        {
            if (byHand)
                ShowToast("Smart analysis is off for this song");
            return;
        }

        while (IsPlaying || IsPerform)
            await Task.Delay(TimeSpan.FromSeconds(2));

        await RunJobAsync(songId, "Listening for key and tempo", async () =>
        {
            var settings = _settings.Analysis;
            var result = await _analysis.SmartAsync(song, settings);
            _ui.Post(() => ApplySmart(songId, result, settings, byHand));
        });
    }

    private void ApplySmart(string songId, SmartResult result, AnalysisSettings? settings, bool byHand)
    {
        foreach (var problem in result.Problems)
            AppLog.Write("Analysis", $"{CurrentSong(songId)?.Title ?? "Song"}: {problem}");
        if (CurrentSong(songId) is not { } song)
            return;

        // The song may have changed while the job ran (a key typed by hand): merge against the newest copy.
        var (stored, applied, lines) = AnalysisPolicy.Merge(song, settings, result.Key, result.Tempo, result.Loudness, result.Trim, result.Vocal, result.Map);
        UpdateSong(songId, _ => stored);

        var heard = AnalysisText.Summary(stored, settings).Line;
        if (heard.Length > 0)
            AppLog.Write("Analysis", $"{song.Title}: {heard}");

        if (lines.Count > 0)
        {
            Commit($"{song.Title}: {string.Join(", ", lines)}", applied, []);
            ShowToast(string.Join(" · ", lines), canUndo: true);
        }
        else if (byHand)
            ShowToast(heard.Length > 0 ? heard : "Nothing new from the audio");

        _song?.RefreshAnalysis();
        RaiseAnalysisCommands();
    }

    private void AcceptKey()
    {
        if (_song?.Model is not { KeyAnalysis: { } analysis } song || _song.AnalysisSummary.KeyToUse is not { } key)
            return;
        Commit($"used key {key.ToDisplayString()} from the audio", AnalysisPolicy.AcceptKey(song, analysis with { Key = key.ToString() }), []);
        AfterAnalysisEdit($"Key {key.ToDisplayString()} from the audio");
    }

    private void AcceptTempo()
    {
        if (_song?.Model is not { } song || _song.AnalysisSummary.TempoToUse is not { } tempo)
            return;
        var bpm = Core.Timing.Format.Bpm(tempo.Bpm);
        Commit($"used {bpm} BPM from the audio", AnalysisPolicy.AcceptTempo(song, tempo), []);
        AfterAnalysisEdit($"{bpm} BPM from the audio");
    }

    private void AcceptTempoMap()
    {
        if (_song?.Model is not { } song || _song.AnalysisSummary.MapToUse is not { } map)
            return;
        Commit("used the tempo map", AnalysisPolicy.AcceptTempoMap(song, map), []);
        AfterAnalysisEdit($"Tempo map, {Core.Analysis.TempoMapFit.RangeText(map, song.BeatsPerBar)}");
    }

    private void AcceptTrim()
    {
        if (_song?.Model is not { } song || _song.AnalysisSummary.TrimToUse is not { } trim)
            return;
        Commit("trimmed the silence", AnalysisPolicy.AcceptTrim(song, trim), []);
        AfterAnalysisEdit(AnalysisPolicy.TrimText(trim, "Trimmed", song.DurationSec));
    }

    private void ClearDetected()
    {
        if (_song?.Model is not { } song || !AnalysisPolicy.HasDetected(song))
            return;
        Commit("cleared the detected values", AnalysisPolicy.ClearDetected(song), []);
        AfterAnalysisEdit("Detected values cleared");
    }

    /// <summary>The SONG tab's own switches: the whole song, or key, tempo or loudness alone, Off.</summary>
    internal void SetSongAnalysis(Func<SongAnalysisOverrides, SongAnalysisOverrides> change)
    {
        if (_song?.Model is not { } song)
            return;
        var after = change(song.Analysis ?? new SongAnalysisOverrides());
        Commit("changed smart analysis for this song", song with { Analysis = after == new SongAnalysisOverrides() ? null : after, UpdatedAt = DateTimeOffset.UtcNow }, []);
        _song.RefreshAnalysis();
        RaiseAnalysisCommands();
    }

    /// <summary>The transition that fits two entries, when transition suggestions may run for both songs.</summary>
    internal Core.Analysis.TransitionHint? TransitionHintFor(Song? song, Core.Services.ServiceEntry entry, Song? next, Core.Services.ServiceEntry? nextEntry) =>
        song is null || next is null || nextEntry is null
        || !AnalysisPolicy.Runs(_settings.Analysis, song, AnalysisFeature.Transitions)
        || !AnalysisPolicy.Runs(_settings.Analysis, next, AnalysisFeature.Transitions)
            ? null
            : Core.Analysis.TransitionHints.Suggest(song, entry, next, nextEntry);

    /// <summary>
    /// Key changes for this song (the SECTIONS KEY column). Off by default; turning it off puts every section back in
    /// the song's key in the same undo step.
    /// </summary>
    internal void SetKeyChanges(bool on)
    {
        if (_song?.Model is not { } song)
            return;
        var hadKeys = song.Sections.Any(s => s.Key is not null);
        var after = on
            ? song with { KeyChanges = true }
            : song with { KeyChanges = false, Sections = Core.Sections.SectionList.ClearKeys(song.Sections) };
        Commit(on ? "turned on key changes" : "turned off key changes", after with { UpdatedAt = DateTimeOffset.UtcNow }, []);
        if (!on && hadKeys)
            ShowToast("Every section is back in the song's key", canUndo: true);
    }

    private void AfterAnalysisEdit(string toast)
    {
        _song?.RefreshAnalysis();
        RaiseAnalysisCommands();
        ShowToast(toast, canUndo: true);
    }

    private void RaiseAnalysisCommands()
    {
        foreach (var c in new[] { AcceptKeyCommand, AcceptTempoCommand, AcceptTempoMapCommand, AcceptTrimCommand, ClearDetectedCommand, ReanalyseSmartCommand })
            c.Refresh();
    }
}
