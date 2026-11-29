// SPDX-License-Identifier: AGPL-3.0-or-later
using RECompose.Core.Library;
using RECompose.Core.Sections;

namespace RECompose.Core.Analysis;

/// <summary>What a smart analysis feature may do: not run, show what it found, or fill in unknown values.</summary>
public enum AnalysisMode
{
    Off,
    Suggest,
    Apply,
}

public enum AnalysisFeature
{
    Key,
    Tempo,
    TempoMap,
    Sections,
    Loudness,
    Trim,
    TrackRoles,
    Transitions,
    SingerRange,
}

/// <summary>Where a song value came from, as the policy sees it.</summary>
public enum FieldSource
{
    Unknown,
    Assumed,
    FileName,
    Click,
    Detected,
    Manual,
}

public enum AnalysisDecision
{
    Skip,
    Suggest,
    Apply,
}

/// <summary>Settings › Analysis: the master switch and each feature's Off · Suggest · Apply.</summary>
public sealed record AnalysisSettings
{
    /// <summary>Off: RECompose uses only the file names, the click and the guide, as before.</summary>
    public bool Enabled { get; init; } = true;

    public AnalysisMode Key { get; init; } = AnalysisMode.Suggest;
    public AnalysisMode Tempo { get; init; } = AnalysisMode.Suggest;
    public AnalysisMode TempoMap { get; init; } = AnalysisMode.Off;
    public AnalysisMode Sections { get; init; } = AnalysisMode.Suggest;
    public AnalysisMode Loudness { get; init; } = AnalysisMode.Off;
    public AnalysisMode Trim { get; init; } = AnalysisMode.Suggest;
    public AnalysisMode TrackRoles { get; init; } = AnalysisMode.Suggest;
    public AnalysisMode Transitions { get; init; } = AnalysisMode.Suggest;
    public AnalysisMode SingerRange { get; init; } = AnalysisMode.Off;

    /// <summary>−23 … −10 LUFS.</summary>
    public double LoudnessTargetLufs { get; init; } = -16;

    public AnalysisMode For(AnalysisFeature feature) => feature switch
    {
        AnalysisFeature.Key => Key,
        AnalysisFeature.Tempo => Tempo,
        AnalysisFeature.TempoMap => TempoMap,
        AnalysisFeature.Sections => Sections,
        AnalysisFeature.Loudness => Loudness,
        AnalysisFeature.Trim => Trim,
        AnalysisFeature.TrackRoles => TrackRoles,
        AnalysisFeature.Transitions => Transitions,
        _ => SingerRange,
    };

    public AnalysisSettings With(AnalysisFeature feature, AnalysisMode mode) => feature switch
    {
        AnalysisFeature.Key => this with { Key = mode },
        AnalysisFeature.Tempo => this with { Tempo = mode },
        AnalysisFeature.TempoMap => this with { TempoMap = mode },
        AnalysisFeature.Sections => this with { Sections = mode },
        AnalysisFeature.Loudness => this with { Loudness = mode },
        AnalysisFeature.Trim => this with { Trim = mode },
        AnalysisFeature.TrackRoles => this with { TrackRoles = mode },
        AnalysisFeature.Transitions => this with { Transitions = mode },
        _ => this with { SingerRange = mode },
    };

    /// <summary>The features that only ever suggest: their results are never written into a song.</summary>
    public static bool SuggestOnly(AnalysisFeature feature) =>
        feature is AnalysisFeature.Sections or AnalysisFeature.Transitions or AnalysisFeature.SingerRange;
}

/// <summary>The SONG tab's switches: the whole song, or key, tempo and loudness alone, set to Off (null or false = use settings).</summary>
public sealed record SongAnalysisOverrides
{
    public bool Off { get; init; }
    public bool KeyOff { get; init; }
    public bool TempoOff { get; init; }
    public bool LoudnessOff { get; init; }
}

/// <summary>
/// The only place that decides whether an analysis may run and whether its result may change a song. Every job and the
/// Assistant ask here, so a switch set to Off cannot be bypassed.
/// </summary>
public static class AnalysisPolicy
{
    /// <summary>The feature's mode for this song: the master switch, then the song's override, then the feature's switch.</summary>
    public static AnalysisMode Mode(AnalysisSettings? settings, Song? song, AnalysisFeature feature)
    {
        var s = settings ?? new AnalysisSettings();
        if (!s.Enabled)
            return AnalysisMode.Off;
        if (song?.Analysis is { } o && (o.Off
            || (o.KeyOff && feature == AnalysisFeature.Key)
            || (o.TempoOff && feature is AnalysisFeature.Tempo or AnalysisFeature.TempoMap)
            || (o.LoudnessOff && feature == AnalysisFeature.Loudness)))
            return AnalysisMode.Off;
        var mode = s.For(feature);
        return mode == AnalysisMode.Apply && AnalysisSettings.SuggestOnly(feature) ? AnalysisMode.Suggest : mode;
    }

    public static bool Runs(AnalysisSettings? settings, Song? song, AnalysisFeature feature) =>
        Mode(settings, song, feature) != AnalysisMode.Off;

    /// <summary>
    /// What a detection may do to a value from <paramref name="source"/>. A value set by hand or read from a name is
    /// never replaced, only suggested against; the click always wins over a tempo from the audio.
    /// </summary>
    public static AnalysisDecision Decide(AnalysisSettings? settings, Song? song, AnalysisFeature feature, FieldSource source) =>
        Mode(settings, song, feature) switch
        {
            AnalysisMode.Off => AnalysisDecision.Skip,
            _ when source == FieldSource.Click && feature == AnalysisFeature.Tempo => AnalysisDecision.Skip, // a map from a drifting click is still the click
            AnalysisMode.Apply when source is FieldSource.Unknown or FieldSource.Assumed or FieldSource.Detected => AnalysisDecision.Apply,
            _ => AnalysisDecision.Suggest,
        };

    /// <summary>A key cleared by hand counts as set by hand.</summary>
    public static FieldSource KeyField(Song song) =>
        song.KeySource == KeySource.Manual ? FieldSource.Manual
        : !Music.Key.TryParse(song.OriginalKey, out _) ? FieldSource.Unknown
        : song.KeySource == KeySource.Detected ? FieldSource.Detected
        : FieldSource.FileName;

    public static FieldSource TempoField(Song song) => song.TempoSource switch
    {
        TempoSource.Click => FieldSource.Click,
        TempoSource.Manual => FieldSource.Manual,
        TempoSource.Detected => FieldSource.Detected,
        _ when song.TempoAssumed || song.TempoSource == TempoSource.Assumed => FieldSource.Assumed,
        _ => FieldSource.FileName,
    };

    // ---- Results -------------------------------------------------------------------------------

    /// <summary>
    /// A finished analysis against the song. <c>Stored</c> keeps what was heard for the SONG tab (a suggestion changes
    /// nothing else); <c>Applied</c> also fills in the values the policy lets it, which only happens for a confident
    /// result. <c>Lines</c> say what was applied, for the toast and the log.
    /// </summary>
    public static (Song Stored, Song Applied, List<string> Lines) Merge(Song song, AnalysisSettings? settings,
        KeyAnalysis? key, TempoAnalysis? tempo, LoudnessAnalysis? loudness, TrimResult? trim = null, VocalRange? vocal = null,
        List<double>? map = null)
    {
        var stored = song;
        if (vocal is not null && vocal != song.VocalRange && Runs(settings, song, AnalysisFeature.SingerRange))
            stored = stored with { VocalRange = vocal };
        if (map is not null && !(song.HeardBarTimes?.SequenceEqual(map) ?? false) && Runs(settings, song, AnalysisFeature.TempoMap))
            stored = stored with { HeardBarTimes = map };
        if (Runs(settings, song, AnalysisFeature.Trim) && trim != song.TrimAnalysis)
            stored = stored with { TrimAnalysis = trim }; // unchanged stays the same instance: nothing to save or rebuild
        if (key is not null && Runs(settings, song, AnalysisFeature.Key))
            stored = stored with { KeyAnalysis = key with { ReplacedKey = song.KeyAnalysis?.ReplacedKey } };
        if (tempo is not null && Runs(settings, song, AnalysisFeature.Tempo))
            stored = stored with { TempoAnalysis = tempo with { Replaced = song.TempoAnalysis?.Replaced } };
        if (loudness is not null && Runs(settings, song, AnalysisFeature.Loudness))
            stored = stored with { Loudness = loudness };

        var applied = stored;
        var lines = new List<string>();
        if (key is not null && !key.NeedsReview && Music.Key.TryParse(key.Key, out var heard)
            && Decide(settings, song, AnalysisFeature.Key, KeyField(song)) == AnalysisDecision.Apply
            && !(Music.Key.TryParse(song.OriginalKey, out var current) && current == heard))
        {
            applied = AcceptKey(applied, applied.KeyAnalysis!);
            lines.Add($"Key {heard.ToDisplayString()} from the audio");
        }
        if (tempo is not null && !tempo.NeedsReview
            && Decide(settings, song, AnalysisFeature.Tempo, TempoField(song)) == AnalysisDecision.Apply
            && Math.Abs(song.Bpm - tempo.Bpm) >= 0.05)
        {
            applied = AcceptTempo(applied, applied.TempoAnalysis!);
            lines.Add($"{Timing.Format.Bpm(tempo.Bpm)} BPM from the audio");
        }
        if (loudness is not null
            && Decide(settings, song, AnalysisFeature.Loudness, song.LoudnessOffsetDb is null ? FieldSource.Unknown : FieldSource.Detected) == AnalysisDecision.Apply
            && LoudnessOffset(loudness, (settings ?? new()).LoudnessTargetLufs) is { } offset && offset != song.LoudnessOffsetDb)
        {
            applied = applied with { LoudnessOffsetDb = offset };
            lines.Add($"Level {AnalysisText.Db(offset)} to match {(settings ?? new()).LoudnessTargetLufs:0} LUFS".Replace("-", "−", StringComparison.Ordinal));
        }
        if (map is not null
            && Decide(settings, song, AnalysisFeature.TempoMap, song.BarTimes is null ? FieldSource.Unknown : FieldSource.Detected) == AnalysisDecision.Apply
            && !(song.BarTimes?.SequenceEqual(map) ?? false))
        {
            applied = AcceptTempoMap(applied, map);
            lines.Add($"Tempo map, {TempoMapFit.RangeText(map, song.BeatsPerBar)}");
        }
        if (trim is not null
            && Decide(settings, song, AnalysisFeature.Trim, song.StartSec is null && song.EndSec is null ? FieldSource.Unknown : FieldSource.Detected) == AnalysisDecision.Apply
            && (trim.StartSec != song.StartSec || trim.EndSec != song.EndSec))
        {
            applied = AcceptTrim(applied, trim);
            lines.Add(TrimText(trim, "Trimmed", song.DurationSec));
        }
        return (stored, applied, lines);
    }

    /// <summary>The song starting and ending where the trim says.</summary>
    /// <summary>The song on a tempo map: the first downbeat moves to the map's nearest bar line, sections onto its bars.</summary>
    public static Song AcceptTempoMap(Song song, List<double> bars)
    {
        var downbeat = bars.MinBy(b => Math.Abs(b - song.FirstDownbeatSec));
        return Resnap(song with { BarTimes = bars, FirstDownbeatSec = downbeat, UpdatedAt = DateTimeOffset.UtcNow });
    }

    public static Song AcceptTrim(Song song, TrimResult trim) =>
        song with { StartSec = trim.StartSec, EndSec = trim.EndSec, UpdatedAt = DateTimeOffset.UtcNow };

    /// <summary>"Trimmed 4.2 s at the start and 6.0 s at the end".</summary>
    public static string TrimText(TrimResult trim, string verb, double? durationSec = null)
    {
        var parts = new List<string>();
        if (trim.StartSec is { } s)
            parts.Add($"{s.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)} s at the start");
        if (trim.EndSec is { } e)
            parts.Add(durationSec is { } d
                ? $"{(d - e).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)} s at the end"
                : "the silence at the end");
        return $"{verb} {string.Join(" and ", parts)}";
    }

    /// <summary>
    /// The level change that brings the song to the target, limited so the true peak stays under −1 dBTP; null for
    /// silence. Rounded to 0.1 dB.
    /// </summary>
    public static double? LoudnessOffset(LoudnessAnalysis loudness, double targetLufs)
    {
        if (loudness.IntegratedLufs <= -70)
            return null;
        var offset = Math.Min(targetLufs - loudness.IntegratedLufs, -1 - loudness.TruePeakDb);
        return Math.Round(offset, 1);
    }

    // ---- Accepting and clearing ------------------------------------------------------------------

    /// <summary>The song with the detected key as its key; the key it replaces is kept for Clear detected values.</summary>
    public static Song AcceptKey(Song song, KeyAnalysis analysis) => song with
    {
        OriginalKey = analysis.Key,
        KeySource = KeySource.Detected,
        KeyAnalysis = song.KeySource == KeySource.Detected
            ? analysis with { ReplacedKey = song.KeyAnalysis?.ReplacedKey }
            : analysis with { ReplacedKey = song.OriginalKey },
        UpdatedAt = DateTimeOffset.UtcNow,
    };

    /// <summary>The song on the detected grid, sections moved onto the new bar lines; the grid it replaces is kept.</summary>
    public static Song AcceptTempo(Song song, TempoAnalysis analysis)
    {
        var before = song.TempoSource == TempoSource.Detected && song.TempoAnalysis?.Replaced is { } kept
            ? kept
            : new TempoBefore(song.Bpm, song.BeatsPerBar, song.FirstDownbeatSec, song.TempoSource, song.TempoAssumed, song.MeterAssumed);
        var updated = song with
        {
            Bpm = analysis.Bpm,
            BeatsPerBar = analysis.BeatsPerBar,
            FirstDownbeatSec = analysis.FirstDownbeatSec,
            TempoSource = TempoSource.Detected,
            TempoAssumed = false,
            MeterAssumed = false,
            TempoAnalysis = analysis with { Replaced = before },
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        return Resnap(updated);
    }

    /// <summary>Every value that came from analysis back to what it was before: the file name, the click or assumed.</summary>
    public static Song ClearDetected(Song song)
    {
        var updated = song;
        if (song.KeySource == KeySource.Detected)
            updated = updated with { OriginalKey = song.KeyAnalysis?.ReplacedKey, KeySource = KeySource.FileName };
        if (song.TempoSource == TempoSource.Detected)
        {
            var b = song.TempoAnalysis?.Replaced ?? new TempoBefore(120, 4, 0, TempoSource.Assumed, true, true);
            updated = Resnap(updated with
            {
                Bpm = b.Bpm,
                BeatsPerBar = b.BeatsPerBar,
                FirstDownbeatSec = b.FirstDownbeatSec,
                TempoSource = b.Source,
                TempoAssumed = b.Assumed,
                MeterAssumed = b.MeterAssumed,
            });
        }
        if (updated.LoudnessOffsetDb is not null)
            updated = updated with { LoudnessOffsetDb = null };
        if (updated.StartSec is not null || updated.EndSec is not null)
            updated = updated with { StartSec = null, EndSec = null };
        if (updated.BarTimes is not null)
            updated = Resnap(updated with { BarTimes = null });
        return ReferenceEquals(updated, song) ? song : updated with { UpdatedAt = DateTimeOffset.UtcNow };
    }

    /// <summary>True when the song has a value that Clear detected values would put back.</summary>
    public static bool HasDetected(Song song) =>
        song.KeySource == KeySource.Detected || song.TempoSource == TempoSource.Detected || song.BarTimes is not null
        || song.LoudnessOffsetDb is not null || song.StartSec is not null || song.EndSec is not null;

    private static Song Resnap(Song song) =>
        song.Sections.Count == 0 ? song : song with { Sections = SectionList.Resnap(song.Sections, song.Grid) };
}
