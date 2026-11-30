// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using RECompose.Core.Analysis;
using RECompose.Core.Library;
using RECompose.Core.Music;
using RECompose.Core.Persistence;

namespace RECompose.Core.Tests.Analysis;

// Milestone 12: the switches, key detection on synthetic chroma and tempo on synthetic onset envelopes.
public class SmartAnalysisTests
{
    private static Song NewSong(Func<Song, Song>? change = null)
    {
        var song = new Song { Id = "s1", Title = "Song", Source = new SongSource { Path = "x" }, TempoAssumed = true, TempoSource = TempoSource.Assumed };
        return change is null ? song : change(song);
    }

    // ---- The policy ------------------------------------------------------------------------------

    public static TheoryData<AnalysisMode, FieldSource, AnalysisDecision> KeyTable => new()
    {
        { AnalysisMode.Off, FieldSource.Unknown, AnalysisDecision.Skip },
        { AnalysisMode.Off, FieldSource.Manual, AnalysisDecision.Skip },
        { AnalysisMode.Suggest, FieldSource.Unknown, AnalysisDecision.Suggest },
        { AnalysisMode.Suggest, FieldSource.FileName, AnalysisDecision.Suggest },
        { AnalysisMode.Suggest, FieldSource.Manual, AnalysisDecision.Suggest },
        { AnalysisMode.Apply, FieldSource.Unknown, AnalysisDecision.Apply },
        { AnalysisMode.Apply, FieldSource.Assumed, AnalysisDecision.Apply },
        { AnalysisMode.Apply, FieldSource.Detected, AnalysisDecision.Apply },
        { AnalysisMode.Apply, FieldSource.FileName, AnalysisDecision.Suggest },
        { AnalysisMode.Apply, FieldSource.Manual, AnalysisDecision.Suggest },
    };

    [Theory]
    [MemberData(nameof(KeyTable))]
    public void A_detection_never_replaces_a_name_or_a_hand_set_value(AnalysisMode mode, FieldSource source, AnalysisDecision expected)
    {
        var settings = new AnalysisSettings { Key = mode, Tempo = mode };
        Assert.Equal(expected, AnalysisPolicy.Decide(settings, NewSong(), AnalysisFeature.Key, source));
        Assert.Equal(expected, AnalysisPolicy.Decide(settings, NewSong(), AnalysisFeature.Tempo, source));
    }

    [Theory]
    [InlineData(AnalysisMode.Suggest)]
    [InlineData(AnalysisMode.Apply)]
    public void The_click_always_wins_over_a_tempo_from_the_audio(AnalysisMode mode) =>
        Assert.Equal(AnalysisDecision.Skip, AnalysisPolicy.Decide(new AnalysisSettings { Tempo = mode }, NewSong(), AnalysisFeature.Tempo, FieldSource.Click));

    [Fact]
    public void The_master_switch_turns_every_feature_off()
    {
        var all = Enum.GetValues<AnalysisFeature>().Aggregate(new AnalysisSettings(), (s, f) => s.With(f, AnalysisMode.Apply));
        Assert.All(Enum.GetValues<AnalysisFeature>(), f => Assert.NotEqual(AnalysisMode.Off, AnalysisPolicy.Mode(all, NewSong(), f)));

        var off = all with { Enabled = false };
        Assert.All(Enum.GetValues<AnalysisFeature>(), f =>
        {
            Assert.Equal(AnalysisMode.Off, AnalysisPolicy.Mode(off, NewSong(), f));
            Assert.False(AnalysisPolicy.Runs(off, NewSong(), f));
            Assert.Equal(AnalysisDecision.Skip, AnalysisPolicy.Decide(off, NewSong(), f, FieldSource.Unknown));
        });
    }

    [Fact]
    public void A_song_set_to_off_skips_every_feature_and_its_own_overrides_only_theirs()
    {
        var all = Enum.GetValues<AnalysisFeature>().Aggregate(new AnalysisSettings(), (s, f) => s.With(f, AnalysisMode.Suggest));
        var songOff = NewSong(s => s with { Analysis = new SongAnalysisOverrides { Off = true } });
        Assert.All(Enum.GetValues<AnalysisFeature>(), f => Assert.Equal(AnalysisMode.Off, AnalysisPolicy.Mode(all, songOff, f)));

        var keyOff = NewSong(s => s with { Analysis = new SongAnalysisOverrides { KeyOff = true } });
        Assert.Equal(AnalysisMode.Off, AnalysisPolicy.Mode(all, keyOff, AnalysisFeature.Key));
        Assert.Equal(AnalysisMode.Suggest, AnalysisPolicy.Mode(all, keyOff, AnalysisFeature.Tempo));

        var tempoOff = NewSong(s => s with { Analysis = new SongAnalysisOverrides { TempoOff = true } });
        Assert.Equal(AnalysisMode.Off, AnalysisPolicy.Mode(all, tempoOff, AnalysisFeature.Tempo));
        Assert.Equal(AnalysisMode.Off, AnalysisPolicy.Mode(all, tempoOff, AnalysisFeature.TempoMap));
        Assert.Equal(AnalysisMode.Suggest, AnalysisPolicy.Mode(all, tempoOff, AnalysisFeature.Key));

        var loudOff = NewSong(s => s with { Analysis = new SongAnalysisOverrides { LoudnessOff = true } });
        Assert.Equal(AnalysisMode.Off, AnalysisPolicy.Mode(all, loudOff, AnalysisFeature.Loudness));
        Assert.Equal(AnalysisMode.Suggest, AnalysisPolicy.Mode(all, loudOff, AnalysisFeature.Key));
    }

    [Theory]
    [InlineData(AnalysisFeature.Sections)]
    [InlineData(AnalysisFeature.Transitions)]
    [InlineData(AnalysisFeature.SingerRange)]
    public void Some_features_only_ever_suggest(AnalysisFeature feature)
    {
        var settings = new AnalysisSettings().With(feature, AnalysisMode.Apply);
        Assert.Equal(AnalysisMode.Suggest, AnalysisPolicy.Mode(settings, NewSong(), feature));
        Assert.Equal(AnalysisDecision.Suggest, AnalysisPolicy.Decide(settings, NewSong(), feature, FieldSource.Unknown));
    }

    [Fact]
    public void The_defaults_suggest_key_and_tempo_and_leave_loudness_and_tempo_maps_off()
    {
        var d = new AnalysisSettings();
        Assert.True(d.Enabled);
        Assert.Equal(AnalysisMode.Suggest, d.Key);
        Assert.Equal(AnalysisMode.Suggest, d.Tempo);
        Assert.Equal(AnalysisMode.Off, d.TempoMap);
        Assert.Equal(AnalysisMode.Off, d.Loudness);
        Assert.Equal(AnalysisMode.Off, d.SingerRange);
        Assert.Equal(-16, d.LoudnessTargetLufs);
    }

    [Fact]
    public void Field_sources_follow_the_song()
    {
        Assert.Equal(FieldSource.Unknown, AnalysisPolicy.KeyField(NewSong()));
        Assert.Equal(FieldSource.FileName, AnalysisPolicy.KeyField(NewSong(s => s with { OriginalKey = "F" })));
        Assert.Equal(FieldSource.Manual, AnalysisPolicy.KeyField(NewSong(s => s with { OriginalKey = "F", KeySource = KeySource.Manual })));
        Assert.Equal(FieldSource.Manual, AnalysisPolicy.KeyField(NewSong(s => s with { KeySource = KeySource.Manual })));
        Assert.Equal(FieldSource.Detected, AnalysisPolicy.KeyField(NewSong(s => s with { OriginalKey = "E", KeySource = KeySource.Detected })));

        Assert.Equal(FieldSource.Assumed, AnalysisPolicy.TempoField(NewSong()));
        Assert.Equal(FieldSource.Click, AnalysisPolicy.TempoField(NewSong(s => s with { TempoSource = TempoSource.Click, TempoAssumed = false })));
        Assert.Equal(FieldSource.FileName, AnalysisPolicy.TempoField(NewSong(s => s with { TempoSource = TempoSource.FileName, TempoAssumed = false })));
        Assert.Equal(FieldSource.Manual, AnalysisPolicy.TempoField(NewSong(s => s with { TempoSource = TempoSource.Manual, TempoAssumed = false })));
    }

    [Fact]
    public void Clear_detected_values_puts_back_the_name_key_and_the_assumed_grid()
    {
        var song = NewSong(s => s with { OriginalKey = "F" });
        var accepted = AnalysisPolicy.AcceptKey(song, new KeyAnalysis { Key = "E", Confidence = 0.9 });
        accepted = AnalysisPolicy.AcceptKey(accepted, new KeyAnalysis { Key = "Eb", Confidence = 0.8 }); // re-analysed
        accepted = AnalysisPolicy.AcceptTempo(accepted, new TempoAnalysis { Bpm = 74, BeatsPerBar = 4, FirstDownbeatSec = 0.4 });
        accepted = AnalysisPolicy.AcceptTempo(accepted, new TempoAnalysis { Bpm = 75, BeatsPerBar = 4, FirstDownbeatSec = 0.41 });
        Assert.Equal("Eb", accepted.OriginalKey);
        Assert.Equal(KeySource.Detected, accepted.KeySource);
        Assert.Equal(75, accepted.Bpm);
        Assert.Equal(TempoSource.Detected, accepted.TempoSource);
        Assert.True(AnalysisPolicy.HasDetected(accepted));

        var cleared = AnalysisPolicy.ClearDetected(accepted with { LoudnessOffsetDb = -3, StartSec = 0.5 });
        Assert.Equal("F", cleared.OriginalKey);
        Assert.Equal(KeySource.FileName, cleared.KeySource);
        Assert.Equal(120, cleared.Bpm);
        Assert.Equal(0, cleared.FirstDownbeatSec);
        Assert.Equal(TempoSource.Assumed, cleared.TempoSource);
        Assert.True(cleared.TempoAssumed);
        Assert.Null(cleared.LoudnessOffsetDb);
        Assert.Null(cleared.StartSec);
        Assert.False(AnalysisPolicy.HasDetected(cleared));
    }

    [Fact]
    public void Clear_detected_values_leaves_a_song_without_detections_alone()
    {
        var song = NewSong(s => s with { OriginalKey = "G", KeySource = KeySource.Manual, TempoSource = TempoSource.Manual, Bpm = 90 });
        Assert.Same(song, AnalysisPolicy.ClearDetected(song));
    }

    [Fact]
    public void An_older_file_loads_with_no_detected_values_and_the_default_switches()
    {
        const string json = """
            {"schemaVersion":2,"id":"old","title":"Old","source":{"type":"folder","path":"x"},"originalKey":"Bb","bpm":72,"tempoSource":"FileName"}
            """;
        var song = JsonSerializer.Deserialize(json, RecomposeJsonContext.Default.Song)!.Normalized();
        Assert.Equal(KeySource.FileName, song.KeySource);
        Assert.Null(song.KeyAnalysis);
        Assert.Null(song.TempoAnalysis);
        Assert.Null(song.Analysis);
        Assert.Null(song.LoudnessOffsetDb);
        Assert.Equal(FieldSource.FileName, AnalysisPolicy.KeyField(song));

        var settings = JsonSerializer.Deserialize("""{"schemaVersion":2}""", RecomposeJsonContext.Default.AppSettings)!;
        Assert.Null(settings.Analysis);
        Assert.Equal(AnalysisMode.Suggest, AnalysisPolicy.Mode(settings.Analysis, song, AnalysisFeature.Key));

        var roundTrip = JsonSerializer.Deserialize(JsonSerializer.Serialize(AnalysisPolicy.AcceptKey(song, new KeyAnalysis { Key = "A" }), RecomposeJsonContext.Default.Song), RecomposeJsonContext.Default.Song)!;
        Assert.Equal(KeySource.Detected, roundTrip.KeySource);
        Assert.Equal("Bb", roundTrip.KeyAnalysis!.ReplacedKey);
    }

    // ---- Key detection ---------------------------------------------------------------------------

    /// <summary>Chroma frames of chords, each held for <paramref name="frames"/> frames: chord tones, their fifths (overtones) and a little noise.</summary>
    internal static List<float[]> Chords(IEnumerable<int[]> chords, int frames = 20)
    {
        var random = new Random(7);
        var result = new List<float[]>();
        foreach (var chord in chords)
        {
            for (var f = 0; f < frames; f++)
            {
                var frame = new float[12];
                for (var pc = 0; pc < 12; pc++)
                    frame[pc] = 0.03f + (float)random.NextDouble() * 0.03f;
                foreach (var note in chord)
                {
                    frame[note % 12] += 1;
                    frame[(note + 7) % 12] += 0.15f;
                }
                result.Add(frame);
            }
        }
        return result;
    }

    private static int[] Triad(int root, bool minor) => [root, root + (minor ? 3 : 4), root + 7];

    /// <summary>I–IV–V–I (major) or i–iv–V–i (minor, with the leading tone) four times.</summary>
    internal static List<float[]> Progression(Key key)
    {
        var t = key.PitchClass;
        var minor = key.Mode == KeyMode.Minor;
        var bar = new[] { Triad(t, minor), Triad(t + 5, minor), Triad(t + 7, false), Triad(t, minor) };
        return Chords(Enumerable.Repeat(bar, 4).SelectMany(b => b));
    }

    public static TheoryData<int, KeyMode> AllKeys()
    {
        var data = new TheoryData<int, KeyMode>();
        for (var pc = 0; pc < 12; pc++)
        {
            data.Add(pc, KeyMode.Major);
            data.Add(pc, KeyMode.Minor);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(AllKeys))]
    public void Key_of_a_progression_in_each_of_the_24_keys(int tonic, KeyMode mode)
    {
        var key = new Key(tonic, mode);
        var result = KeyDetect.Detect(Progression(key));
        Assert.NotNull(result);
        Assert.Equal(key, result.Key);
        Assert.False(result.NeedsReview);
        Assert.InRange(result.Confidence, 0.3, 1);
    }

    [Fact]
    public void Silence_has_no_key() =>
        Assert.Null(KeyDetect.Detect(Enumerable.Range(0, 50).Select(_ => new float[12]).ToList()));

    [Fact]
    public void A_last_chorus_up_a_tone_shows_as_a_section_key()
    {
        var g = Progression(new Key(7));
        var a = Progression(new Key(9));
        var chroma = g.Concat(g).Concat(g).Concat(a).ToList(); // 96 s in G, then 32 s in A
        var songKey = KeyDetect.Detect(chroma)!.Key;
        Assert.Equal(new Key(7), songKey);

        var sections = new[] { ("v1", 0.0, 32.0), ("c1", 32.0, 64.0), ("v2", 64.0, 96.0), ("c2", 96.0, 128.0), ("tag", 124.0, 128.0) };
        var keys = KeyDetect.SectionKeys(chroma, sections, songKey);
        Assert.Equal(new Dictionary<string, Key> { ["c2"] = new Key(9) }, keys);
    }

    // ---- Section keys ----------------------------------------------------------------------------

    private static List<Core.Sections.Section> FourSections() =>
    [
        Core.Sections.Section.Create("Verse 1", 0, Core.Sections.SectionOrigin.Manual),
        Core.Sections.Section.Create("Chorus 1", 20, Core.Sections.SectionOrigin.Manual),
        Core.Sections.Section.Create("Chorus 2", 40, Core.Sections.SectionOrigin.Manual),
        Core.Sections.Section.Create("Outro", 60, Core.Sections.SectionOrigin.Manual),
    ];

    [Fact]
    public void A_section_key_shows_the_change_and_its_way_back()
    {
        var g = new Key(7);
        var sections = FourSections();
        Assert.Empty(Core.Sections.SectionList.KeyChanges(sections, g));

        sections = Core.Sections.SectionList.SetKey(sections, sections[2].Id, new Key(9), g);
        sections = Core.Sections.SectionList.SetKey(sections, sections[3].Id, new Key(9), g);
        Assert.Equal("A", sections[2].Key);
        Assert.Equal(
            new Dictionary<string, string> { [sections[2].Id] = "G → A" },
            Core.Sections.SectionList.KeyChanges(sections, g));

        // The song's own key is stored as no key; clearing puts every section back.
        Assert.Null(Core.Sections.SectionList.SetKey(sections, sections[3].Id, g, g)[3].Key);
        Assert.All(Core.Sections.SectionList.ClearKeys(sections), s => Assert.Null(s.Key));
    }

    [Fact]
    public void A_song_in_one_key_shows_no_key_column_until_turned_on()
    {
        var song = NewSong(s => s with { OriginalKey = "G", Sections = FourSections() });
        Assert.False(song.ShowsSectionKeys());
        Assert.True((song with { KeyChanges = true }).ShowsSectionKeys());
        var keyed = song with { Sections = Core.Sections.SectionList.SetKey(song.Sections, song.Sections[2].Id, new Key(9), new Key(7)) };
        Assert.True(keyed.ShowsSectionKeys());
    }

    [Fact]
    public void The_pad_follows_a_section_key_and_the_entry_transpose()
    {
        var song = NewSong(s => s with { OriginalKey = "G", Bpm = 120, TempoAssumed = false, Sections = FourSections(), DurationSec = 80 });
        song = song with { Sections = Core.Sections.SectionList.SetKey(song.Sections, song.Sections[2].Id, new Key(9), new Key(7)) };
        var infos = Core.Sections.SectionList.Describe(song.Sections, song.Grid, song.DurationSec);

        var plan = Core.Planning.PlanBuilder.Build(song.Grid, infos, song.DurationSec, null, null, Core.Planning.PlanOptions.For(song));
        var keys = plan.Items.Where(i => i.Kind == Core.Planning.PlanItemKind.Section).Select(i => i.SongPitchClass).ToList();
        Assert.Equal([7, 7, 9, 7], keys);
        var chorus2 = plan.Items.First(i => i.Section?.Id == song.Sections[2].Id);
        Assert.EndsWith("· in A", plan.At(chorus2.PlanStart + 1).NowDetail, StringComparison.Ordinal); // NOW says the section's key
        Assert.DoesNotContain(" in ", plan.At(plan.Items.First(i => i.Section?.Id == song.Sections[1].Id).PlanStart + 1).NowDetail, StringComparison.Ordinal);

        // Two semitones down for the service: G becomes F, the A chorus becomes G.
        var down = Core.Planning.PlanOptions.For(song) with { KeyOffset = -2 };
        var transposed = Core.Planning.PlanBuilder.Build(song.Grid, infos, song.DurationSec, null, null, down);
        Assert.Equal([5, 5, 7, 5], transposed.Items.Where(i => i.Kind == Core.Planning.PlanItemKind.Section).Select(i => i.SongPitchClass));
    }

    // ---- Trim ------------------------------------------------------------------------------------

    /// <summary>A peaks file (100 buckets a second) that sounds at ±0.5 between the two times and is silent elsewhere.</summary>
    private static Core.Audio.PeaksFile Peaks(double seconds, double soundFrom, double soundTo)
    {
        using var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            var buckets = (int)(seconds * 100);
            w.Write("RECP"u8);
            w.Write(1);
            w.Write(480);
            w.Write(buckets);
            w.Write(48000.0);
            for (var b = 0; b < buckets; b++)
            {
                var loud = b / 100.0 >= soundFrom && b / 100.0 < soundTo;
                w.Write(loud ? -0.5f : 0f);
                w.Write(loud ? 0.5f : 0f);
            }
        }
        return Core.Audio.PeaksFile.Parse(stream.ToArray())!;
    }

    [Fact]
    public void Trim_starts_at_the_bar_line_before_the_first_sound_and_ends_a_second_after_the_last()
    {
        var grid = new Core.Timing.TempoGrid(120, 4, 0.5); // bars of 2 s from 0.5 s
        var result = Trim.Find([Peaks(100, 6.9, 80), Peaks(100, 7.3, 85)], grid, 100)!;
        Assert.Equal(6.5, result.StartSec); // the bar line at 6.5 s, before the first sound at 6.9 s
        Assert.InRange(result.EndSec!.Value, 85.98, 86.02); // to the 10 ms window
    }

    [Fact]
    public void Trim_leaves_a_song_that_starts_and_ends_at_once_alone()
    {
        var grid = new Core.Timing.TempoGrid(120, 4, 0);
        Assert.Null(Trim.Find([Peaks(60, 0.2, 59.5)], grid, 60));
        Assert.Null(Trim.Find([Peaks(60, 0, 0)], grid, 60)); // silence: nothing to trim to
        var pickup = Trim.Find([Peaks(60, 3.0, 59.5)], new Core.Timing.TempoGrid(120, 4, 4.0), 60)!;
        Assert.Equal(2.75, pickup.StartSec); // a pickup before the first downbeat keeps a quarter second of air
        Assert.Null(pickup.EndSec);
    }

    [Fact]
    public void A_trimmed_song_plays_from_its_start_to_its_end()
    {
        var song = NewSong(s => s with { Bpm = 120, TempoAssumed = false, FirstDownbeatSec = 8, DurationSec = 100, StartSec = 6.5, EndSec = 86 });

        // No sections: one item from the start to the end.
        var whole = Core.Services.EntryPlan.Build(song);
        var item = Assert.Single(whole.Items);
        Assert.Equal((6.5, 86.0, 79.5), (item.SrcStart, item.SrcEnd, item.PlanEnd));

        // With sections: the lead-in starts at the trim, the last section stops at the end.
        song = song with { Sections = [Core.Sections.Section.Create("Verse 1", 8, Core.Sections.SectionOrigin.Manual), Core.Sections.Section.Create("Outro", 70, Core.Sections.SectionOrigin.Manual)] };
        var plan = Core.Services.EntryPlan.Build(song);
        Assert.Equal((6.5, 8.0), (plan.Items[0].SrcStart, plan.Items[0].SrcEnd));
        Assert.Equal(86, plan.Items.Last(i => i.Kind == Core.Planning.PlanItemKind.Section).SrcEnd);

        // Clear detected values plays the whole file again.
        Assert.Equal(100, AnalysisPolicy.ClearDetected(song).PlayedDuration());
    }

    [Fact]
    public void An_analysis_that_found_nothing_new_leaves_the_song_as_it_was()
    {
        var song = NewSong();
        var (stored, applied, lines) = AnalysisPolicy.Merge(song, new AnalysisSettings(), null, null, null, null);
        Assert.Same(song, stored);
        Assert.Same(song, applied);
        Assert.Empty(lines);
    }

    [Fact]
    public void Trim_on_apply_sets_the_start_and_end_and_on_suggest_only_offers_it()
    {
        var song = NewSong(s => s with { DurationSec = 100 });
        var trim = new TrimResult(6.5, 86);

        var (stored, applied, lines) = AnalysisPolicy.Merge(song, new AnalysisSettings(), null, null, null, trim);
        Assert.Same(stored, applied);
        Assert.Null(applied.StartSec);
        Assert.Equal("Silence: 6.5 s at the start and 14.0 s at the end", AnalysisText.Summary(stored, null).Line);
        Assert.Equal(trim, AnalysisText.Summary(stored, null).TrimToUse);

        (_, applied, lines) = AnalysisPolicy.Merge(song, new AnalysisSettings { Trim = AnalysisMode.Apply }, null, null, null, trim);
        Assert.Equal((6.5, 86.0), (applied.StartSec, applied.EndSec));
        Assert.Equal(["Trimmed 6.5 s at the start and 14.0 s at the end"], lines);
        Assert.Null(AnalysisText.Summary(applied, null).TrimToUse);

        Assert.Equal(applied, AnalysisPolicy.Merge(song, new AnalysisSettings { Trim = AnalysisMode.Off }, null, null, null, trim).Stored with { StartSec = 6.5, EndSec = 86, UpdatedAt = applied.UpdatedAt, TrimAnalysis = trim });
    }

    // ---- Transition hints ------------------------------------------------------------------------

    private static (Song Song, Core.Services.ServiceEntry Entry) Entry(string id, string key, double bpm, int offset = 0) =>
        (NewSong(s => s with { Id = id, Title = id, OriginalKey = key, Bpm = bpm }), new Core.Services.ServiceEntry { Id = "e" + id, SongId = id, KeyOffset = offset });

    [Theory]
    [InlineData("G", 72, "G", 72.5, "Segue: same key and tempo (G, 72.5 BPM)")]
    [InlineData("G", 72, "G", 120, "Pad in G · click 120: same key, tempo 72 to 120 BPM")]
    [InlineData("G", 72, "D", 120, "Crossfade 6 s: close keys (G to D), 72 to 120 BPM")]
    [InlineData("G", 72, "Em", 72, "Crossfade 6 s: close keys (G to Em), 72 BPM")]
    [InlineData("G", 72, "A", 72, "Pad in A · click 72: G to A is a whole step; a pad in the new key carries the change")]
    [InlineData("Bb", 72, "E", 72, "Pad in E · click 72: B♭ to E; a pad in the new key covers the change")]
    public void A_transition_fits_the_keys_and_tempos_either_side(string fromKey, double fromBpm, string toKey, double toBpm, string expected)
    {
        var (a, ea) = Entry("a", fromKey, fromBpm);
        var (b, eb) = Entry("b", toKey, toBpm);
        Assert.Equal(expected, TransitionHints.Suggest(a, ea, b, eb)!.Text);
    }

    [Fact]
    public void A_transition_hint_follows_the_entry_keys_and_a_last_section_key_change()
    {
        // The service plays song A up two (G to A) into song B in A: the same key.
        var (a, ea) = Entry("a", "G", 72, offset: 2);
        var (b, eb) = Entry("b", "A", 72);
        Assert.Equal(Core.Services.TransitionType.Segue, TransitionHints.Suggest(a, ea, b, eb)!.Transition.Type);

        // Song A's last chorus is in A in the stems: played up two it ends in B.
        a = a with { Sections = [Core.Sections.Section.Create("Verse", 0, Core.Sections.SectionOrigin.Manual), Core.Sections.Section.Create("Chorus", 30, Core.Sections.SectionOrigin.Manual) with { Key = "A" }] };
        Assert.Equal(new Key(11), TransitionHints.EndKey(a, ea));

        Assert.Null(TransitionHints.Suggest(a with { OriginalKey = null, Sections = [] }, ea, b, eb)); // unknown key: no hint
    }

    [Fact]
    public void The_assistant_answers_that_transition_suggestions_are_off()
    {
        var (a, ea) = Entry("a", "G", 72);
        var (b, eb) = Entry("b", "G", 72);
        var service = new Core.Services.Service { Id = "s", Name = "Sunday", Entries = [ea, eb] };
        var songs = new Dictionary<string, Song> { ["a"] = a, ["b"] = b };
        Core.Assistant.AssistantWorld World(AnalysisSettings settings) => new() { Services = [service], Current = service, FindSong = id => songs.GetValueOrDefault(id), Analysis = settings };
        var input = new System.Text.Json.Nodes.JsonObject { ["entry"] = 1 };

        var on = Core.Assistant.AssistantCommands.Run("suggest_transition", input, World(new AnalysisSettings()));
        Assert.True(on.Ok);
        Assert.Contains("Segue", on.Summary, StringComparison.Ordinal);
        Assert.Null(on.Change); // a suggestion changes nothing

        var off = Core.Assistant.AssistantCommands.Run("suggest_transition", input, World(new AnalysisSettings { Enabled = false }));
        Assert.False(off.Ok);
        Assert.StartsWith("Transition suggestions are off", off.Summary, StringComparison.Ordinal);
        Assert.False(Core.Assistant.AssistantCommands.Run("suggest_transition", input, World(new AnalysisSettings { Transitions = AnalysisMode.Off })).Ok);
    }

    // ---- Sections without a guide ----------------------------------------------------------------

    [Fact]
    public void Sections_from_the_audio_land_on_their_bars_with_names_from_repetition()
    {
        int[] G = [7, 11, 14], D = [2, 6, 9], Em = [4, 7, 11], C = [0, 4, 7], Am = [9, 12, 16];
        int[][] intro = [Em, Em, C, C], outro = [C, C, G, G];
        int[][] verse = [G, D, Em, C, G, D, Em, C], chorus = [C, G, D, D, C, G, D, G], bridge = [Em, C, Em, C, Am, Am, D, D];
        var parts = new[] { intro, verse, chorus, verse, chorus, bridge, chorus, chorus, outro };
        var chroma = Chords(parts.SelectMany(p => p)); // 120 BPM 4/4: a bar is 2 s, 20 frames, one chord each
        chroma.AddRange(Enumerable.Range(0, 40).Select(_ => new float[12])); // two bars of silence at the end

        var grid = new Core.Timing.TempoGrid(120, 4, 0);
        var sections = StructureDetect.Detect(chroma, 0.1, grid, chroma.Count * 0.1);

        var found = string.Join(", ", sections.Select(s => $"{s.Name}@{s.StartSec}"));
        Assert.True(sections.Select(s => s.Name).SequenceEqual(["Intro", "Verse", "Chorus", "Verse", "Chorus", "Bridge", "Chorus", "Chorus", "Outro"]), found);
        Assert.Equal([0.0, 8, 24, 40, 56, 72, 88, 104, 120], sections.Select(s => s.StartSec));
        Assert.All(sections, s => Assert.True(s.NeedsReview));
        Assert.All(sections, s => Assert.Equal(Core.Sections.SectionOrigin.Audio, s.Origin));
    }

    [Fact]
    public void Two_phrases_that_always_come_together_are_one_section()
    {
        int[] G = [7, 11, 14], D = [2, 6, 9], Em = [4, 7, 11], C = [0, 4, 7], Am = [9, 12, 16], Bm = [11, 14, 18];
        int[][] intro = [G, G, C, C], outro = [C, D, G, G];
        int[][] verse = [G, D, Em, C, Am, Bm, C, D], chorus = [C, D, G, Em, C, D, Bm, Em]; // each two different phrases
        var chroma = Chords(new[] { intro, verse, chorus, verse, chorus, outro }.SelectMany(p => p));

        var sections = StructureDetect.Detect(chroma, 0.1, new Core.Timing.TempoGrid(120, 4, 0), chroma.Count * 0.1);
        var found = string.Join(", ", sections.Select(s => $"{s.Name}@{s.StartSec}"));
        Assert.True(sections.Select(s => s.Name).SequenceEqual(["Intro", "Verse", "Chorus", "Verse", "Chorus", "Outro"]), found);
        Assert.Equal([0.0, 8, 24, 40, 56, 72], sections.Select(s => s.StartSec));
    }

    [Fact]
    public void A_last_chorus_up_a_tone_is_still_a_chorus()
    {
        int[] G = [7, 11, 14], D = [2, 6, 9], Em = [4, 7, 11], C = [0, 4, 7];
        int[][] Up(int[][] part) => [.. part.Select(c => c.Select(n => n + 2).ToArray())];
        int[][] intro = [Em, Em, C, C], outro = [C, C, G, G];
        int[][] verse = [G, D, Em, C, G, D, Em, C], chorus = [C, G, D, D, C, G, D, G], bridge = [Em, C, G, D, Em, C, D, D];
        var chroma = Chords(new[] { intro, verse, chorus, verse, chorus, bridge, Up(chorus), outro }.SelectMany(p => p));

        var sections = StructureDetect.Detect(chroma, 0.1, new Core.Timing.TempoGrid(120, 4, 0), chroma.Count * 0.1);
        var found = string.Join(", ", sections.Select(s => $"{s.Name}@{s.StartSec}"));
        Assert.True(sections.Select(s => s.Name).SequenceEqual(["Intro", "Verse", "Chorus", "Verse", "Chorus", "Bridge", "Chorus", "Outro"]), found);

        // And its key shows as a change of key, while a verse on the IV and V chords does not.
        var spans = Core.Sections.SectionList.Describe(sections, new Core.Timing.TempoGrid(120, 4, 0), chroma.Count * 0.1).Select(s => (s.Id, s.StartSec, s.EndSec));
        Assert.Equal([new Key(9)], KeyDetect.SectionKeys(chroma, spans, new Key(7)).Values);
    }

    [Fact]
    public void The_downbeat_moves_to_where_the_chords_change()
    {
        // 72 BPM, a chord a bar from 0 s; a kick on one and three alike put the estimate two beats late.
        int[] G = [7, 11, 14], D = [2, 6, 9], Em = [4, 7, 11], C = [0, 4, 7];
        var chroma = Chords(Enumerable.Repeat(new[] { G, D, Em, C }, 8).SelectMany(b => b), frames: 33); // 3.3 s bars at 0.1 s
        var beat = 60 / 72.0;
        Assert.Equal(0, TempoEstimate.RefineDownbeat(chroma, 0.1 * 3.3333 / 3.3, 72, 4, 2 * beat), 1);
        Assert.Equal(0, TempoEstimate.RefineDownbeat(chroma, 0.1 * 3.3333 / 3.3, 72, 4, 0), 1); // already right: stays
    }

    [Fact]
    public void A_song_too_short_or_silent_gets_no_sections()
    {
        var grid = new Core.Timing.TempoGrid(120, 4, 0);
        Assert.Empty(StructureDetect.Detect(Chords([[7, 11, 14]], frames: 100), 0.1, grid, 10));
        Assert.Empty(StructureDetect.Detect(Enumerable.Range(0, 600).Select(_ => new float[12]).ToList(), 0.1, grid, 60));
    }

    // ---- Singer range ----------------------------------------------------------------------------

    [Theory]
    [InlineData("G3", 55)]
    [InlineData("C4", 60)]
    [InlineData("Bb2", 46)]
    [InlineData("F#4", 66)]
    [InlineData("E♭3", 51)]
    [InlineData("H3", null)]
    [InlineData("G", null)]
    public void Notes_parse_with_C4_as_middle_C(string text, int? midi) => Assert.Equal(midi, SingerRange.ParseNote(text));

    [Fact]
    public void A_vocal_range_ignores_slides_and_unsure_frames()
    {
        // Mostly G3 to D5, a few frames of a slide down to C2, and unsure frames far up.
        var f0 = new List<float>();
        var confidence = new List<float>();
        for (var i = 0; i < 1000; i++)
        {
            f0.Add((float)(196 * Math.Pow(2, 19.0 / 12 * (i % 500) / 499)));
            confidence.Add(0.95f);
        }
        f0.AddRange(Enumerable.Repeat(65.4f, 20));
        confidence.AddRange(Enumerable.Repeat(0.95f, 20));
        f0.AddRange(Enumerable.Repeat(1000f, 200));
        confidence.AddRange(Enumerable.Repeat(0.3f, 200));

        var range = SingerRange.FromPitch(f0, confidence)!;
        Assert.InRange(range.Low, 55, 56);
        Assert.InRange(range.High, 73, 74);
        Assert.Null(SingerRange.FromPitch(f0.Take(100).ToList(), confidence.Take(100).ToList())); // two seconds is too little
    }

    [Fact]
    public void The_key_that_fits_a_singer_moves_the_least()
    {
        var song = new VocalRange(55, 74); // G3–D5
        Assert.Equal(2, SingerRange.FitOffset(song, SingerRange.ParseRange("A2–E4")!)); // a man an octave down, in A
        Assert.Equal(0, SingerRange.FitOffset(song, SingerRange.ParseRange("F3 to E5")!));
        Assert.Equal(2, SingerRange.FitOffset(song, SingerRange.ParseRange("A3-E5")!));
        Assert.Equal(-3, SingerRange.FitOffset(song, SingerRange.ParseRange("E3–B4")!)); // a lower woman's voice: E
        Assert.Equal("For A2–E4: A (+2)", SingerRange.FitText(song, SingerRange.ParseRange("A2–E4")!, new Key(7)));
        Assert.Equal("For F3–E5: the song's key fits", SingerRange.FitText(song, SingerRange.ParseRange("F3-E5")!, new Key(7)));
        Assert.Null(SingerRange.ParseRange("E4–A2"));
    }

    // ---- Track roles -----------------------------------------------------------------------------

    /// <summary>A peaks file (100 buckets a second) that sounds wherever <paramref name="sounds"/> says.</summary>
    private static Core.Audio.PeaksFile PeaksWhere(double seconds, Func<double, bool> sounds)
    {
        using var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            var buckets = (int)(seconds * 100);
            w.Write("RECP"u8);
            w.Write(1);
            w.Write(480);
            w.Write(buckets);
            w.Write(48000.0);
            for (var b = 0; b < buckets; b++)
            {
                var loud = sounds(b / 100.0);
                w.Write(loud ? -0.4f : 0f);
                w.Write(loud ? 0.4f : 0f);
            }
        }
        return Core.Audio.PeaksFile.Parse(stream.ToArray())!;
    }

    private static List<ClickOnset> ClickOnsets(double bpm, double seconds) =>
        Enumerable.Range(0, (int)(seconds * bpm / 60)).Select(k => new ClickOnset(0.5 + k * 60 / bpm, k % 4 == 0 ? -6 : -12, k % 4 == 0 ? 2400 : 1500)).ToList();

    [Fact]
    public void A_steady_blip_with_silence_between_sounds_like_a_click()
    {
        const double bpm = 90;
        var click = PeaksWhere(120, t => t >= 0.5 && ((t - 0.5) % (60 / bpm)) < 0.03);
        Assert.Equal(TrackRole.Click, TrackRoleGuess.Guess(click, 120, ClickOnsets(bpm, 119)));
    }

    [Fact]
    public void Short_bursts_over_a_mostly_silent_track_sound_like_a_guide()
    {
        // "Verse one" every 16 s, about a second long; counts of 2 s before some.
        var guide = PeaksWhere(180, t => t % 16 is >= 4 and < 5.1 || t % 32 is >= 10 and < 12);
        var irregular = new List<ClickOnset> { new(4, -10, 900), new(4.4, -12, 800), new(20, -10, 900), new(36.2, -10, 800), new(42, -11, 700) };
        Assert.Equal(TrackRole.Guide, TrackRoleGuess.Guess(guide, 180, irregular));
    }

    [Fact]
    public void Music_steady_or_sparse_is_neither_click_nor_guide()
    {
        Assert.Null(TrackRoleGuess.Guess(PeaksWhere(120, _ => true), 120, ClickOnsets(90, 119))); // a shaker loop: no silence
        Assert.Null(TrackRoleGuess.Guess(PeaksWhere(180, t => t is >= 60 and < 120), 180, null)); // strings in the bridge only
        Assert.Null(TrackRoleGuess.Guess(PeaksWhere(180, _ => false), 180, null)); // silence
    }

    // ---- Tempo maps ------------------------------------------------------------------------------

    /// <summary>40 bars at 80 BPM from 0.4 s, then 8 bars slowing evenly to 60 BPM: the beat times, the last bar line included.</summary>
    private static List<double> Ritardando()
    {
        var beats = new List<double>();
        var t = 0.4;
        for (var k = 0; k <= 192; k++)
        {
            beats.Add(t);
            t += k < 160 ? 0.75 : 0.75 + 0.25 * (k - 159) / 32.0;
        }
        return beats;
    }

    private static (float[] Flux, float[] Low) EnvelopeOf(IReadOnlyList<double> beats)
    {
        var frames = (int)((beats[^1] + 2) * 100);
        var flux = new float[frames];
        var low = new float[frames];
        var random = new Random(9);
        for (var i = 0; i < frames; i++)
            flux[i] = (float)(random.NextDouble() * 0.05);
        for (var k = 0; k < beats.Count; k++)
        {
            var i = (int)Math.Round(beats[k] * 100);
            flux[i] += k % 4 == 0 ? 1.0f : 0.7f;
            low[i] += k % 4 == 0 ? 1.0f : k % 4 == 2 ? 0.5f : 0f;
        }
        return (flux, low);
    }

    [Fact]
    public void A_ritardando_is_fitted_to_the_bar()
    {
        var beats = Ritardando();
        var (flux, low) = EnvelopeOf(beats);
        var tempo = TempoEstimate.Estimate(flux, low)!;
        Assert.InRange(tempo.Bpm, 79, 81);

        var tracked = TempoMapFit.TrackBeats(flux, tempo.Bpm, tempo.FirstDownbeatSec);
        var bars = TempoMapFit.FromBeats(tracked, 4, tempo.FirstDownbeatSec);
        Assert.NotNull(bars);
        for (var b = 0; b < 48; b++)
        {
            var truth = beats[b * 4];
            Assert.True(bars.Any(t => Math.Abs(t - truth) < 0.05), $"bar {b + 1} at {truth:0.000} s: nearest {bars.MinBy(t => Math.Abs(t - truth)):0.000}");
        }
        Assert.Equal("80 to 63 BPM", TempoMapFit.RangeText(bars.Take(48).ToList(), 4)); // the last whole bar is at 62.7 BPM
    }

    [Fact]
    public void A_steady_tempo_needs_no_map()
    {
        var beats = Enumerable.Range(0, 120).Select(k => 0.4 + k * 0.75).ToList();
        Assert.Null(TempoMapFit.FromBeats(beats, 4, 0.4));
    }

    [Fact]
    public void Bars_count_through_a_tempo_change()
    {
        var beats = Ritardando();
        var bars = TempoMapFit.FromBeats(beats, 4, 0.4)!;
        var grid = new Core.Timing.TempoGrid(80, 4, 0.4) { Bars = bars };

        // Bar 45 is in the slow part: its downbeat is where the map says, not where 80 BPM would put it.
        var bar45 = beats[44 * 4];
        Assert.Equal(new Core.Timing.BarBeat(45, 1), Core.Timing.Readouts.SongBar(grid, bar45 + 0.001));
        Assert.Equal(new Core.Timing.BarBeat(44, 4), Core.Timing.Readouts.SongBar(grid, bar45 - 0.05));
        Assert.NotEqual(new Core.Timing.BarBeat(45, 1), Core.Timing.Readouts.SongBar(new Core.Timing.TempoGrid(80, 4, 0.4), bar45 + 0.001));
        Assert.Equal(bar45, grid.BarToTime(45), 6);
        Assert.Equal(bar45, grid.NearestBarTime(bar45 + 0.2), 6);
        Assert.InRange(grid.BpmAt(beats[186]), 62, 64);

        // A section from bar 41 to the end is eight bars long, not the seven 80 BPM would give.
        var song = NewSong(s => s with { Bpm = 80, FirstDownbeatSec = 0.4, BarTimes = bars, DurationSec = beats[^1], TempoAssumed = false,
            Sections = [Core.Sections.Section.Create("Verse", 0.4, Core.Sections.SectionOrigin.Manual), Core.Sections.Section.Create("Tag", beats[160], Core.Sections.SectionOrigin.Manual)] });
        var infos = Core.Sections.SectionList.Describe(song.Sections, song.Grid, bars[^1]);
        Assert.Equal(8, infos[1].LengthBars);

        // The plan's song grid follows, and the engine gets every beat.
        var plan = Core.Services.EntryPlan.Build(song);
        Assert.Equal(new Core.Timing.BarBeat(45, 1), Core.Timing.Readouts.SongBar(plan.SongGrid, plan.PlanAt(bar45 + 0.001)!.Value));
        Assert.NotNull(plan.Grid.Beats);
        Assert.Equal(0, plan.Grid.FirstBeat);
        Assert.Equal(beats[176], plan.Grid.Beats![176], 3);
        Assert.Contains("bar 5 / 8", plan.At(plan.PlanAt(bar45 + 0.001)!.Value).NowDetail, StringComparison.Ordinal);
    }

    [Fact]
    public void A_tempo_map_is_offered_applied_and_cleared()
    {
        var bars = TempoMapFit.FromBeats(Ritardando(), 4, 0.4)!;
        var song = NewSong(s => s with { Bpm = 80, FirstDownbeatSec = 0.41, TempoAssumed = false, TempoSource = TempoSource.Click,
            Sections = [Core.Sections.Section.Create("Tag", 120.5, Core.Sections.SectionOrigin.Manual)] });

        Assert.Null(AnalysisPolicy.Merge(song, new AnalysisSettings(), null, null, null, null, null, bars).Stored.HeardBarTimes); // off by default

        var suggest = new AnalysisSettings { TempoMap = AnalysisMode.Suggest };
        var (stored, applied, _) = AnalysisPolicy.Merge(song, suggest, null, null, null, null, null, bars);
        Assert.Same(stored, applied);
        Assert.Null(applied.BarTimes);
        Assert.Equal("Tempo changes: 80 to 61 BPM", AnalysisText.Summary(stored, suggest).Line);

        var (_, mapped, lines) = AnalysisPolicy.Merge(song, new AnalysisSettings { TempoMap = AnalysisMode.Apply }, null, null, null, null, null, bars);
        Assert.Equal(bars, mapped.BarTimes);
        Assert.Equal(0.4, mapped.FirstDownbeatSec); // onto the map's bar line
        Assert.Equal(["Tempo map, 80 to 61 BPM"], lines);
        Assert.Contains(bars, b => Math.Abs(b - mapped.Sections[0].StartSec) < 1e-9); // the section moved onto the map's bars

        var cleared = AnalysisPolicy.ClearDetected(mapped);
        Assert.Null(cleared.BarTimes);
        Assert.False(cleared.Grid.IsMapped);
    }

    // ---- Tempo -----------------------------------------------------------------------------------

    /// <summary>
    /// The engine's envelope of a drum loop: kick on 1 and the and of 2, snare on 2 and 4, hi-hat on the eighths, starting at
    /// <paramref name="startSec"/>, with a little noise.
    /// </summary>
    internal static (float[] Flux, float[] Low) Loop(double bpm, double startSec = 0.37, double seconds = 60, Func<double, double>? beatAt = null)
    {
        var frames = (int)(seconds * TempoEstimate.Rate);
        var flux = new float[frames];
        var low = new float[frames];
        var random = new Random(3);
        for (var i = 0; i < frames; i++)
            flux[i] = (float)(random.NextDouble() * 0.05);

        void Hit(double sec, float f, float l)
        {
            var x = sec * TempoEstimate.Rate;
            var i = (int)Math.Floor(x);
            var frac = (float)(x - i);
            if (i < 0 || i + 1 >= frames)
                return;
            flux[i] += f * (1 - frac);
            flux[i + 1] += f * frac;
            low[i] += l * (1 - frac);
            low[i + 1] += l * frac;
        }

        beatAt ??= b => startSec + b * 60 / bpm;
        for (var eighth = 0; beatAt(eighth / 2.0) < seconds; eighth++)
        {
            var t = beatAt(eighth / 2.0);
            var inBar = eighth % 8;
            if (inBar is 0 or 3)
                Hit(t, 1.0f, 1.0f);
            else if (inBar is 2 or 6)
                Hit(t, 0.8f, 0.05f);
            Hit(t, 0.25f, 0f);
        }
        return (flux, low);
    }

    public static TheoryData<double> Tempos => [60, 66.5, 72, 80, 90, 100, 110.25, 120, 128, 140, 150, 160, 172, 180];

    [Theory]
    [MemberData(nameof(Tempos))]
    public void Tempo_and_first_downbeat_of_a_drum_loop(double bpm)
    {
        var (flux, low) = Loop(bpm);
        var result = TempoEstimate.Estimate(flux, low);
        Assert.NotNull(result);
        if (Math.Abs(result.Bpm - bpm) <= 0.5)
        {
            Assert.Equal(4, result.BeatsPerBar);
            Assert.InRange(result.FirstDownbeatSec, 0.34, 0.40);
            return;
        }

        // Half or double is a fair hearing of a loop; it must then be flagged with the other tempo.
        Assert.True(result.NeedsReview, $"{result.Bpm} BPM for a {bpm} BPM loop, not flagged");
        Assert.InRange(result.AlternativeBpm ?? 0, bpm - 0.5, bpm + 0.5);
    }

    [Theory]
    [InlineData(74)]
    [InlineData(96)]
    [InlineData(120)]
    public void Tempo_of_a_loop_in_the_usual_worship_range_is_not_halved_or_doubled(double bpm)
    {
        var (flux, low) = Loop(bpm);
        var result = TempoEstimate.Estimate(flux, low)!;
        Assert.InRange(result.Bpm, bpm - 0.5, bpm + 0.5);
    }

    [Theory]
    [InlineData(72)]
    [InlineData(90)]
    [InlineData(120)]
    public void A_waltz_is_heard_in_three(double bpm)
    {
        // Kick and bass on one, snare on two and three, hi-hat on the eighths, from 0.37 s.
        var frames = 6000;
        var flux = new float[frames];
        var low = new float[frames];
        var random = new Random(5);
        for (var i = 0; i < frames; i++)
            flux[i] = (float)(random.NextDouble() * 0.05);
        for (var eighth = 0; ; eighth++)
        {
            var i = (int)Math.Round((0.37 + eighth * 30.0 / bpm) * 100);
            if (i + 1 >= frames)
                break;
            var inBar = eighth % 6;
            flux[i] += inBar == 0 ? 1.0f : inBar is 2 or 4 ? 0.7f : 0.25f;
            low[i] += inBar == 0 ? 1.0f : inBar is 2 or 4 ? 0.1f : 0f;
        }

        var result = TempoEstimate.Estimate(flux, low)!;
        Assert.Equal(3, result.BeatsPerBar);
        if (Math.Abs(result.Bpm - bpm) <= 0.5)
            Assert.InRange(result.FirstDownbeatSec, 0.34, 0.40);
        else
            Assert.True(result.NeedsReview);
    }

    [Theory]
    [InlineData(74)]
    [InlineData(128)]
    public void A_four_four_loop_stays_in_four(double bpm) => Assert.Equal(4, TempoEstimate.Estimate(Loop(bpm).Flux, Loop(bpm).Low)!.BeatsPerBar);

    [Fact]
    public void A_steady_pulse_with_no_accents_is_flagged_for_review_when_half_or_double_fits()
    {
        // Only hats: every eighth the same. 90 BPM or 180 BPM are equally good answers.
        var frames = 6000;
        var flux = new float[frames];
        for (var t = 0.2; t < 60; t += 60 / 180.0)
            flux[(int)Math.Round(t * 100)] += 1;
        var result = TempoEstimate.Estimate(flux, new float[frames]);
        Assert.NotNull(result);
        Assert.True(result.NeedsReview, $"{result.Bpm} BPM, alternative {result.AlternativeBpm}");
        Assert.NotNull(result.AlternativeBpm);
    }

    [Fact]
    public void Silence_has_no_tempo() => Assert.Null(TempoEstimate.Estimate(new float[6000], new float[6000]));
}
