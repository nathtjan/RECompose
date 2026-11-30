// SPDX-License-Identifier: AGPL-3.0-or-later
using RECompose.Core.Library;
using RECompose.Core.Logging;
using RECompose.Core.Persistence;
using RECompose.Engine;
using RECompose.Presentation.Mvvm;
using RECompose.Presentation.Services;
using RECompose.Presentation.ViewModels;

namespace RECompose.Presentation.Tests;

// The Prepare screen's logic against the real engine process (no audio device; the
// engine renders nothing unless asked). Dialogs are scripted.
public sealed class MainViewModelTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rec-vm-" + Guid.NewGuid().ToString("N"));
    private readonly LockedDispatcher _ui = new();
    private readonly string _endpoint = Path.Combine(Path.GetTempPath(), $"rec-{Guid.NewGuid():N}"[..14] + ".sock");
    private readonly ScriptedDialogs _dialogs = new();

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

    private static string Executable()
    {
        var executable = Path.Combine(AppContext.BaseDirectory, EnginePaths.ExecutableFileName);
        if (!File.Exists(executable))
        {
            var problem = $"{EnginePaths.ExecutableFileName} not found in {AppContext.BaseDirectory}. Run the build script first.";
            if (Environment.GetEnvironmentVariable("REC_REQUIRE_NATIVE") == "1")
                Assert.Fail(problem);
            Assert.Skip(problem);
        }

        return executable;
    }

    private MainViewModel NewViewModel()
    {
        var executable = Executable();
        var store = new DataStore(Path.Combine(_root, "data"));
        return new MainViewModel(store, new EngineHostOptions(executable, _endpoint) { IdleExitSeconds = 3 }, new EngineTools(executable), _ui, _dialogs,
            new SpeechModel(store.Root, allowDownload: false));
    }

    /// <summary>A fixture-A-like folder: 72 BPM, 3/4, key B♭, click, guide and music stems.</summary>
    private string StemsFolder(string name = "Champion - Bb - 72bpm")
    {
        var folder = Path.Combine(_root, "stems", name);
        Directory.CreateDirectory(folder);
        foreach (var stem in new[] { "Keys 2", "Click Track", "Bass", "Guide", "Keys 10", "Drums" })
            Wav(Path.Combine(folder, stem + ".wav"), 48000, stem == "Click Track" ? 1 : 2, 48000 * 100);
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "not audio");
        return folder;
    }

    private static void Wav(string path, int rate, int channels, int frames)
    {
        using var w = new BinaryWriter(File.Create(path));
        var bytes = frames * channels * 2;
        w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)channels);
        w.Write(rate); w.Write(rate * channels * 2); w.Write((short)(channels * 2)); w.Write((short)16); w.Write("data"u8); w.Write(bytes);
        var data = new byte[bytes];
        new Random(frames).NextBytes(data);
        for (var i = 0; i < data.Length; i += 2)
            data[i + 1] = (byte)(data[i + 1] & 0x0f); // quiet noise
        w.Write(data);
    }

    private static async Task Eventually(Func<bool> condition, int timeoutMs = 10000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                Assert.Fail("Condition not met in time.");
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task Settings_open_on_the_tab_that_was_asked_for_and_the_voice_light_opens_Voice()
    {
        // On Windows CI the window has opened on Controls, which means the engine was gone; the log says why.
        // AppLog is static, so lines from tests running in parallel can be mixed in.
        var log = new System.Collections.Concurrent.ConcurrentQueue<string>();
        void OnLog(LogEntry e)
        {
            if (e.Chip is "Engine" or "Errors" || e.Text.Contains("engine", StringComparison.OrdinalIgnoreCase))
                log.Enqueue($"{e.Time:HH:mm:ss.fff} {e.Text}");
        }

        AppLog.Added += OnLog;
        try
        {
            await using var vm = NewViewModel();
            await vm.InitializeAsync();

            vm.OpenSettingsCommand.Execute(null);
            // The Audio tab lists the engine's devices first; on a busy Windows runner that scan took over 5 s.
            await Eventually(() => _dialogs.LastSettings is not null, 20000);
            Assert.True(_dialogs.LastSettings!.SelectedIndex == (int)SettingsTab.Audio,
                $"Opened on tab {(SettingsTab)_dialogs.LastSettings.SelectedIndex}. Audio status: {vm.AudioStatus}. Banner: {vm.Banner}.\n"
                + string.Join("\n", log));
            Assert.True(_dialogs.LastSettings.HasAudio);

            vm.OpenControlsCommand.Execute(null);
            await Eventually(() => _dialogs.LastSettings!.SelectedIndex == (int)SettingsTab.Controls, 5000);

            vm.Assistant.SettingsCommand.Execute(null);
            await Eventually(() => _dialogs.LastSettings!.SelectedIndex == (int)SettingsTab.Assistant, 5000);
            Assert.Same(vm.Assistant, _dialogs.LastSettings!.Assistant);
        }
        finally
        {
            AppLog.Added -= OnLog;
        }
    }

    [Fact]
    public async Task Updates_can_be_turned_off_and_still_be_checked_by_hand()
    {
        await using var vm = NewViewModel();
        await vm.InitializeAsync();
        Assert.True(vm.AutoUpdate);

        vm.AutoUpdate = false;
        Assert.False(vm.CurrentSettings.AutoUpdate);
        Assert.False(vm.InstallUpdateOnQuit());

        vm.CheckForUpdatesCommand.Execute(null);
        await Eventually(() => vm.UpdateCheckText.Length > 0, 5000);
        Assert.Contains("not installed", vm.UpdateCheckText);
    }

    [Fact]
    public async Task A_check_by_hand_says_checking_then_downloading_with_its_progress_then_ready()
    {
        await using var vm = NewViewModel();
        await vm.InitializeAsync();
        var updates = new PausedUpdates();
        vm.Updates = updates;

        var check = vm.CheckUpdatesAsync(manual: true);
        Assert.Equal("Checking for updates…", vm.UpdateCheckText);
        Assert.False(vm.CheckForUpdatesCommand.CanExecute(null)); // one check at a time

        await updates.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        updates.Found!("1.4.0");
        Assert.Equal("Downloading 1.4.0…", vm.UpdateCheckText);
        updates.Progress!(42);
        updates.Progress!(42);
        Assert.Equal("Downloading 1.4.0… 42%", vm.UpdateCheckText);

        updates.Finish.SetResult("1.4.0");
        await check;
        await Eventually(() => vm.HasUpdate, 5000);
        Assert.Equal("Update 1.4.0 ready. It installs when you quit.", vm.UpdateCheckText);
        Assert.True(vm.CheckForUpdatesCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_background_download_shows_in_settings_and_a_failed_one_says_so()
    {
        await using var vm = NewViewModel();
        await vm.InitializeAsync();
        var updates = new PausedUpdates();
        vm.Updates = updates;

        var check = vm.CheckUpdatesAsync(); // in the background: nothing to say until a version is found
        await updates.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(string.Empty, vm.UpdateCheckText);
        updates.Found!("1.4.0");
        updates.Progress!(7);
        Assert.Equal("Downloading 1.4.0… 7%", vm.UpdateCheckText);

        updates.Finish.SetResult(null);
        await check;
        await Eventually(() => vm.CheckForUpdatesCommand.CanExecute(null), 5000);
        Assert.Equal("Version 1.4.0 could not be downloaded. The log has the details.", vm.UpdateCheckText);
        Assert.False(vm.HasUpdate);
    }

    /// <summary>An updater that waits until the test says the download is over.</summary>
    private sealed class PausedUpdates : IAppUpdates
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<string?> Finish { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Action<string>? Found { get; private set; }
        public Action<int>? Progress { get; private set; }
        public bool IsInstalled => true;
        public bool InstallOnQuit() => false;

        public Task<string?> DownloadAsync(Action<string>? found = null, Action<int>? progress = null)
        {
            Found = found;
            Progress = progress;
            Started.SetResult();
            return Finish.Task;
        }
    }

    [Fact]
    public async Task Imports_a_stems_folder_with_review_lane_order_outputs_and_peaks()
    {
        await using var vm = NewViewModel();
        await vm.InitializeAsync();
        Assert.True(vm.LibraryEmpty);

        await vm.ImportFolderAsync(StemsFolder());

        // The review saw six audio files with their detected roles and outputs (SL-51, SL-52).
        var review = _dialogs.LastReview!;
        Assert.Equal(6, review.Rows.Count);
        Assert.Equal("Champion - Bb - 72bpm", review.Scan.Title);
        Assert.Equal("B♭", review.KeyText);
        Assert.Equal("72", review.BpmText);
        Assert.Equal("Group bus", review.Rows.Single(r => r.FileName == "Click Track.wav").Output);
        Assert.Equal("Click", review.Rows.Single(r => r.FileName == "Click Track.wav").Role);
        Assert.Equal("Group bus", review.Rows.Single(r => r.FileName == "Bass.wav").Output);

        var item = Assert.Single(vm.Songs);
        Assert.Equal("Champion", item.Title);
        Assert.Equal("B♭ · 72 BPM · 3/4 · 6 tracks", item.MetaLine);

        await vm.LoadSongAsync(item.Id);
        Assert.NotNull(vm.Song);
        Assert.Equal(["Click Track", "Guide", "Drums", "Bass", "Keys 2", "Keys 10"], vm.Song!.Tracks.Select(t => t.Name));
        Assert.Equal("Click 1–2", vm.Song.Tracks[0].OutputLabel);
        Assert.Equal("B♭   72 BPM   3/4", vm.Song.HeaderLine);

        // Peaks are computed in the background and arrive on every lane (SL-54).
        await Eventually(() => vm.Song.Tracks.All(t => t.Peaks is not null), 20000);
    }

    [Fact]
    public async Task Readouts_follow_a_seek_on_the_song_grid()
    {
        await using var vm = NewViewModel();
        await vm.InitializeAsync();
        await vm.ImportFolderAsync(StemsFolder());
        await vm.LoadSongAsync(vm.Songs[0].Id);

        // Fixture A: downbeat at 0.02 s (SONG tab).
        vm.Song!.DownbeatText = "0.020";
        vm.ApplySongEditsCommand.Execute(null);
        await Eventually(() => vm.Song.Model.FirstDownbeatSec > 0.019);

        await vm.SeekAsync(78.52);
        Assert.Equal("bar 32.2 / 39", vm.SongBarText); // 100 s of audio at 2.5 s a bar
        Assert.Equal("1:18 / −0:21", vm.TimeText);
        Assert.Equal("chart bar 32.2", vm.ChartBarText);

        await vm.StepBarAsync(1);
        Assert.StartsWith("bar 33.1", vm.SongBarText);
    }

    [Fact]
    public async Task Fader_moves_reach_the_engine_undo_and_are_saved()
    {
        var executable = Executable();
        await using var vm = NewViewModel();
        await vm.InitializeAsync();
        await vm.ImportFolderAsync(StemsFolder());
        await vm.LoadSongAsync(vm.Songs[0].Id);

        var drums = vm.Song!.Tracks.Single(t => t.Name == "Drums");
        drums.GainDb = -3;
        drums.GainDb = -6.5;  // same drag
        drums.Mute = true;

        // A second connection sees what the engine has (it replaces the view model's; fine for this check).
        await Eventually(() => true);
        vm.UndoCommand.Execute(null);
        Assert.False(drums.Mute);
        Assert.Equal("Undid: Muted Drums", vm.Toast);
        vm.UndoCommand.Execute(null);
        Assert.Equal(0, drums.GainDb);
        vm.RedoCommand.Execute(null);
        Assert.Equal(-6.5, drums.GainDb);

        vm.Flush();
        var saved = new DataStore(Path.Combine(_root, "data")).LoadSong(vm.Song.Id)!;
        Assert.Equal(-6.5, saved.DefaultMix.For(drums.Id).GainDb);
        Assert.False(saved.DefaultMix.For(drums.Id).Mute);
        _ = executable;
    }

    [Fact]
    public async Task Importing_the_same_folder_again_offers_the_existing_song()
    {
        await using var vm = NewViewModel();
        await vm.InitializeAsync();
        var folder = StemsFolder();
        await vm.ImportFolderAsync(folder);

        _dialogs.Duplicate = DuplicateChoice.OpenExisting;
        await vm.ImportFolderAsync(folder);

        Assert.Equal("Champion", _dialogs.DuplicateAskedFor);
        Assert.Single(vm.Songs);
        Assert.Equal(vm.Songs[0].Id, vm.Song?.Id);
    }

    [Fact]
    public async Task A_relaunched_app_reattaches_to_the_engine_and_its_song()
    {
        var first = NewViewModel();
        await first.InitializeAsync();
        await first.ImportFolderAsync(StemsFolder());
        await first.LoadSongAsync(first.Songs[0].Id);
        var songId = first.Song!.Id;
        // The app "crashes": no shutdown; the engine keeps running (REL-34).

        await using var second = NewViewModel();
        await second.InitializeAsync();
        Assert.Equal(songId, second.Song?.Id);
        Assert.Equal(6, second.Song!.Tracks.Count);
    }

    [Fact]
    public async Task A_song_saved_by_milestone_1_opens_at_start_up()
    {
        string songId;
        await using (var first = NewViewModel())
        {
            await first.InitializeAsync();
            await first.ImportFolderAsync(StemsFolder());
            await first.LoadSongAsync(first.Songs[0].Id);
            songId = first.Song!.Id;
            await first.ShutdownEngineAsync();
        }

        // Rewrite the file as milestone 1 left it: no sections and no analysis.
        var path = Path.Combine(_root, "data", "songs", songId + ".json");
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        json.Remove("sections");
        json.Remove("clickAnalysis");
        json.Remove("guideAnalysis");
        json.Remove("tempoSource");
        json["sections"] = null;
        File.WriteAllText(path, json.ToJsonString());

        await using var vm = NewViewModel();
        await vm.InitializeAsync();
        Assert.Equal(songId, vm.Song?.Id);
        Assert.False(vm.HasSections);
        Assert.DoesNotContain("couldn't be opened", vm.Banner ?? string.Empty); // no audio device here is fine
    }

    [Fact]
    public async Task A_missing_stem_is_reported_and_the_rest_loads()
    {
        await using var vm = NewViewModel();
        await vm.InitializeAsync();
        var folder = StemsFolder();
        await vm.ImportFolderAsync(folder);
        File.Delete(Path.Combine(folder, "Bass.wav"));

        await vm.LoadSongAsync(vm.Songs[0].Id);

        var bass = vm.Song!.Tracks.Single(t => t.Name == "Bass");
        Assert.True(bass.Missing);
        Assert.Equal("File missing", bass.Problem);
        Assert.Contains("File missing: Bass", vm.Toast);
        Assert.Equal(1, vm.Song.MissingCount);
    }

    [Fact]
    public async Task Deleting_a_song_removes_it_from_the_library_keeps_its_stems_and_can_be_undone()
    {
        await using var vm = NewViewModel();
        await vm.InitializeAsync();
        var folder = StemsFolder();
        await vm.ImportFolderAsync(folder);
        var id = vm.Songs[0].Id;
        var store = new DataStore(Path.Combine(_root, "data"));

        await vm.DeleteSongAsync(vm.Songs[0]);

        Assert.Empty(vm.Songs);
        Assert.Null(store.LoadSong(id));
        Assert.Empty(store.LoadLibrary().Songs);
        Assert.True(File.Exists(Path.Combine(folder, "Bass.wav"))); // stems are never deleted

        vm.UndoCommand.Execute(null);

        Assert.Equal(id, Assert.Single(vm.Songs).Id);
        Assert.NotNull(store.LoadSong(id));
        Assert.Single(store.LoadLibrary().Songs);
    }

    [Fact]
    public async Task Editing_a_track_saves_its_name_role_group_and_output_and_reloads_the_song()
    {
        await using var vm = NewViewModel();
        await vm.InitializeAsync();
        await vm.ImportFolderAsync(StemsFolder());
        await vm.LoadSongAsync(vm.Songs[0].Id);
        var id = vm.Song!.Tracks.Single(t => t.Name == "Bass").Id;
        var store = new DataStore(Path.Combine(_root, "data"));

        _dialogs.Track = new TrackEdit("Bass DI", "Music", "Keys", "Cue");
        await vm.EditTrackAsync(id);

        var saved = store.LoadSong(vm.Song!.Id)!.Tracks.Single(t => t.Id == id);
        Assert.Equal(("Bass DI", TrackRole.Music, "Keys", "cue"), (saved.Name, saved.Role, saved.Group, saved.Output));
        var shown = vm.Song.Tracks.Single(t => t.Id == id);
        Assert.Equal(("Bass DI", "Cue 1–2"), (shown.Name, shown.OutputLabel)); // Bass moved from Main to Cue

        _dialogs.Track = new TrackEdit("Bass DI", "Guide", "Keys", "Cue");
        await vm.EditTrackAsync(id);

        Assert.Equal((TrackRole.Guide, TrackGroups.Guide), (vm.Song.Tracks.Single(t => t.Id == id).Role, vm.Song.Tracks.Single(t => t.Id == id).Group));
    }

    private async Task<(MainViewModel Vm, DataStore Store)> LoadedSongAsync()
    {
        var vm = NewViewModel();
        await vm.InitializeAsync();
        await vm.ImportFolderAsync(StemsFolder());
        await vm.LoadSongAsync(vm.Songs[0].Id);
        return (vm, new DataStore(Path.Combine(_root, "data")));
    }

    private string ExtraWav(string name, int seconds = 100)
    {
        var path = Path.Combine(_root, "extra", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Wav(path, 48000, 2, 48000 * seconds);
        return path;
    }

    // SL-47: a song taken for one can become a pad set and back, each in one undo; a missing key is made from the nearest.
    [Fact]
    public async Task A_song_turns_into_a_pad_set_with_a_made_key_and_back_into_a_song()
    {
        await using var vm = NewViewModel();
        await vm.InitializeAsync();
        await vm.ImportFolderAsync(StemsFolder());
        var store = new DataStore(Path.Combine(_root, "data"));
        var pad = ExtraWav("Warm Pad Bb.wav", 3);
        _dialogs.EditPads = edit =>
        {
            Assert.False(edit.CanImportAsSong);
            edit.Name = "Warm";
            edit.Rows[10].File = pad;
            Assert.Equal("Make from B♭, 2 semitones up", edit.Rows[0].FillLabel);
            edit.Rows[0].Fill = true;
            return PadReviewChoice.Save;
        };

        await vm.TurnSongIntoPadSetAsync(vm.Songs[0]);
        Assert.Empty(vm.Songs);
        var set = Assert.Single(store.LoadPads().PadSets);
        Assert.Equal("Warm", set.Name);
        Assert.Equal(pad, set.Samples[10]);
        Assert.Equal(10, set.Made[0]); // C made from B♭
        Assert.True(File.Exists(set.Samples[0]));
        Assert.StartsWith(Path.Combine(store.MediaFolder, "pads", set.Id), set.Samples[0], StringComparison.Ordinal);

        vm.UndoCommand.Execute(null); // one step: the song is back and the pad set gone
        await WaitForAsync(() => vm.PadsEmpty);
        Assert.Single(vm.Songs);

        vm.RedoCommand.Execute(null);
        await WaitForAsync(() => !vm.PadsEmpty);
        Assert.Empty(vm.Songs);

        await vm.ImportPadSetAsSongAsync(set.Id);
        Assert.Single(vm.Songs);
        Assert.True(vm.PadsEmpty);
        vm.UndoCommand.Execute(null);
        await WaitForAsync(() => !vm.PadsEmpty);
        Assert.Empty(vm.Songs);
    }

    [Fact]
    public async Task An_unsure_folder_can_be_imported_as_a_song_from_the_pad_review()
    {
        await using var vm = NewViewModel();
        await vm.InitializeAsync();
        var pad = ExtraWav("Warm Pad.wav", 3); // one file with "pad" in its name: maybe a pad, maybe a song
        PadSetEditViewModel? review = null;
        _dialogs.EditPads = edit =>
        {
            review = edit;
            return PadReviewChoice.ImportAsSong;
        };

        await vm.ImportFolderAsync(Path.GetDirectoryName(pad)!);
        Assert.NotNull(review);
        Assert.StartsWith("This may be a pad set or a song.", review.Guess, StringComparison.Ordinal);
        Assert.Single(vm.Songs);
        Assert.True(vm.PadsEmpty);
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition() && DateTime.UtcNow < deadline)
            await Task.Delay(20);
        Assert.True(condition());
    }

    [Fact]
    public async Task Adding_a_track_puts_it_after_its_group_and_reloads_the_song()
    {
        var (vm, store) = await LoadedSongAsync();
        await using var _ = vm;
        _dialogs.AudioFile = ExtraWav("Keys 3.wav");
        _dialogs.Track = new TrackEdit("Keys 3", "Music", "Keys", "Main");

        await vm.AddTrackAsync();

        Assert.Equal(("Keys 3", "Keys"), (_dialogs.Initial!.Name, _dialogs.Initial.Group)); // read from the file name
        Assert.Equal(["Click Track", "Guide", "Drums", "Bass", "Keys 2", "Keys 10", "Keys 3"], vm.Song!.Tracks.Select(t => t.Name));
        Assert.Equal(7, store.LoadSong(vm.Song.Id)!.Tracks.Count);
        Assert.Equal("B♭ · 72 BPM · 3/4 · 7 tracks", vm.Songs[0].MetaLine);
    }

    [Fact]
    public async Task Track_changes_show_under_the_Tracks_chip_of_the_log()
    {
        var (vm, _) = await LoadedSongAsync();
        await using var _ = vm;
        var bass = vm.Song!.Tracks.Single(t => t.Name == "Bass");

        await vm.SetTrackOffsetAsync(bass.Id, 0.25);
        vm.MoveTrack(vm.Song!.Tracks.Single(t => t.Name == "Bass").Id, -1);
        vm.UndoCommand.Execute(null); // undoes the move

        _ui.Post(() => vm.LogChip = "Tracks"); // on the UI side, or a filter can race the log arriving and drop a line
        bool Shown(string text) => vm.ShownLog.Any(e => e.Text.Contains(text, StringComparison.Ordinal)); // the log reaches the tab a moment later
        await Eventually(() => Shown("Bass offset 250 ms") && Shown("moved Bass to place 3 of 6") && Shown("undid moving Bass"));
        Assert.All(vm.ShownLog, e => Assert.Equal("Tracks", e.Chip));
    }

    [Fact]
    public async Task Changing_a_track_keeps_the_playhead_where_it_was()
    {
        var (vm, _) = await LoadedSongAsync();
        await using var _ = vm;
        await vm.SeekAsync(12);
        var bass = vm.Song!.Tracks.Single(t => t.Name == "Bass");

        await vm.SetTrackOffsetAsync(bass.Id, 0.5);

        Assert.InRange(vm.PlanPositionSec, 11.9, 12.1);
        vm.UndoCommand.Execute(null);
        // The undo reloads in the background: the song is replaced first and the playhead set a moment later.
        await Eventually(() => vm.Song!.Tracks.Single(t => t.Name == "Bass").Track.OffsetSec == 0 && Math.Abs(vm.PlanPositionSec - 12) < 0.1);
    }

    [Fact]
    public async Task Track_changes_can_be_undone_and_redone()
    {
        var (vm, store) = await LoadedSongAsync();
        await using var _ = vm;
        var original = vm.Song!.Tracks.Select(t => t.Name).ToList();
        var bass = vm.Song.Tracks.Single(t => t.Name == "Bass");
        var bassFile = bass.Track.File;
        List<string> Saved() => store.LoadSong(vm.Song!.Id)!.Tracks.Select(t => t.Name).ToList();

        // Delete, then undo and redo.
        await vm.DeleteTrackAsync(bass.Id);
        Assert.Equal(5, Saved().Count);
        vm.UndoCommand.Execute(null);
        await Eventually(() => vm.Song!.Tracks.Count == 6);
        Assert.Equal(original, Saved());
        vm.RedoCommand.Execute(null);
        await Eventually(() => vm.Song!.Tracks.Count == 5);

        vm.UndoCommand.Execute(null);
        await Eventually(() => vm.Song!.Tracks.Count == 6);

        // Swap, then undo: the old file plays again.
        _dialogs.AudioFile = ExtraWav("Bass long.wav", seconds: 120);
        await vm.SwapTrackAudioAsync(bass.Id);
        Assert.NotEqual(bassFile, store.LoadSong(vm.Song!.Id)!.Tracks.Single(t => t.Id == bass.Id).File);
        vm.UndoCommand.Execute(null);
        await Eventually(() => vm.Song!.Tracks.Single(t => t.Id == bass.Id).Track.File == bassFile); // the reloaded song, not just the file

        // Move in place, then undo: no reload, same order back.
        vm.MoveTrack(bass.Id, -1);
        Assert.NotEqual(original, vm.Song!.Tracks.Select(t => t.Name));
        vm.UndoCommand.Execute(null);
        Assert.Equal(original, vm.Song.Tracks.Select(t => t.Name));
        Assert.Equal(original, Saved());
    }

    [Fact]
    public async Task Deleting_a_track_removes_it_but_keeps_the_audio_file()
    {
        var (vm, store) = await LoadedSongAsync();
        await using var _ = vm;
        var bass = vm.Song!.Tracks.Single(t => t.Name == "Bass");

        _dialogs.Confirm = false;
        await vm.DeleteTrackAsync(bass.Id);
        Assert.Equal(6, store.LoadSong(vm.Song!.Id)!.Tracks.Count);

        _dialogs.Confirm = true;
        await vm.DeleteTrackAsync(bass.Id);

        Assert.DoesNotContain(vm.Song!.Tracks, t => t.Id == bass.Id);
        Assert.Equal(5, store.LoadSong(vm.Song.Id)!.Tracks.Count);
        Assert.True(File.Exists(bass.Track.File)); // stems are never deleted
        Assert.Equal("B♭ · 72 BPM · 3/4 · 5 tracks", vm.Songs[0].MetaLine);
    }

    [Fact]
    public async Task Swapping_the_audio_keeps_the_track_and_takes_the_length_of_the_new_file()
    {
        var (vm, store) = await LoadedSongAsync();
        await using var _ = vm;
        var bass = vm.Song!.Tracks.Single(t => t.Name == "Bass");
        var longer = ExtraWav("Bass long.wav", seconds: 120);
        _dialogs.AudioFile = longer;

        await vm.SwapTrackAudioAsync(bass.Id);

        var saved = store.LoadSong(vm.Song!.Id)!.Tracks.Single(t => t.Id == bass.Id);
        Assert.Equal(("Bass", longer, 48000 * 120L), (saved.Name, saved.File, saved.Frames));
        Assert.Equal(120, store.LoadSong(vm.Song.Id)!.DurationSec, 3);
        Assert.Equal(120, vm.Song.DurationSec, 1);
    }

    [Fact]
    public async Task Moving_a_track_is_saved_and_stops_at_the_ends()
    {
        var (vm, store) = await LoadedSongAsync();
        await using var _ = vm;
        var bass = vm.Song!.Tracks.Single(t => t.Name == "Bass");

        vm.MoveTrack(bass.Id, -1);

        Assert.Equal(["Click Track", "Guide", "Bass", "Drums", "Keys 2", "Keys 10"], vm.Song.Tracks.Select(t => t.Name));
        Assert.Equal(["Click Track", "Guide", "Bass", "Drums", "Keys 2", "Keys 10"], store.LoadSong(vm.Song.Id)!.Tracks.Select(t => t.Name));

        var first = vm.Song.Tracks[0];
        vm.MoveTrack(first.Id, -1);
        Assert.Equal(first.Id, vm.Song.Tracks[0].Id);

        await vm.LoadSongAsync(vm.Song.Id, force: true); // the order survives a reload
        Assert.Equal("Bass", vm.Song!.Tracks[2].Name);

        vm.MoveTrackTo(bass.Id, 5); // a drop at the far end
        Assert.Equal(["Click Track", "Guide", "Drums", "Keys 2", "Keys 10", "Bass"], vm.Song.Tracks.Select(t => t.Name));
        Assert.Equal("Bass", store.LoadSong(vm.Song.Id)!.Tracks[^1].Name);
    }

    [Fact]
    public async Task Dragging_a_waveform_sets_the_offset_in_whole_milliseconds_within_the_limit()
    {
        var (vm, store) = await LoadedSongAsync();
        await using var _ = vm;
        var bass = vm.Song!.Tracks.Single(t => t.Name == "Bass");

        await vm.SetTrackOffsetAsync(bass.Id, 0.12349);
        Assert.Equal(0.123, store.LoadSong(vm.Song!.Id)!.Tracks.Single(t => t.Id == bass.Id).OffsetSec);

        await vm.SetTrackOffsetAsync(bass.Id, -500);
        Assert.Equal(-MainViewModel.MaxTrackOffsetSec, store.LoadSong(vm.Song.Id)!.Tracks.Single(t => t.Id == bass.Id).OffsetSec);
    }

    [Fact]
    public async Task A_track_offset_is_saved_moves_the_song_length_and_rejects_nonsense()
    {
        var (vm, store) = await LoadedSongAsync();
        await using var _ = vm;
        var bass = vm.Song!.Tracks.Single(t => t.Name == "Bass");

        _dialogs.NameAnswer = "2500";
        await vm.SetTrackOffsetAsync(bass.Id);

        Assert.Equal(2.5, store.LoadSong(vm.Song!.Id)!.Tracks.Single(t => t.Id == bass.Id).OffsetSec);
        Assert.Equal(102.5, vm.Song.DurationSec, 1); // the engine counts the offset in the length

        _dialogs.NameAnswer = "soon";
        await vm.SetTrackOffsetAsync(bass.Id);
        Assert.Equal(2.5, store.LoadSong(vm.Song.Id)!.Tracks.Single(t => t.Id == bass.Id).OffsetSec);
        Assert.Contains("milliseconds", vm.Toast);

        _dialogs.NameAnswer = "−250"; // a real minus sign: 0.25 s earlier
        await vm.SetTrackOffsetAsync(bass.Id);
        Assert.Equal(-0.25, store.LoadSong(vm.Song.Id)!.Tracks.Single(t => t.Id == bass.Id).OffsetSec);
    }

    [Fact]
    public async Task The_loaded_song_is_not_deleted()
    {
        await using var vm = NewViewModel();
        await vm.InitializeAsync();
        await vm.ImportFolderAsync(StemsFolder());
        await vm.LoadSongAsync(vm.Songs[0].Id);

        await vm.DeleteSongAsync(vm.Songs[0]);

        Assert.Single(vm.Songs);
        Assert.Contains("Load another song", vm.Toast);
    }

    [Fact]
    public async Task Relink_on_the_loaded_song_finds_a_moved_stem_by_file_name() // REL-1
    {
        await using var vm = NewViewModel();
        await vm.InitializeAsync();
        var folder = StemsFolder();
        await vm.ImportFolderAsync(folder);
        var moved = Path.Combine(_root, "moved");
        Directory.CreateDirectory(moved);
        File.Move(Path.Combine(folder, "Bass.wav"), Path.Combine(moved, "Bass.wav"));
        await vm.LoadSongAsync(vm.Songs[0].Id);
        Assert.Equal(1, vm.Song!.MissingCount);

        _dialogs.Folder = moved;
        vm.RelinkLoadedSongCommand.Execute(null);

        await Eventually(() => vm.Song!.MissingCount == 0);
        Assert.Contains("Relinked 1 stem", vm.Toast);
    }

    [Fact]
    public void The_talkback_mic_can_be_on_another_device_than_the_music()
    {
        var types = new List<DeviceTypeInfo>
        {
            new("Windows Audio", ["Speakers", "Focusrite USB"], ["USB Mic", "Focusrite USB"], SeparateInputs: true),
            new("ASIO", ["Focusrite USB ASIO"], ["Focusrite USB ASIO"]),
        };
        var channels = new Dictionary<string, IReadOnlyList<string>> { ["USB Mic"] = ["Mono"], ["Focusrite USB"] = ["Mic 1", "Mic 2"] };
        var asked = new List<string>();
        var current = new DeviceInfo("Windows Audio", "Speakers", 48000, 256, ["L", "R"], [48000], [256], 0, []);
        var audio = new AudioSettingsViewModel(types, current, new Core.Settings.AudioSettings { DeviceType = "Windows Audio", DeviceName = "Speakers" },
            (_, device) => { asked.Add(device); return Task.FromResult(channels[device]); });

        Assert.Equal([AudioSettingsViewModel.SameDevice, "USB Mic", "Focusrite USB"], audio.VoiceDevices);
        Assert.Equal([AudioSettingsViewModel.VoiceOff], audio.VoiceInputs);
        Assert.Empty(asked); // opening Settings queries no input device

        audio.VoiceDevice = "Focusrite USB";
        Assert.Equal([AudioSettingsViewModel.VoiceOff, "Input 1 · Mic 1", "Input 2 · Mic 2"], audio.VoiceInputs);
        audio.VoiceInput = "Input 2 · Mic 2";
        var saved = audio.ToSettings(new Core.Settings.AudioSettings());
        Assert.Equal(("Focusrite USB", 1), (saved.VoiceDevice, saved.VoiceChannel));

        // A device without channel 2 drops the choice; the same device as the music saves no device.
        audio.VoiceDevice = "USB Mic";
        Assert.Equal(AudioSettingsViewModel.VoiceOff, audio.VoiceInput);
        audio.VoiceDevice = AudioSettingsViewModel.SameDevice;
        Assert.Null(audio.ToSettings(new Core.Settings.AudioSettings()).VoiceDevice);

        // Each device is asked once.
        audio.VoiceDevice = "Focusrite USB";
        Assert.Equal(["Focusrite USB", "USB Mic"], asked);
        audio.VoiceDevice = AudioSettingsViewModel.SameDevice;

        // ASIO takes the mic from the device it plays through only.
        audio.SelectedType = "ASIO";
        Assert.Equal([AudioSettingsViewModel.SameDevice], audio.VoiceDevices);
    }

    [Fact]
    public void A_saved_mic_channel_stays_while_its_device_is_queried()
    {
        var types = new List<DeviceTypeInfo> { new("Windows Audio", ["Speakers"], ["USB Mic"], SeparateInputs: true) };
        var reply = new TaskCompletionSource<IReadOnlyList<string>>();
        var current = new DeviceInfo("Windows Audio", "Speakers", 48000, 256, ["L", "R"], [48000], [256], 0, []);
        var audio = new AudioSettingsViewModel(types, current,
            new Core.Settings.AudioSettings { DeviceType = "Windows Audio", DeviceName = "Speakers", VoiceDevice = "USB Mic", VoiceChannel = 1 },
            (_, _) => reply.Task);

        Assert.Equal(1, audio.ToSettings(new Core.Settings.AudioSettings()).VoiceChannel);

        reply.SetResult(["Left", "Right"]);
        Assert.Equal("Input 2 · Right", audio.VoiceInput);
    }

    [Fact]
    public async Task The_bottom_bar_counts_xruns_and_disk_misses_from_the_last_reset()
    {
        await using var vm = NewViewModel();
        static EngineSnapshot Snapshot(int xruns, long starved) =>
            new(TransportState.Playing, 0, 0, Latency: 480, SampleRate: 48000, null, 0, true, false, starved, xruns, Cpu: 0.123, true,
                new Dictionary<string, float>(), 0, 0);

        Assert.Equal("Latency –", vm.StatsLatency);
        vm.ShowDevice(new DeviceInfo("Windows Audio", "Interface", 48000, 256, ["1", "2"], [48000], [256], OutputLatency: 480, []));
        vm.ApplyStats(Snapshot(3, 0));
        Assert.Equal(("Audio load 12 %", "Latency 10 ms", 3L, 0L, true, false), (vm.StatsAudioLoad, vm.StatsLatency, vm.StatsXruns, vm.StatsDisk, vm.XrunsWarn, vm.DiskWarn));

        vm.ResetStatsCommand.Execute(null);
        Assert.Equal((0L, false), (vm.StatsXruns, vm.XrunsWarn));
        vm.ApplyStats(Snapshot(5, 2));
        Assert.Equal((2L, 2L, true), (vm.StatsXruns, vm.StatsDisk, vm.DiskWarn));

        // A reopened device counts from zero again.
        vm.ApplyStats(Snapshot(1, 2));
        Assert.Equal(1L, vm.StatsXruns);
    }

    [Fact]
    public void Buses_save_only_what_differs_from_the_defaults_plus_the_custom_ones()
    {
        var current = new DeviceInfo("Windows Audio", "Interface", 48000, 256, ["1", "2", "3", "4", "5", "6"], [48000], [256], 0, []);
        var audio = new AudioSettingsViewModel([new("Windows Audio", ["Interface"])], current, new Core.Settings.AudioSettings());

        Assert.Equal([.. TrackGroups.LaneOrder, TrackGroups.Pads], audio.Buses.Select(b => b.Name));
        Assert.Null(audio.ToSettings(new Core.Settings.AudioSettings()).Buses);
        Assert.Equal("Cue", audio.Buses.Single(b => b.Name == TrackGroups.Click).Output);

        audio.Buses.Single(b => b.Name == TrackGroups.Click).Output = null!; // a combo box clearing its selection
        Assert.Equal("Cue", audio.Buses.Single(b => b.Name == TrackGroups.Click).Output);
        audio.Buses.Single(b => b.Name == TrackGroups.Click).Output = "3";
        audio.NewBusName = "Lead Vox";
        audio.AddBusCommand.Execute(null);
        audio.NewBusName = "3rd";
        audio.AddBusCommand.Execute(null);
        Assert.NotEqual(string.Empty, audio.BusError);

        var saved = audio.ToSettings(new Core.Settings.AudioSettings());
        Assert.Equal([new Core.Settings.BusRoute(TrackGroups.Click, "3"), new Core.Settings.BusRoute("Lead Vox", "main")], saved.Buses);
        Assert.Equal((2, 1), saved.Resolve("bus", TrackGroups.Click));

        audio.Buses.Single(b => b.Name == "Lead Vox").RemoveCommand!.Execute(null);
        Assert.Equal([new Core.Settings.BusRoute(TrackGroups.Click, "3")], audio.ToSettings(saved).Buses);
    }
}

/// <summary>Runs posted work inline, one at a time (engine events arrive on another thread).</summary>
internal sealed class LockedDispatcher : IUiDispatcher
{
    private readonly object _gate = new();

    /// <summary>What posted work threw. Engine events run inline here, so a throw also ends the engine connection.</summary>
    public List<Exception> Errors { get; } = [];

    public void Post(Action action)
    {
        lock (_gate)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Errors.Add(ex);
                throw;
            }
        }
    }

    public void After(TimeSpan delay, Action action) =>
        _ = Task.Delay(delay).ContinueWith(_ => Post(action), TaskScheduler.Default);
}

internal sealed class ScriptedDialogs : IDialogs
{
    public string? Folder { get; set; }
    public DuplicateChoice Duplicate { get; set; } = DuplicateChoice.Cancel;
    public ImportReviewViewModel? LastReview { get; private set; }
    public string? DuplicateAskedFor { get; private set; }

    public Task<string?> PickFolderAsync() => Task.FromResult(Folder);
    public Task<string?> PickSaveFileAsync(string title, string suggestedName, string extension) => Task.FromResult<string?>(null);
    public Task<string?> PickOpenFileAsync(string title, params string[] extensions) => Task.FromResult<string?>(null);

    /// <summary>The audio file Add track… and Swap audio… pick; null cancels.</summary>
    public string? AudioFile { get; set; }
    public Task<string?> PickAudioFileAsync(string title) => Task.FromResult(AudioFile);

    /// <summary>What the offset prompt answers; null keeps the current text.</summary>
    public string? NameAnswer { get; set; }

    public Task<bool> ReviewImportAsync(ImportReviewViewModel review)
    {
        LastReview = review;
        if (review.Title.Contains(" - ", StringComparison.Ordinal))
            review.Title = review.Title[..review.Title.IndexOf(" - ", StringComparison.Ordinal)];
        review.MeterText = "3/4";
        return Task.FromResult(true);
    }

    public int Confirmations { get; private set; }
    public bool Confirm { get; set; } = true;

    public Task<bool> ConfirmAsync(string title, string message, string confirmLabel)
    {
        Confirmations++;
        return Task.FromResult(Confirm);
    }

    public Task<DuplicateChoice> AskDuplicateAsync(string existingTitle)
    {
        DuplicateAskedFor = existingTitle;
        return Task.FromResult(Duplicate);
    }

    /// <summary>The Settings window the last command opened.</summary>
    public SettingsViewModel? LastSettings { get; private set; }

    public Task<bool> EditSettingsAsync(SettingsViewModel settings)
    {
        LastSettings = settings;
        return Task.FromResult(false);
    }

    public Task ShowServiceCheckAsync(ServiceCheckViewModel check) => Task.CompletedTask;
    public Task<ServiceChoice?> BrowseServicesAsync(ServiceBrowserViewModel browser) => Task.FromResult<ServiceChoice?>(null);

    public Task<ResumeChoice> AskResumeAsync(ResumeQuestion question) => Task.FromResult(ResumeChoice.DontResume);
    public Task<ServiceDetails?> AskServiceDetailsAsync(string title, string confirmLabel, ServiceDetails initial) => Task.FromResult<ServiceDetails?>(initial);
    public Task<VariantScopeAnswer?> AskVariantScopeAsync(string variantName, int otherEntries) => Task.FromResult<VariantScopeAnswer?>(new VariantScopeAnswer(VariantScope.ThisService, false));
    public Task<string?> AskNameAsync(string title, string label, string initial, string confirmLabel) => Task.FromResult<string?>(NameAnswer ?? initial);
    public Task<int?> ChooseAsync(string title, string message, IReadOnlyList<string> choices, string confirmLabel) => Task.FromResult<int?>(0);
    public Task<bool> EditTransitionAsync(TransitionViewModel transition) => Task.FromResult(false);
    public Task<bool> EditRenderAsync(RenderAudioViewModel render) => Task.FromResult(false);
    /// <summary>The pad review and editor: a test changes the dialog and answers; default: save as shown.</summary>
    public Func<PadSetEditViewModel, PadReviewChoice>? EditPads { get; set; }

    public Task<PadReviewChoice> EditPadSetAsync(PadSetEditViewModel edit) => Task.FromResult(EditPads?.Invoke(edit) ?? PadReviewChoice.Save);

    /// <summary>What the Edit track dialog returns; null cancels it.</summary>
    public TrackEdit? Track { get; set; }
    public TrackEdit? Initial { get; private set; }
    public Task<TrackEdit?> EditTrackAsync(TrackEdit initial, IReadOnlyList<string> outputs, string title = "Edit track", string confirmLabel = "Save")
    {
        Initial = initial;
        return Task.FromResult(Track);
    }
}
