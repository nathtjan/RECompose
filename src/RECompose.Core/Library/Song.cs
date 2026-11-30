// SPDX-License-Identifier: AGPL-3.0-or-later
using RECompose.Core.Arrangements;
using RECompose.Core.Sections;
using RECompose.Core.Timing;

namespace RECompose.Core.Library;

/// <summary>Gain, mute and solo of one track in a mix preset (DM-13).</summary>
public sealed record TrackMix
{
    public double GainDb { get; init; }
    public bool Mute { get; init; }
    public bool Solo { get; init; }

    /// <summary>Whether the track follows the entry key (PB-80 "#"); null = the track's default by role (DM-12).</summary>
    public bool? Transposes { get; init; }
}

/// <summary>A named mix (DM-13). Milestone 1 uses only "Default".</summary>
public sealed record MixPreset
{
    public required string Id { get; init; }
    public string Name { get; init; } = "Default";
    public double MasterGainDb { get; init; }
    public Dictionary<string, TrackMix> Tracks { get; init; } = [];

    public TrackMix For(string trackId) => Tracks.TryGetValue(trackId, out var mix) ? mix : new TrackMix();

    /// <summary>The same preset with the same levels.</summary>
    public bool SameLevels(MixPreset other) => Id == other.Id && MasterGainDb == other.MasterGainDb
        && Tracks.Count == other.Tracks.Count && Tracks.All(t => other.Tracks.TryGetValue(t.Key, out var mix) && mix == t.Value);

    /// <summary>True when the track plays in the entry key: the preset's choice, else its role's default (DM-12, DM-13).</summary>
    public bool Transposes(Track track) => For(track.Id).Transposes ?? track.TransposesByDefault;
}

/// <summary>Where the audio came from (DM-10).</summary>
public sealed record SongSource
{
    public string Type { get; init; } = "folder";
    public required string Path { get; init; }
}

/// <summary>Where the song's BPM and meter came from (SEC-1, SL-53).</summary>
public enum TempoSource
{
    FileName,
    Click,
    Manual,
    Assumed,

    /// <summary>From the audio by smart analysis (M12).</summary>
    Detected,
}

/// <summary>Where the song's key came from (M12). A key typed or chosen by hand is never replaced by a detection.</summary>
public enum KeySource
{
    FileName,
    Manual,
    Detected,
}

/// <summary>The key heard in the audio (M12).</summary>
public sealed record KeyAnalysis
{
    /// <summary>Spelled as in DM-11 ("Bb", "F#m").</summary>
    public required string Key { get; init; }

    /// <summary>0…1.</summary>
    public double Confidence { get; init; }

    public bool NeedsReview { get; init; }

    /// <summary>The key a detected key replaced, put back by Clear detected values.</summary>
    public string? ReplacedKey { get; init; }

    /// <summary>Sections in another key than the song's: section id → key.</summary>
    public Dictionary<string, string>? SectionKeys { get; init; }
}

/// <summary>The grid a detected tempo replaced, put back by Clear detected values.</summary>
public sealed record TempoBefore(double Bpm, int BeatsPerBar, double FirstDownbeatSec, TempoSource Source, bool Assumed, bool MeterAssumed);

/// <summary>The tempo heard in the audio without a click track (M12).</summary>
public sealed record TempoAnalysis
{
    public double Bpm { get; init; }
    public int BeatsPerBar { get; init; } = 4;
    public double FirstDownbeatSec { get; init; }

    /// <summary>0…1.</summary>
    public double Confidence { get; init; }

    /// <summary>Half or double the tempo would fit almost as well.</summary>
    public bool NeedsReview { get; init; }

    /// <summary>Half or double the tempo, when it fits almost as well.</summary>
    public double? AlternativeBpm { get; init; }

    public TempoBefore? Replaced { get; init; }
}

/// <summary>EBU R128 loudness of the song's music tracks (M12).</summary>
public sealed record LoudnessAnalysis(double IntegratedLufs, double TruePeakDb);

/// <summary>A library song: stems, metadata, written sections, variants and analysis (DM-10).</summary>
public sealed record Song
{
    public int SchemaVersion { get; init; } = 2;
    public required string Id { get; init; }
    public required string Title { get; init; }
    public string? Artist { get; init; }
    public string? Ccli { get; init; }
    public required SongSource Source { get; init; }

    /// <summary>The song's own pad rule and timecode choices (M11); null follows the settings.</summary>
    public Controls.TransportOverrides? Transport { get; init; }
    public Timecode.TimecodeOverrides? Timecode { get; init; }

    /// <summary>Key of the stems, spelled as in DM-11 ("Bb", "F#m"), or null if unknown.</summary>
    public string? OriginalKey { get; init; }

    public KeySource KeySource { get; init; }

    /// <summary>What smart analysis heard (M12); null when it hasn't run or is off.</summary>
    public KeyAnalysis? KeyAnalysis { get; init; }
    public TempoAnalysis? TempoAnalysis { get; init; }
    public LoudnessAnalysis? Loudness { get; init; }

    /// <summary>The level change that brings the song to the loudness target (M12); null = none.</summary>
    public double? LoudnessOffsetDb { get; init; }

    /// <summary>Where the song starts and ends after trimming silence (M12); null = the file's start and end.</summary>
    public double? StartSec { get; init; }
    public double? EndSec { get; init; }

    /// <summary>The silence trim heard at the start and end (M12), shown as a suggestion until applied.</summary>
    public global::RECompose.Core.Analysis.TrimResult? TrimAnalysis { get; init; }

    /// <summary>The lead vocal's range heard in the audio (M12).</summary>
    public global::RECompose.Core.Analysis.VocalRange? VocalRange { get; init; }

    /// <summary>The range of the singer who leads it, as the MD typed it ("A2–E4"), for the key that fits (M12).</summary>
    public string? SingerRange { get; init; }

    /// <summary>How long the song plays: the file, or less when its end is trimmed.</summary>
    public double PlayedDuration() => EndSec is { } end && end > 0 && end < DurationSec ? end : DurationSec;

    /// <summary>The MD turned on key changes for this song: the SECTIONS table shows a KEY column (M12). Off by default.</summary>
    public bool KeyChanges { get; init; }

    /// <summary>The KEY column shows: turned on, or a section already has its own key.</summary>
    public bool ShowsSectionKeys() => KeyChanges || Sections.Any(s => s.Key is not null);

    /// <summary>The song's own smart analysis switches (M12); null follows the settings.</summary>
    public global::RECompose.Core.Analysis.SongAnalysisOverrides? Analysis { get; init; }

    public double Bpm { get; init; } = 120;
    public int BeatsPerBar { get; init; } = 4;
    public int BeatUnit { get; init; } = 4;
    public double FirstDownbeatSec { get; init; }
    public double DurationSec { get; init; }

    /// <summary>True when BPM and meter were assumed rather than read (SEC-1 step 4).</summary>
    public bool TempoAssumed { get; init; }

    public TempoSource TempoSource { get; init; } = TempoSource.FileName;

    /// <summary>No accent contrast in the click: 4 beats per bar was assumed (SEC-1 step 2).</summary>
    public bool MeterAssumed { get; init; }

    /// <summary>Written sections, always sorted by start (DM-10, DM-20).</summary>
    public List<Section> Sections { get; init; } = [];

    /// <summary>Named variants (DM-10, ARR-1). Empty means the song plays as written.</summary>
    public List<Arrangement> Arrangements { get; init; } = [];

    /// <summary>The variant that plays; null plays the song as written. Services choose per entry from M4.</summary>
    public string? DefaultArrangementId { get; init; }

    public ClickAnalysis? ClickAnalysis { get; init; }
    public GuideAnalysis? GuideAnalysis { get; init; }

    public List<Track> Tracks { get; init; } = [];
    public List<MixPreset> MixPresets { get; init; } = [];
    public string? DefaultMixPresetId { get; init; }

    /// <summary>Fingerprint of the audio files, for duplicate detection (SL-55).</summary>
    public string? AudioHash { get; init; }

    public string Notes { get; init; } = string.Empty;

    /// <summary>Cues at source times (AUTO-1).</summary>
    public List<global::RECompose.Core.Automation.Cue> Cues { get; init; } = [];

    /// <summary>Automatic section cues (AUTO-20).</summary>
    public global::RECompose.Core.Automation.SongAutomation Automation { get; init; } = new();

    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.UtcNow;

    [System.Text.Json.Serialization.JsonIgnore]
    public TempoGrid Grid => new(Bpm, BeatsPerBar, FirstDownbeatSec) { Bars = BarTimes };

    /// <summary>A tempo map (SEC-7, M12): the source time of every bar line, the first downbeat among them; null = one tempo.</summary>
    public List<double>? BarTimes { get; init; }

    /// <summary>A tempo map heard in the audio or the click, shown as a suggestion until used (M12).</summary>
    public List<double>? HeardBarTimes { get; init; }

    /// <summary>
    /// The song with every list present. Files written by older versions lack newer fields
    /// (sections came in milestone 2), and a missing or null list must never reach the app.
    /// </summary>
    public Song Normalized()
    {
        var guide = GuideAnalysis is { } g && (g.Words is null || g.Calls is null)
            ? g with { Words = g.Words ?? [], Calls = g.Calls ?? [] }
            : GuideAnalysis;
        var arrangements = Arrangements;
        if (arrangements is null || arrangements.Any(a => a?.Entries is null))
            arrangements = (Arrangements ?? []).Where(a => a is not null).Select(a => a.Normalized()).ToList();
        var defaultId = DefaultArrangementId is { } id && arrangements.Any(a => a.Id == id) ? id : null;

        // Before buses a track named Main or Cue; the old role default is now the group bus, which maps to the same output.
        var tracks = Tracks;
        if (tracks?.Any(t => OnOldDefault(t)) == true)
            tracks = tracks.Select(t => OnOldDefault(t) ? t with { Output = "bus" } : t).ToList();

        if (tracks is not null && MixPresets is not null && Sections is not null && Notes is not null && Cues is not null && Automation is not null
            && ReferenceEquals(tracks, Tracks)
            && ReferenceEquals(guide, GuideAnalysis) && ReferenceEquals(arrangements, Arrangements) && defaultId == DefaultArrangementId)
            return this;
        return this with
        {
            Tracks = tracks ?? [],
            MixPresets = MixPresets ?? [],
            Sections = Sections ?? [],
            Notes = Notes ?? string.Empty,
            Cues = Cues ?? [],
            Automation = Automation ?? new(),
            GuideAnalysis = guide,
            Arrangements = arrangements,
            DefaultArrangementId = defaultId,
        };
    }

    private static bool OnOldDefault(Track t) => t.Output == (t.Role == TrackRole.Music ? "main" : "cue");

    /// <summary>The variant that plays, or null for as written.</summary>
    public Arrangement? ActiveArrangement => DefaultArrangementId is { } id ? Arrangements.FirstOrDefault(a => a.Id == id) : null;

    public MixPreset DefaultMix =>
        MixPresets.FirstOrDefault(p => p.Id == DefaultMixPresetId) ?? MixPresets.FirstOrDefault()
        ?? new MixPreset { Id = "default" };

    /// <summary>"Bb · 72 BPM · 3/4 · 12 tracks" (SL-56). Keys use real accidentals.</summary>
    public string MetaLine
    {
        get
        {
            var key = Music.Key.TryParse(OriginalKey, out var k) ? k.ToDisplayString() : "Key ?";
            return $"{key} · {Format.Bpm(Bpm)} BPM · {BeatsPerBar}/{BeatUnit} · {Tracks.Count} tracks";
        }
    }
}

/// <summary>One row of library.json.</summary>
public sealed record SongSummary
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public string? Artist { get; init; }
    public string MetaLine { get; init; } = string.Empty;
    public string? AudioHash { get; init; }

    /// <summary>The smart analysis features with a suggestion waiting in the SONG tab (M12); the row shows a dot for those switched on.</summary>
    public List<global::RECompose.Core.Analysis.AnalysisFeature>? Suggestions { get; init; }

    public static SongSummary From(Song song)
    {
        var all = new global::RECompose.Core.Analysis.AnalysisSettings
        {
            Key = global::RECompose.Core.Analysis.AnalysisMode.Suggest,
            Tempo = global::RECompose.Core.Analysis.AnalysisMode.Suggest,
            Trim = global::RECompose.Core.Analysis.AnalysisMode.Suggest,
            TempoMap = global::RECompose.Core.Analysis.AnalysisMode.Suggest,
        };
        var pending = global::RECompose.Core.Analysis.AnalysisText.Summary(song, all);
        var suggestions = new List<global::RECompose.Core.Analysis.AnalysisFeature>();
        if (pending.KeyToUse is not null)
            suggestions.Add(global::RECompose.Core.Analysis.AnalysisFeature.Key);
        if (pending.TempoToUse is not null)
            suggestions.Add(global::RECompose.Core.Analysis.AnalysisFeature.Tempo);
        if (pending.TrimToUse is not null)
            suggestions.Add(global::RECompose.Core.Analysis.AnalysisFeature.Trim);
        if (pending.MapToUse is not null)
            suggestions.Add(global::RECompose.Core.Analysis.AnalysisFeature.TempoMap);

        return new()
        {
            Id = song.Id,
            Title = song.Title,
            Artist = song.Artist,
            MetaLine = song.MetaLine,
            AudioHash = song.AudioHash,
            Suggestions = suggestions.Count == 0 ? null : suggestions,
        };
    }
}

/// <summary>library.json (DM-90).</summary>
public sealed record LibraryIndex
{
    public int SchemaVersion { get; init; } = 2;
    public List<SongSummary> Songs { get; init; } = [];
}
