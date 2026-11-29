// SPDX-License-Identifier: AGPL-3.0-or-later
using RECompose.Core.Analysis;
using RECompose.Core.Library;
using RECompose.Core.Persistence;
using RECompose.Engine;
using RECompose.Presentation.Services;
using RECompose.Presentation.ViewModels;

namespace RECompose.Presentation.Tests;

// Milestone 12 on the Prepare screen: key and tempo from the audio of a song with stems only, the SONG tab's
// suggestions, Accept and Undo, Apply, the master switch and the song's own switch, and Clear detected values.
// The analysis tools are faked with an E major song at 74 BPM; the real engine plays.
public sealed class SmartAnalysisTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rec-smart-" + Guid.NewGuid().ToString("N"));
    private readonly string _endpoint = Path.Combine(Path.GetTempPath(), $"rec-{Guid.NewGuid():N}"[..14] + ".sock");
    private readonly FakeSmartTools _tools = new();

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private DataStore Store => new(Path.Combine(_root, "data"));

    private MainViewModel NewViewModel()
    {
        var executable = Path.Combine(AppContext.BaseDirectory, EnginePaths.ExecutableFileName);
        if (!File.Exists(executable))
        {
            if (Environment.GetEnvironmentVariable("REC_REQUIRE_NATIVE") == "1")
                Assert.Fail($"{EnginePaths.ExecutableFileName} not found");
            Assert.Skip($"{EnginePaths.ExecutableFileName} not found in {AppContext.BaseDirectory}. Run the build script first.");
        }

        var store = Store;
        return new MainViewModel(store, new EngineHostOptions(executable, _endpoint) { IdleExitSeconds = 3 }, new EngineTools(executable),
            new LockedDispatcher(), new ScriptedDialogs(), new SpeechModel(store.Root, allowDownload: false), _tools);
    }

    /// <summary>Stems only, no click and no guide: keys, bass and drums, 60 seconds of silence (8 kHz mono).</summary>
    private string StemsFolder(string name = "Firm Foundation")
    {
        var folder = Path.Combine(_root, "stems", name);
        Directory.CreateDirectory(folder);
        foreach (var stem in new[] { "Keys", "Bass", "Drums" })
        {
            using var w = new BinaryWriter(File.Create(Path.Combine(folder, stem + ".wav")));
            const int rate = 8000;
            var bytes = 60 * rate * 2;
            w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(bytes);
            w.Write(new byte[bytes]);
        }
        return folder;
    }

    private static async Task Eventually(Func<bool> condition, int timeoutMs = 15000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                Assert.Fail("Condition not met in time.");
            await Task.Delay(20);
        }
    }

    private async Task<MainViewModel> ImportedAsync(AnalysisSettings? settings = null, string name = "Firm Foundation", bool expectAnalysis = true)
    {
        var vm = NewViewModel();
        await vm.InitializeAsync();
        if (settings is not null)
            vm.SetAnalysisSettings(settings);
        await vm.ImportFolderAsync(StemsFolder(name));
        var id = vm.Songs[0].Id;
        if (expectAnalysis)
            await Eventually(() => Store.LoadSong(id) is { KeyAnalysis: not null, TempoAnalysis: not null } && !vm.Songs[0].HasActivity);
        else
            await Eventually(() => Store.LoadSong(id) is not null && !vm.Songs[0].HasActivity);
        await vm.LoadSongAsync(id);
        return vm;
    }

    [Fact]
    public async Task A_song_with_stems_only_gets_key_and_tempo_suggestions_each_accepted_as_one_undo_step()
    {
        await using var vm = await ImportedAsync();
        var song = vm.Song!;

        // Suggest changes nothing until the MD accepts.
        Assert.Null(song.Model.OriginalKey);
        Assert.Equal(120, song.Model.Bpm);
        Assert.Equal("Key: E (confident) · Tempo: 74 BPM, 4/4 (or 148)", song.AnalysisLine); // even eighths: double is flagged
        Assert.Equal("Use E", song.UseKeyLabel);
        Assert.Equal("Use 74 BPM", song.UseTempoLabel);
        Assert.Equal(1, _tools.Chromas);
        Assert.Equal(1, _tools.Envelopes);
        Assert.Equal(0, _tools.Loudnesses); // loudness matching is off by default
        Assert.True(vm.Songs[0].HasSuggestion); // the library row's dot

        vm.SetAnalysisSettings(new AnalysisSettings { Key = AnalysisMode.Off, Tempo = AnalysisMode.Off });
        Assert.False(vm.Songs[0].HasSuggestion);
        Assert.False(song.HasAnalysisLine);
        vm.SetAnalysisSettings(new AnalysisSettings());
        Assert.True(vm.Songs[0].HasSuggestion);

        vm.AcceptKeyCommand.Execute(null);
        Assert.Equal("E", song.Model.OriginalKey);
        Assert.Equal(KeySource.Detected, song.Model.KeySource);
        Assert.Equal("Key E from the audio", vm.Toast);
        Assert.False(song.CanUseKey);

        vm.AcceptTempoCommand.Execute(null);
        Assert.Equal(74, song.Model.Bpm, 1);
        Assert.Equal(TempoSource.Detected, song.Model.TempoSource);
        Assert.False(vm.Songs[0].HasSuggestion); // nothing left to accept
        Assert.StartsWith("E · 74 BPM · 4/4", vm.Songs[0].MetaLine, StringComparison.Ordinal);

        vm.UndoCommand.Execute(null);
        Assert.Equal(120, song.Model.Bpm);
        Assert.Equal("E", song.Model.OriginalKey);
        vm.UndoCommand.Execute(null);
        Assert.Null(song.Model.OriginalKey);
        Assert.True(song.CanUseKey);
    }

    [Fact]
    public async Task With_key_on_apply_the_key_fills_itself_in_with_undo_on_the_toast()
    {
        await using var vm = await ImportedAsync(new AnalysisSettings { Key = AnalysisMode.Apply });
        await Eventually(() => vm.Song!.Model.OriginalKey == "E");
        Assert.Equal(KeySource.Detected, vm.Song!.Model.KeySource);
        Assert.Equal(120, vm.Song.Model.Bpm); // tempo is still Suggest
        Assert.Equal("Key E from the audio", vm.Toast);
        Assert.True(vm.ToastCanUndo);
    }

    [Fact]
    public async Task The_file_name_key_wins_and_the_audio_shows_as_a_suggestion()
    {
        await using var vm = await ImportedAsync(new AnalysisSettings { Key = AnalysisMode.Apply }, name: "Firm Foundation - F - Live");
        var song = vm.Song!;
        Assert.Equal("F", song.Model.OriginalKey);
        Assert.StartsWith("Audio sounds like E", song.AnalysisLine, StringComparison.Ordinal);
        Assert.Equal("Use E", song.UseKeyLabel);

        vm.AcceptKeyCommand.Execute(null);
        Assert.Equal("E", song.Model.OriginalKey);

        // Clear detected values: the name's key comes back, in one undo step.
        vm.AcceptTempoCommand.Execute(null);
        vm.ClearDetectedCommand.Execute(null);
        Assert.Equal("F", song.Model.OriginalKey);
        Assert.Equal(120, song.Model.Bpm);
        Assert.False(song.CanClearDetected);
        vm.UndoCommand.Execute(null);
        Assert.Equal("E", song.Model.OriginalKey);
        Assert.Equal(74, song.Model.Bpm, 1);
    }

    [Fact]
    public async Task A_key_typed_by_hand_stays_through_re_analyse()
    {
        await using var vm = await ImportedAsync(new AnalysisSettings { Key = AnalysisMode.Apply });
        await Eventually(() => vm.Song!.Model.OriginalKey == "E");
        vm.Song!.KeyText = "G";
        vm.ApplySongEditsCommand.Execute(null);
        Assert.Equal(KeySource.Manual, vm.Song.Model.KeySource);

        await vm.SmartAnalyseAsync(vm.Song.Id, byHand: true);
        Assert.Equal("G", vm.Song.Model.OriginalKey);
        Assert.Equal(2, _tools.Chromas);
        Assert.StartsWith("Audio sounds like E", vm.Song.AnalysisLine, StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_smart_analysis_off_no_job_runs_and_accepted_values_stay()
    {
        await using var vm = await ImportedAsync(new AnalysisSettings { Enabled = false }, expectAnalysis: false);
        Assert.Equal(0, _tools.Chromas + _tools.Envelopes + _tools.Loudnesses);
        Assert.Null(vm.Song!.Model.KeyAnalysis);
        Assert.Equal(string.Empty, vm.Song.AnalysisLine);
        Assert.False(vm.Song.AnalysisEnabled);

        await vm.SmartAnalyseAsync(vm.Song.Id, byHand: true);
        Assert.Equal(0, _tools.Chromas);
        Assert.Equal("Smart analysis is off for this song", vm.Toast);
    }

    [Fact]
    public async Task A_song_set_to_off_has_no_suggestions_and_is_skipped_by_re_analyse()
    {
        await using var vm = await ImportedAsync();
        var song = vm.Song!;
        Assert.True(song.HasAnalysisLine);

        song.AnalysisOff = true;
        Assert.True(song.Model.Analysis!.Off);
        Assert.False(song.HasAnalysisLine);
        Assert.False(song.CanUseKey);

        await vm.SmartAnalyseAsync(song.Id, byHand: true);
        Assert.Equal(1, _tools.Chromas);

        song.AnalysisOff = false;
        Assert.Null(song.Model.Analysis);
        Assert.True(song.HasAnalysisLine);
    }

    [Fact]
    public async Task Loudness_matching_on_apply_sets_the_master_offset()
    {
        await using var vm = await ImportedAsync(new AnalysisSettings { Loudness = AnalysisMode.Apply, LoudnessTargetLufs = -16 });
        await Eventually(() => vm.Song!.Model.LoudnessOffsetDb is not null);
        Assert.Equal(-4, vm.Song!.Model.LoudnessOffsetDb); // −12 LUFS to −16
        Assert.Equal(-4, vm.Song.Master.LevelOffsetDb);
        Assert.Equal("Matched −4.0 dB", vm.Song.Master.OffsetText);
        Assert.Equal(vm.Song.Master.GainDb - 4, vm.Song.Master.EngineGainDb, 3);
    }

    [Fact]
    public async Task Key_changes_stay_hidden_until_the_MD_turns_them_on()
    {
        await using var vm = await ImportedAsync();
        var id = vm.Song!.Id;
        vm.CommitSections(
        [
            Core.Sections.Section.Create("Verse 1", 0, Core.Sections.SectionOrigin.Manual),
            Core.Sections.Section.Create("Chorus 1", 16, Core.Sections.SectionOrigin.Manual),
            Core.Sections.Section.Create("Chorus 2", 32, Core.Sections.SectionOrigin.Manual),
        ], "added sections");
        var chorus2 = vm.Song.Model.Sections[2].Id;

        // A song in one key: no KEY column, no hint.
        Assert.False(vm.Sections.ShowKeys);
        Assert.False(vm.Sections.HasKeyHint);

        // The audio hears the last chorus up a tone: a hint, still no column.
        vm.UpdateSong(id, s => s with { OriginalKey = "E", KeyAnalysis = new KeyAnalysis { Key = "E", SectionKeys = new() { [chorus2] = "F#" } } });
        Assert.False(vm.Sections.ShowKeys);
        Assert.Equal("The audio hears a key change in Chorus 2 (F♯).", vm.Sections.KeyHint);

        vm.Sections.ShowKeyChangesCommand.Execute(null);
        Assert.True(vm.Sections.ShowKeys);
        Assert.False(vm.Sections.HasKeyHint);
        var row = vm.Sections.Rows.Single(r => r.Id == chorus2);
        Assert.Equal("Use F♯", row.UseHeardKeyLabel);
        Assert.Equal("Song key (E)", row.KeyChoice.Name);

        row.UseHeardKeyCommand.Execute(null);
        row = vm.Sections.Rows.Single(r => r.Id == chorus2);
        Assert.Equal("F#", vm.Song.Model.Sections[2].Key);
        Assert.Equal("E → F♯", row.KeyChangeText);
        Assert.False(row.HasHeardKey);
        Assert.Equal(6, vm.Song.Plan.Items.Single(i => i.Section?.Id == chorus2).SongPitchClass); // the pad follows

        // Off puts every section back in the song's key, in one undo step.
        vm.Sections.ShowKeys = false;
        Assert.False(vm.Sections.ShowKeys);
        Assert.Null(vm.Song.Model.Sections[2].Key);
        Assert.Equal(4, vm.Song.Plan.Items.Single(i => i.Section?.Id == chorus2).SongPitchClass);
        vm.UndoCommand.Execute(null);
        Assert.True(vm.Sections.ShowKeys);
        Assert.Equal("F#", vm.Song.Model.Sections[2].Key);
    }

    [Fact]
    public async Task Singer_range_stays_hidden_until_switched_on_then_suggests_a_key()
    {
        await using var vm = await ImportedAsync(); // singer range is off by default
        Assert.Equal(0, _tools.Pitches);
        Assert.False(vm.Song!.ShowsSingerRange);

        // "Keys", "Bass" and "Drums": no vocal stem, so nothing to listen to even when on.
        vm.SetAnalysisSettings(new AnalysisSettings { SingerRange = AnalysisMode.Suggest });
        Assert.True(vm.Song.ShowsSingerRange);
        await vm.SmartAnalyseAsync(vm.Song.Id, byHand: true);
        Assert.Equal(0, _tools.Pitches);

        vm.UpdateSong(vm.Song.Id, s => s with
        {
            OriginalKey = "G",
            Tracks = [.. s.Tracks, s.Tracks[0] with { Id = "lead", Name = "Lead Vox", Group = TrackGroups.Vocals }],
        });
        await vm.SmartAnalyseAsync(vm.Song.Id, byHand: true);
        Assert.Equal(1, _tools.Pitches);
        Assert.Equal("G3–D5", vm.Song.Model.VocalRange!.Text);

        vm.Song.SingerRangeText = "A2-E4";
        vm.ApplySongEditsCommand.Execute(null);
        Assert.Equal("A2–E4", vm.Song.Model.SingerRange);
        Assert.Contains("Lead vocal G3–D5 · For A2–E4: A (+2)", vm.Song.AnalysisLine, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_a_guide_the_MD_can_find_sections_from_the_audio_each_to_review()
    {
        await using var vm = await ImportedAsync();
        Assert.True(vm.Sections.CanFindFromAudio);
        Assert.Empty(vm.Song!.Model.Sections); // never on its own

        await vm.FindSectionsFromAudioAsync();
        var sections = vm.Song.Model.Sections;
        Assert.NotEmpty(sections);
        Assert.All(sections, s => Assert.True(s.NeedsReview));
        Assert.All(sections, s => Assert.Equal(Core.Sections.SectionOrigin.Audio, s.Origin));
        Assert.StartsWith($"Found {sections.Count} sections from the audio", vm.Sections.ResultText, StringComparison.Ordinal);
        Assert.True(vm.Sections.ReviewCount > 0);

        vm.UndoCommand.Execute(null);
        Assert.Empty(vm.Song.Model.Sections);

        vm.SetAnalysisSettings(new AnalysisSettings { Sections = AnalysisMode.Off });
        Assert.False(vm.Sections.CanFindFromAudio);
        Assert.False(vm.Sections.FindFromAudioCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_click_named_track_01_is_heard_as_a_click_in_the_import_review()
    {
        var executable = Path.Combine(AppContext.BaseDirectory, EnginePaths.ExecutableFileName);
        if (!File.Exists(executable))
            Assert.Skip($"{EnginePaths.ExecutableFileName} not found. Run the build script first.");

        // 40 s of a 96 BPM click at 22.05 kHz: 25 ms blips, accent on 1, silence between.
        var folder = Path.Combine(_root, "stems", "Unnamed");
        Directory.CreateDirectory(folder);
        const int rate = 22050;
        var samples = new short[40 * rate];
        for (var k = 0; k * 60.0 / 96 < 39; k++)
        {
            var start = (int)((0.5 + k * 60.0 / 96) * rate);
            for (var i = 0; i < 0.025 * rate; i++)
                samples[start + i] = (short)((k % 4 == 0 ? 16000 : 8000) * Math.Sin(2 * Math.PI * (k % 4 == 0 ? 2000 : 1000) * i / rate) * Math.Exp(-i / (0.006 * rate)));
        }
        foreach (var name in new[] { "Track 01", "Keys" })
        {
            using var w = new BinaryWriter(File.Create(Path.Combine(folder, name + ".wav")));
            var bytes = samples.Length * 2;
            w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(bytes);
            foreach (var s in name == "Keys" ? new short[samples.Length] : samples)
                w.Write(s);
        }

        var import = new ImportService(Store, new EngineTools(executable));
        var suggested = await import.ScanAsync(folder, [], AnalysisMode.Suggest);
        var track = suggested.Files.Single(f => f.Name == "Track 01");
        Assert.Equal(TrackRole.Click, track.Heard);
        Assert.Equal(TrackRole.Music, track.Detected.Role); // Suggest changes nothing
        Assert.Null(suggested.Files.Single(f => f.Name == "Keys").Heard); // its name says Keys: not listened to

        var applied = await import.ScanAsync(folder, [], AnalysisMode.Apply);
        Assert.Equal(TrackRole.Click, applied.Files.Single(f => f.Name == "Track 01").Detected.Role);

        var off = await import.ScanAsync(folder, [], AnalysisMode.Off);
        Assert.Null(off.Files.Single(f => f.Name == "Track 01").Heard);
    }

    /// <summary>An E major song at 74 BPM, as the engine's chroma and envelope modes would report it; no click, no guide.</summary>
    private sealed class FakeSmartTools : IAnalysisTools, ISmartAnalysisTools
    {
        public int Chromas { get; private set; }
        public int Envelopes { get; private set; }
        public int Loudnesses { get; private set; }

        public Task<OnsetsResult> OnsetsAsync(string file, CancellationToken ct = default) => Task.FromResult(new OnsetsResult(false, "no click", 0, []));

        public Task<TranscriptResult> TranscribeAsync(string file, string model, string prompt, IProgress<double>? progress = null, CancellationToken ct = default) =>
            Task.FromResult(new TranscriptResult(false, "no guide", string.Empty, 0, []));

        public Task<ChromaResult> ChromaAsync(IReadOnlyList<MixFile> files, CancellationToken ct = default)
        {
            Chromas++;
            int[][] bar = [[4, 8, 11], [9, 13, 16], [11, 15, 18], [4, 8, 11]]; // E A B E
            var frames = new List<float[]>();
            for (var i = 0; i < 4; i++)
                foreach (var chord in bar)
                    for (var f = 0; f < 20; f++)
                    {
                        var frame = Enumerable.Repeat(0.04f, 12).ToArray();
                        foreach (var note in chord)
                            frame[note % 12] += 1;
                        frames.Add(frame);
                    }
            return Task.FromResult(new ChromaResult(true, null, 0.1, frames));
        }

        public Task<EnvelopeResult> EnvelopeAsync(IReadOnlyList<MixFile> files, CancellationToken ct = default)
        {
            Envelopes++;
            var flux = new float[6000];
            var low = new float[6000];
            for (var eighth = 0; ; eighth++)
            {
                var i = (int)Math.Round((0.4 + eighth * 30.0 / 74) * 100);
                if (i >= flux.Length)
                    break;
                var inBar = eighth % 8;
                flux[i] += inBar is 0 or 3 ? 1.0f : inBar is 2 or 6 ? 0.8f : 0.25f;
                low[i] += inBar is 0 or 3 ? 1.0f : 0f;
            }
            return Task.FromResult(new EnvelopeResult(true, null, flux, low));
        }

        public int Pitches { get; private set; }

        /// <summary>A lead vocal held on G3 and D5, twenty seconds in all.</summary>
        public Task<PitchResult> PitchAsync(string file, CancellationToken ct = default)
        {
            Pitches++;
            var f0 = Enumerable.Range(0, 1000).Select(i => i % 2 == 0 ? 196f : 587.33f).ToList();
            return Task.FromResult(new PitchResult(true, null, f0, f0.Select(_ => 0.95f).ToList()));
        }

        public Task<LoudnessResult> LoudnessAsync(IReadOnlyList<MixFile> files, CancellationToken ct = default)
        {
            Loudnesses++;
            return Task.FromResult(new LoudnessResult(true, null, -12, -6));
        }
    }
}
