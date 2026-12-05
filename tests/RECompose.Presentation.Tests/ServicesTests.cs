// SPDX-License-Identifier: AGPL-3.0-or-later
using RECompose.Core.Controls;
using RECompose.Core.Arrangements;
using RECompose.Core.Library;
using RECompose.Core.Persistence;
using RECompose.Core.Planning;
using RECompose.Core.Sections;
using RECompose.Core.Services;
using RECompose.Core.Timing;
using RECompose.Engine;
using RECompose.Presentation.Services;
using RECompose.Presentation.ViewModels;

namespace RECompose.Presentation.Tests;

// Services in the app (SL-1…12, ARR-11, ARR-12, UI-11…16, PB-60, PB-81). These run without the engine process: the
// view model keeps working with no audio, and what reaches the engine is covered by the engine-backed tests.
public sealed class ServicesTests : IDisposable
{
    private static readonly TempoGrid A = new(72, 3, 0.02);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rec-svc-vm-" + Guid.NewGuid().ToString("N"));
    private readonly ServiceDialogs _dialogs = new();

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

    private DataStore Store => new(Path.Combine(_root, "data"));

    /// <summary>A view model whose engine can't start: everything but audio works.</summary>
    private async Task<MainViewModel> NewViewModelAsync()
    {
        var missing = Path.Combine(_root, "no-engine", EnginePaths.ExecutableFileName);
        var vm = new MainViewModel(Store, new EngineHostOptions(missing, Path.Combine(_root, "e.sock")), new EngineTools(missing), new LockedDispatcher(), _dialogs,
            new SpeechModel(Store.Root, allowDownload: false));
        await vm.InitializeAsync();
        return vm;
    }

    /// <summary>Fixture A ("Champion") in B♭ with its Demo variant, and a 4/4 song in D♭ without variants.</summary>
    private (Song Champion, Song Goodness) SaveSongs()
    {
        var sections = new (string Name, int Bar)[]
        {
            ("Intro", 1), ("Verse 1", 11), ("Chorus", 27), ("Vamp", 41), ("Verse 2", 49), ("Chorus", 65),
            ("Interlude", 79), ("Bridge", 87), ("Chorus", 103), ("Ending", 117),
        }.Select(s => Section.Create(s.Name, A.BarToTime(s.Bar), SectionOrigin.Guide)).ToList();
        var infos = SectionList.Describe(sections, A, 310.02);
        var demo = new Arrangement
        {
            Id = "demo",
            Name = "Demo",
            Entries =
            [
                ArrangementEntry.ForSection(infos.Single(i => i.Label == "Intro").Id),
                ArrangementEntry.ForSection(infos.Single(i => i.Label == "Chorus 1").Id) with { Repeat = new RepeatSpec { Count = 2 } },
            ],
        };
        Track T(string id, TrackRole role, string group) => new() { Id = id, Name = id, File = Path.Combine(_root, id + ".wav"), Role = role, Group = group };
        var champion = new Song
        {
            Id = "champion",
            Title = "Champion",
            Source = new SongSource { Path = _root },
            OriginalKey = "Bb",
            Bpm = 72,
            BeatsPerBar = 3,
            FirstDownbeatSec = 0.02,
            DurationSec = 310.02,
            Sections = sections,
            Arrangements = [demo],
            DefaultArrangementId = "demo",
            Tracks = [T("click", TrackRole.Click, TrackGroups.Click), T("drums", TrackRole.Music, TrackGroups.Drums), T("keys", TrackRole.Music, TrackGroups.Keys)],
            MixPresets = [new MixPreset { Id = "default", Name = "Default" }],
            DefaultMixPresetId = "default",
        };
        var g = new TempoGrid(68, 4, 0);
        var goodness = new Song
        {
            Id = "goodness",
            Title = "Goodness",
            Source = new SongSource { Path = _root },
            OriginalKey = "Db",
            Bpm = 68,
            BeatsPerBar = 4,
            DurationSec = 200,
            Sections = [Section.Create("Verse 1", 0, SectionOrigin.Guide), Section.Create("Chorus", g.BarToTime(17), SectionOrigin.Guide)],
            Tracks = [T("click", TrackRole.Click, TrackGroups.Click), T("bass", TrackRole.Music, TrackGroups.Bass)],
        };

        var store = Store;
        store.SaveSong(champion);
        store.SaveSong(goodness);
        store.SaveLibrary(new LibraryIndex { Songs = [SongSummary.From(champion), SongSummary.From(goodness)] });
        return (champion, goodness);
    }

    private async Task<MainViewModel> SundayAsync()
    {
        SaveSongs();
        var vm = await NewViewModelAsync();
        _dialogs.Details = new ServiceDetails("Sunday 26 Oct", new DateTime(2026, 10, 26, 9, 0, 0));
        await vm.NewServiceAsync();
        vm.AddSongToService("champion");
        vm.AddSongToService("goodness");
        return vm;
    }

    // ---- The service block (SL-1, SL-3, UI-11, UI-12, UI-80) ----------------------------------------------

    [Fact]
    public async Task UI80_without_a_service_the_sidebar_offers_to_create_one()
    {
        SaveSongs();
        var vm = await NewViewModelAsync();
        Assert.True(vm.Setlist.HasNoService);

        _dialogs.Details = new ServiceDetails("Sunday 26 Oct", new DateTime(2026, 10, 26, 9, 0, 0));
        await vm.NewServiceAsync();
        Assert.True(vm.Setlist.HasService);
        Assert.True(vm.Setlist.IsEmpty); // "Add songs from the library (drag them here)"
        Assert.Equal("Sunday 26 Oct · 9:00", vm.Setlist.Title);
        Assert.Equal("No songs", vm.Setlist.Summary);
        Assert.Single(vm.Setlist.Services);
        Assert.Single(Store.LoadServices());
    }

    [Fact]
    public async Task SL3_rows_show_title_key_variant_and_the_transition_chip()
    {
        var vm = await SundayAsync();
        vm.AddSongToService("champion"); // the same song twice: independent entries (SL-4)

        Assert.Equal(["Champion", "Goodness", "Champion"], vm.Setlist.Rows.Select(r => r.Title));
        Assert.Equal(["B♭", "D♭", "B♭"], vm.Setlist.Rows.Select(r => r.KeyText));
        Assert.Equal(["Demo", "As written", "Demo"], vm.Setlist.Rows.Select(r => r.VariantText));
        Assert.Equal([true, true, false], vm.Setlist.Rows.Select(r => r.HasChip));
        Assert.Equal("Stop", vm.Setlist.Rows[0].ChipText);
        Assert.Equal("38 bars · 1:40", vm.Setlist.Rows[0].LengthText);
        Assert.StartsWith("3 songs · ", vm.Setlist.Summary);
        Assert.NotEqual(vm.Setlist.Rows[0].Id, vm.Setlist.Rows[2].Id);
    }

    [Fact]
    public async Task UI16_a_selected_entry_is_edited_and_loading_it_plays_it()
    {
        var vm = await SundayAsync();
        var first = vm.Setlist.Rows[0];
        vm.Setlist.Selected = first;

        Assert.Equal("Editing: Champion · service entry 1", vm.Setlist.EditingText);
        Assert.True(vm.Setlist.IsSelectionNotLoaded);
        Assert.Null(vm.Song);

        await vm.LoadEntryAsync(first.Id);
        Assert.NotNull(vm.Song);
        Assert.Equal(first.Id, vm.LoadedEntry!.Id);
        Assert.True(vm.Setlist.IsSelectionLoaded);
        Assert.True(vm.Setlist.Rows[0].IsLoaded);
        Assert.DoesNotContain(vm.Songs, s => s.IsLoaded); // the library marks only a song loaded from the library
        Assert.Equal("B♭ · 72 BPM · 3/4 · Demo", vm.Song!.HeaderLine);
        Assert.Equal("Editing: Champion · service entry 1", vm.Entry.EditingText);

        // Selecting another entry leaves the loaded one playing.
        vm.Setlist.Selected = vm.Setlist.Rows[1];
        Assert.True(vm.Setlist.IsSelectionNotLoaded);
        Assert.Equal(first.Id, vm.LoadedEntry!.Id);
    }

    // ---- Key and tempo (PB-60…62, UI-13) ---------------------------------------------------------------------

    [Fact]
    public async Task PB60_key_and_tempo_change_the_entry_the_header_and_the_plan()
    {
        var vm = await SundayAsync();
        var entryId = vm.Setlist.Rows[0].Id;
        await vm.LoadEntryAsync(entryId);

        vm.KeyDownCommand.Execute(null);
        Assert.Equal(-1, vm.LoadedEntry!.KeyOffset);
        Assert.Equal("A (−1)", vm.EntryKeyText);
        Assert.Equal("A (−1) · 72 BPM · 3/4 · Demo", vm.Song!.HeaderLine);
        Assert.Equal("A", vm.Setlist.Rows[0].KeyText);
        Assert.All(vm.Song.Plan.Segments(), s => Assert.Equal(-1, s.Key));
        Assert.Equal(-1, Store.LoadService(vm.CurrentService!.Id)!.Entry(entryId)!.KeyOffset); // saved at once
        Assert.NotNull(vm.LiveKeyBadge);

        vm.SetTempo(entryId, 95);
        Assert.Equal("95%", vm.EntryTempoText);
        Assert.Equal("0:00 / −1:45", vm.TimeText); // 100 s of plan at 95 %
        Assert.Equal("bar 1.1 / 38", vm.SongBarText);

        vm.UndoCommand.Execute(null);
        Assert.Equal(100, vm.LoadedEntry!.TempoPercent);
        vm.UndoCommand.Execute(null);
        Assert.Equal(0, vm.LoadedEntry!.KeyOffset);
        Assert.Null(vm.LiveKeyBadge);

        // PB-62: beyond ±5 the key shows the warning.
        vm.SetKeyOffset(entryId, 6);
        Assert.True(vm.EntryKeyWarning);
        vm.SetKeyOffset(entryId, 20);
        Assert.Equal(12, vm.LoadedEntry!.KeyOffset);
    }

    [Fact]
    public async Task A_key_typed_in_Perform_changes_the_loaded_entry_not_the_selected_one()
    {
        var vm = await SundayAsync();
        var (first, second) = (vm.Setlist.Rows[0].Id, vm.Setlist.Rows[1].Id);
        await vm.LoadEntryAsync(first);
        vm.SelectEntry(second);
        vm.IsPerform = true;
        vm.TypeKey("+2");
        vm.TypeTempo("95");
        vm.StepKey(1); // Ctrl+Up
        var service = vm.CurrentService!;
        Assert.Equal((3, 95), (service.Entry(first)!.KeyOffset, service.Entry(first)!.TempoPercent));
        Assert.Equal((0, 100), (service.Entry(second)!.KeyOffset, service.Entry(second)!.TempoPercent));

        // The header shows the loaded entry in Prepare too.
        vm.IsPerform = false;
        vm.TypeKey("0", vm.LoadedEntry!.Id);
        Assert.Equal(0, vm.CurrentService!.Entry(first)!.KeyOffset);
    }

    [Theory]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    public async Task A_number_that_cannot_be_saved_is_refused_when_typed(string typed)
    {
        var vm = await SundayAsync();
        await vm.LoadSongAsync("champion");
        var song = vm.Song!.Model;

        vm.Song.BpmText = typed;
        vm.ApplySongEditsCommand.Execute(null);
        vm.Song.BpmText = "72";
        vm.Song.DownbeatText = typed;
        vm.ApplySongEditsCommand.Execute(null);
        var row = vm.Sections.Rows[1];
        row.StartText = typed;
        row.CommitStart();
        vm.Flush();

        Assert.Equal((song.Bpm, song.FirstDownbeatSec, song.Sections[1].StartSec), (vm.Song.Model.Bpm, vm.Song.Model.FirstDownbeatSec, vm.Song.Model.Sections[1].StartSec));
    }

    [Fact]
    public async Task Undo_takes_back_one_step_and_keeps_what_was_saved_since()
    {
        var vm = await SundayAsync();
        await vm.LoadSongAsync("champion");
        vm.SectionNotes = true;
        vm.UpdateSong("champion", s => s with { Notes = "saved in the background" }); // not an undo step

        // The SONG tab is a step of its own.
        vm.Song!.TitleText = "Renamed";
        vm.ApplySongEditsCommand.Execute(null);
        vm.UndoCommand.Execute(null);
        Assert.Equal(("Champion", "Champion", true), (vm.Song.Title, vm.Song.TitleText, vm.SectionNotes));
        vm.RedoCommand.Execute(null);
        Assert.Equal("Renamed", Store.LoadSong("champion")!.Title);

        vm.UndoCommand.Execute(null);
        vm.UndoCommand.Execute(null); // the section notes
        var song = Store.LoadSong("champion")!;
        Assert.Equal(("Champion", false, "saved in the background"), (song.Title, song.Automation.SectionNotes, song.Notes));
    }

    [Fact]
    public async Task A_fader_moved_just_before_another_song_loads_is_saved()
    {
        var vm = await SundayAsync();
        await vm.LoadSongAsync("champion");
        vm.Song!.Tracks.Single(t => t.Id == "drums").GainDb = -12;
        await vm.LoadSongAsync("goodness");
        Assert.Equal(-12, Store.LoadSong("champion")!.DefaultMix.For("drums").GainDb);
    }

    [Fact]
    public async Task Restoring_an_earlier_version_brings_back_its_faders_and_its_stems()
    {
        var vm = await SundayAsync();
        await vm.LoadSongAsync("champion");
        vm.Song!.Tracks.Single(t => t.Id == "drums").GainDb = -6;
        vm.Flush(); // keeps the version before: three stems, faders at 0 dB
        await vm.DeleteTrackAsync("keys");
        _dialogs.Choice = 0;

        await vm.RestoreSongVersionAsync();

        Assert.Equal(["click", "drums", "keys"], vm.Song.Tracks.Select(t => t.Id).Order());
        Assert.Equal(0, vm.Song.Tracks.Single(t => t.Id == "drums").GainDb);
        vm.Flush();
        Assert.Equal(0, Store.LoadSong("champion")!.DefaultMix.For("drums").GainDb);
    }

    [Fact]
    public async Task The_service_list_follows_an_edit_of_a_song_in_it()
    {
        var vm = await SundayAsync();
        await vm.LoadSongAsync("champion");
        var length = vm.Setlist.Rows[0].LengthText;

        vm.Song!.TitleText = "Renamed";
        vm.Song.KeyText = "D";
        vm.Song.BpmText = "90";
        vm.ApplySongEditsCommand.Execute(null);

        Assert.Equal(("Renamed", "D"), (vm.Setlist.Rows[0].Title, vm.Setlist.Rows[0].KeyText));
        Assert.NotEqual(length, vm.Setlist.Rows[0].LengthText);
        vm.UndoCommand.Execute(null);
        Assert.Equal("Champion", vm.Setlist.Rows[0].Title);
    }

    [Fact]
    public async Task SL36_a_generated_count_in_starts_the_plan_with_click_bars()
    {
        var vm = await SundayAsync();
        var entryId = vm.Setlist.Rows[1].Id;
        await vm.LoadEntryAsync(entryId);
        vm.Setlist.Selected = vm.Setlist.Rows[1];

        vm.Setlist.CountIn = CountInChoice.All.Single(c => c.Mode == CountInMode.Generated && c.Bars == 2);
        Assert.Equal(PlanItemKind.CountIn, vm.Song!.Plan.Items[0].Kind);
        Assert.Equal("COUNT-IN", vm.NowLabel);
        Assert.Equal("beat −8", vm.NowDetail);
        Assert.Equal(CountInMode.Generated, Store.LoadService(vm.CurrentService!.Id)!.Entry(entryId)!.CountIn.Mode);
    }

    // ---- The arrangement of an entry (ARR-12, AT-15, ARR-11) ---------------------------------------------------

    [Fact]
    public async Task AT15_editing_the_variant_for_this_service_only_makes_a_custom_arrangement()
    {
        var vm = await SundayAsync();
        var entryId = vm.Setlist.Rows[0].Id;
        await vm.LoadEntryAsync(entryId);
        vm.Entry.SelectById(vm.Entry.Rows[1].Id); // Chorus 1 ×2

        _dialogs.Scope = new VariantScopeAnswer(VariantScope.ThisService, Remember: false);
        vm.Entry.RepeatCount = 3;
        await Eventually(() => vm.Song!.IsCustom);

        Assert.Equal(1, _dialogs.ScopeQuestions);
        Assert.Equal("Custom for this service", vm.Setlist.Rows[0].VariantText);
        Assert.Equal(3, vm.Song!.Custom!.Entries[1].Repeat.Count);
        Assert.Equal(2, Store.LoadSong("champion")!.Arrangements[0].Entries[1].Repeat.Count); // the song's variant is unchanged
        Assert.Contains(vm.Entry.Variants, v => v.IsCustom);
        Assert.True(vm.Entry.SelectedVariant!.IsCustom);

        // Further edits stay in the custom arrangement and don't ask again.
        vm.Entry.SelectById(vm.Entry.Rows[0].Id);
        vm.Entry.FadeInBars = 1;
        Assert.Equal(1, _dialogs.ScopeQuestions);
        Assert.Equal(1, vm.Song.Custom!.Entries[0].FadeInBars);

        // Revert to "Demo" brings the variant back.
        vm.Setlist.Selected = vm.Setlist.Rows[0];
        Assert.Equal("Revert to “Demo”", vm.Setlist.RevertText);
        vm.Setlist.RevertCommand.Execute(null);
        Assert.False(vm.Song.IsCustom);
        Assert.Equal("Demo", vm.Setlist.Rows[0].VariantText);
    }

    [Fact]
    public async Task ARR12_editing_for_all_services_changes_the_variant_and_can_be_remembered()
    {
        var vm = await SundayAsync();
        vm.AddSongToService("champion");
        await vm.LoadEntryAsync(vm.Setlist.Rows[0].Id);
        vm.Entry.SelectById(vm.Entry.Rows[1].Id);

        _dialogs.Scope = new VariantScopeAnswer(VariantScope.AllServices, Remember: true);
        vm.Entry.RepeatCount = 4;
        await Eventually(() => Store.LoadSong("champion")!.Arrangements[0].Entries[1].Repeat.Count == 4);

        Assert.Equal(1, _dialogs.OtherEntriesAsked); // the other Champion entry plays Demo too
        Assert.False(vm.Song!.IsCustom);
        Assert.Equal("Demo", vm.Setlist.Rows[2].VariantText);

        // Remembered: no question in a new session either.
        var again = await NewViewModelAsync();
        await again.LoadEntryAsync(again.Setlist.Rows[0].Id);
        again.Entry.SelectById(again.Entry.Rows[1].Id);
        again.Entry.RepeatCount = 2;
        await Eventually(() => Store.LoadSong("champion")!.Arrangements[0].Entries[1].Repeat.Count == 2);
        Assert.Equal(1, _dialogs.ScopeQuestions);
    }

    [Fact]
    public async Task Editing_an_entry_that_plays_as_written_makes_a_custom_arrangement_not_a_variant()
    {
        var vm = await SundayAsync();
        await vm.LoadEntryAsync(vm.Setlist.Rows[1].Id); // Goodness, as written
        vm.Entry.AddClickCommand.Execute(null);

        await Eventually(() => vm.Song!.IsCustom);
        Assert.Empty(Store.LoadSong("goodness")!.Arrangements);
        Assert.Equal(EntryKind.Click, vm.Song!.Custom!.Entries[^1].Kind);
        Assert.Equal(0, _dialogs.ScopeQuestions);

        // Save as variant: the song gets it and the entry plays it.
        vm.Setlist.Selected = vm.Setlist.Rows[1];
        _dialogs.Name = "With click";
        await vm.SaveEntryAsVariantAsync(vm.Setlist.Rows[1].Id);
        Assert.Equal(["With click"], Store.LoadSong("goodness")!.Arrangements.Select(a => a.Name));
        Assert.Equal("With click", vm.Setlist.Rows[1].VariantText);
        Assert.False(vm.Song.IsCustom);
    }

    [Fact]
    public async Task ARR11_deleting_a_variant_that_entries_play_asks_for_a_replacement()
    {
        var vm = await SundayAsync();
        await vm.LoadEntryAsync(vm.Setlist.Rows[0].Id);

        _dialogs.Choice = 0; // As written
        vm.Entry.DeleteVariantCommand.Execute(null);
        await Eventually(() => Store.LoadSong("champion")!.Arrangements.Count == 0);

        Assert.Equal("1 service entry plays Demo. What should they play instead?", _dialogs.ChooseMessage);
        Assert.Equal("As written", vm.Setlist.Rows[0].VariantText);
        Assert.Equal(ArrangementChoiceType.AsWritten, Store.LoadServices()[0].Entries[0].Arrangement.Type);

        vm.UndoCommand.Execute(null);
        Assert.Equal("Demo", vm.Setlist.Rows[0].VariantText);
        Assert.Single(Store.LoadSong("champion")!.Arrangements);
    }

    // ---- Services (SL-2, SL-4, SL-6, SL-21) ------------------------------------------------------------------

    [Fact]
    public async Task AT33_duplicate_service_copies_the_entries()
    {
        var vm = await SundayAsync();
        var entryId = vm.Setlist.Rows[0].Id;
        vm.SetKeyOffset(entryId, -1);
        vm.SetTransition(entryId, new Transition { Type = TransitionType.Pad, PadKey = "Db", ClickBpm = 72 });

        // Both dates are past, so the order (SL-1: past services, most recent first) does not change with the day the test runs.
        _dialogs.Details = new ServiceDetails("Sunday 19 Oct", new DateTime(2026, 10, 19, 9, 0, 0));
        await vm.DuplicateServiceAsync();

        Assert.Equal(2, vm.AllServices.Count);
        Assert.Equal("Sunday 19 Oct · 9:00", vm.Setlist.Title);
        Assert.Equal(["A", "D♭"], vm.Setlist.Rows.Select(r => r.KeyText));
        Assert.Equal("Pad in D♭ · click 72", vm.Setlist.Rows[0].ChipText);
        Assert.NotEqual(entryId, vm.Setlist.Rows[0].Id);
        Assert.Equal(["Sunday 26 Oct · 9:00", "Sunday 19 Oct · 9:00"], vm.Setlist.Services.Select(s => s.Title));

        vm.UndoCommand.Execute(null);
        Assert.Single(vm.AllServices);
        Assert.Single(Store.LoadServices());
    }

    [Fact]
    public async Task The_service_picker_filters_by_name_and_chooses_a_service()
    {
        var vm = await SundayAsync();
        _dialogs.Details = new ServiceDetails("Christmas Eve", new DateTime(2026, 12, 24, 19, 0, 0));
        await vm.DuplicateServiceAsync();
        var sunday = vm.Setlist.Services.Single(s => s.Title.StartsWith("Sunday", StringComparison.Ordinal));
        Assert.Equal(2, vm.Setlist.PickerRows.Count);

        vm.Setlist.ServiceFilter = " christ";
        Assert.Equal(["Christmas Eve · 19:00"], vm.Setlist.PickerRows.Select(r => r.Choice.Title));
        Assert.NotNull(vm.Setlist.PickerRows[0].Heading);

        vm.Setlist.ServiceFilter = string.Empty;
        vm.Setlist.ChooseServiceCommand.Execute(sunday);
        Assert.Equal(sunday.Id, vm.Setlist.CurrentChoice?.Id);
    }

    [Fact]
    public async Task Old_services_leave_the_picker_for_all_services_but_a_search_still_finds_them()
    {
        var vm = await SundayAsync();
        // Long past, so the groups don't change with the day the test runs.
        for (var month = 1; month <= ServiceText.RecentCount + 2; month++)
        {
            _dialogs.Details = new ServiceDetails($"Old {month}", new DateTime(2020, month, 5, 9, 0, 0));
            await vm.DuplicateServiceAsync();
        }

        Assert.DoesNotContain(vm.Setlist.PickerRows, r => r.Choice.Title.StartsWith("Old 1 ", StringComparison.Ordinal));
        Assert.Equal("8 services", vm.Setlist.PickerSummary);

        vm.Setlist.ServiceFilter = "old 1";
        Assert.Equal(["Old 1 · 9:00"], vm.Setlist.PickerRows.Select(r => r.Choice.Title));
        vm.Setlist.ServiceFilter = string.Empty;

        ServiceBrowserViewModel? seen = null;
        _dialogs.Browse = b =>
        {
            seen = b;
            return b.Rows.Single(r => r.Choice.Title == "Old 1 · 9:00").Choice;
        };
        await vm.BrowseServicesAsync();

        Assert.Equal(8, seen!.Rows.Count);
        Assert.Contains(seen.Rows, r => r.Heading == "January 2020");
        Assert.Equal("Old 1 · 9:00", vm.Setlist.Title);
    }

    [Fact]
    public async Task REL45_restore_earlier_version_brings_the_entries_back()
    {
        var vm = await SundayAsync();
        var before = vm.Setlist.Rows.Select(r => r.Title).ToList();
        Directory.Delete(Path.Combine(_root, "data", "versions"), true); // the setup's own edits were versions too (one per five minutes)
        vm.RemoveEntry(vm.Setlist.Rows[0].Id); // the first change of the session keeps the service as it was
        Assert.Single(vm.Setlist.Rows);

        _dialogs.Choice = 0;
        await vm.RestoreServiceVersionAsync();
        Assert.Equal(before, vm.Setlist.Rows.Select(r => r.Title));
        Assert.Contains("version", _dialogs.ChooseMessage);

        vm.UndoCommand.Execute(null); // one undo step
        Assert.Single(vm.Setlist.Rows);
    }

    [Fact]
    public async Task REL3_run_check_in_perform_shows_the_quick_check_and_does_not_store_it()
    {
        var vm = await NewViewModelAsync();
        vm.QuickCheckCommand.Execute(null);
        Assert.Equal("Load a service to check it.", vm.Toast);

        vm = await SundayAsync();
        vm.QuickCheckCommand.Execute(null);
        Assert.Matches("^(✓ Ready|⚠ Ready with warnings|✗ Not ready)", vm.Toast);
        Assert.Equal("Not checked", vm.CheckBadgeText); // only the full check is kept on the service (REL-2)
    }

    [Fact]
    public async Task AUTO50_the_log_tab_keeps_the_newest_lines_up_to_its_limit()
    {
        var vm = await NewViewModelAsync();
        for (var i = 0; i < 5100; i++)
            AppLog.Write("Services", $"Log limit test {i}");

        await Eventually(() => vm.ShownLog.Any(e => e.Text == "Services: Log limit test 5099"));
        Assert.Equal(5000, vm.ShownLog.Count);
        Assert.DoesNotContain(vm.ShownLog, e => e.Text == "Services: Log limit test 0");
    }

    [Fact]
    public async Task REL45_export_and_import_bring_the_service_back_as_a_new_one()
    {
        var vm = await SundayAsync();
        vm.SetKeyOffset(vm.Setlist.Rows[0].Id, 2);
        var file = Path.Combine(_root, "sunday" + ServiceExchange.Extension);
        _dialogs.SavePath = file;
        _dialogs.Choice = 0; // service and songs only
        await vm.ExportServiceAsync();
        Assert.StartsWith("With the audio, another computer gets the exact same service.", _dialogs.ChooseMessage, StringComparison.Ordinal);
        Assert.True(File.Exists(file));

        var originalId = Assert.Single(vm.AllServices).Id;
        _dialogs.OpenPath = file;
        await vm.ImportServiceAsync();
        Assert.Equal(2, vm.AllServices.Count);
        var imported = vm.AllServices.Single(s => s.Id != originalId);
        Assert.Equal(2, imported.Entries[0].KeyOffset);
        Assert.Equal(["champion", "goodness"], imported.Entries.Select(e => e.SongId));
    }

    [Fact]
    public async Task Importing_a_song_that_changed_since_asks_and_using_the_files_copy_can_be_undone()
    {
        var vm = await SundayAsync();
        var file = Path.Combine(_root, "sunday" + ServiceExchange.Extension);
        _dialogs.SavePath = file;
        _dialogs.Choice = 0;
        await vm.ExportServiceAsync();

        // Champion changes here after the export: its section notes go on.
        await vm.LoadSongAsync("champion");
        vm.SectionNotes = true;

        _dialogs.OpenPath = file;
        _dialogs.Choice = 1; // use the file's
        await vm.ImportServiceAsync();

        Assert.Equal("Champion is in your library with the same audio, but the file's copy has other cues. Which should the service use?", _dialogs.ChooseMessage);
        Assert.False(vm.SectionNotes);
        Assert.Equal(["Sunday 26 Oct", "Sunday 26 Oct (2)"], vm.AllServices.Select(s => s.Name).Order());

        vm.UndoCommand.Execute(null); // the import of the service
        vm.UndoCommand.Execute(null); // the replaced song
        Assert.True(vm.SectionNotes);
    }

    [Fact]
    public async Task SL4_reorder_keeps_transitions_and_SL6_the_playing_entry_stays()
    {
        var vm = await SundayAsync();
        var champion = vm.Setlist.Rows[0].Id;
        vm.SetTransition(champion, new Transition { Type = TransitionType.Segue });
        vm.MoveServiceEntry(champion, 1);

        Assert.Equal(["Goodness", "Champion"], vm.Setlist.Rows.Select(r => r.Title));
        Assert.Equal("Segue", vm.CurrentService!.Entry(champion)!.TransitionAfter.Type.ToString());
        Assert.Equal("Stop", vm.Setlist.Rows[0].ChipText);

        await vm.LoadEntryAsync(champion);
        vm.RemoveEntry(champion); // stopped: allowed, the song stays loaded as a library song
        Assert.Single(vm.Setlist.Rows);
        Assert.NotNull(vm.Song);
        Assert.Null(vm.LoadedEntry);
        vm.UndoCommand.Execute(null);
        Assert.Equal(2, vm.Setlist.Rows.Count);
    }

    [Fact]
    public async Task SL21_the_transition_popover_saves_its_choice()
    {
        var vm = await SundayAsync();
        var entryId = vm.Setlist.Rows[0].Id;
        _dialogs.EditTransition = t =>
        {
            Assert.Equal("After Champion", t.AfterText);
            Assert.Equal("Into Goodness", t.IntoText);
            Assert.Equal("Next song's key (D♭)", t.PadKey.Name);
            t.Type = TransitionTypeChoice.All.Single(c => c.Type == TransitionType.Pad);
            Assert.Equal("At the end, the pad fades in with the click. Press Play and the next song starts, and the pad fades out.", t.Explanation);
            return true;
        };

        await vm.EditTransitionAsync(entryId);
        Assert.Equal("Pad in D♭ · click 68", vm.Setlist.Rows[0].ChipText); // AT-30's defaults: the next song's key and BPM
        Assert.EndsWith("+", vm.Setlist.Summary); // a pad waits for Play
    }

    [Fact]
    public async Task The_service_and_the_loaded_entry_come_back_after_a_restart()
    {
        var vm = await SundayAsync();
        var entryId = vm.Setlist.Rows[1].Id;
        await vm.LoadEntryAsync(entryId);
        vm.SetKeyOffset(entryId, 2);
        await vm.DisposeAsync();

        // Without an engine the song isn't loaded at start-up (as in M1); the service and the entry are selected again,
        // and the entry-backed reload is covered by the engine tests.
        var again = await NewViewModelAsync();
        Assert.Equal("Sunday 26 Oct · 9:00", again.Setlist.Title);
        Assert.Equal(entryId, again.Setlist.Selected?.Id);
        Assert.Equal("E♭ (+2)", again.Setlist.KeyText);
        Assert.Equal(entryId, Store.LoadSettings().LastEntryId);
    }

    [Fact]
    public async Task The_window_comes_back_maximised_and_in_its_place_after_a_restart()
    {
        var vm = await SundayAsync();
        Assert.False(vm.WindowMaximized);
        Assert.Null(vm.WindowBounds);
        vm.SaveWindow(new Core.Settings.WindowBounds(120, 80, 1500, 950), maximized: true);
        await vm.DisposeAsync();

        var again = await NewViewModelAsync();
        Assert.True(again.WindowMaximized);
        Assert.Equal(new Core.Settings.WindowBounds(120, 80, 1500, 950), again.WindowBounds);
        again.SaveWindow(new Core.Settings.WindowBounds(0, 0, 1300, 800), maximized: false);
        Assert.False(Store.LoadSettings().WindowMaximized);
        Assert.Equal(1300, Store.LoadSettings().Window!.Width);
    }

    // ---- Mix presets (PB-81, DM-13) -------------------------------------------------------------------------

    [Fact]
    public async Task PB81_each_entry_uses_its_own_mix_preset()
    {
        var vm = await SundayAsync();
        vm.AddSongToService("champion");
        await vm.LoadEntryAsync(vm.Setlist.Rows[0].Id);

        _dialogs.Name = "Rehearsal – band live";
        vm.SaveMixAsNewCommand.Execute(null);
        await Eventually(() => vm.CurrentMixPreset?.Name == "Rehearsal – band live");
        vm.Song!.Tracks.Single(t => t.Id == "keys").Mute = true;
        vm.Flush();

        var song = Store.LoadSong("champion")!;
        var rehearsal = song.MixPresets.Single(p => p.Name == "Rehearsal – band live");
        Assert.True(rehearsal.For("keys").Mute);
        Assert.False(song.MixPresets.Single(p => p.Id == "default").For("keys").Mute);

        // The other Champion entry keeps the default.
        await vm.LoadEntryAsync(vm.Setlist.Rows[2].Id);
        Assert.Equal("Default", vm.CurrentMixPreset!.Name);
        Assert.False(vm.Song!.Tracks.Single(t => t.Id == "keys").Mute);

        // Click and guide don't follow the key; music does (DM-12).
        Assert.False(vm.Song.Tracks.Single(t => t.Id == "click").Transposes);
        Assert.True(vm.Song.Tracks.Single(t => t.Id == "keys").Transposes);
    }

    private static async Task Eventually(Func<bool> condition, int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                Assert.Fail("The condition was not met in time.");
            await Task.Delay(20);
        }
    }
}

/// <summary>Dialogs with scripted answers for the services tests.</summary>
internal sealed class ServiceDialogs : IDialogs
{
    public ServiceDetails? Details { get; set; }
    public VariantScopeAnswer? Scope { get; set; }
    public int ScopeQuestions { get; private set; }
    public int OtherEntriesAsked { get; private set; }
    public string? Name { get; set; }
    public int? Choice { get; set; }
    public string? ChooseMessage { get; private set; }
    public Func<TransitionViewModel, bool>? EditTransition { get; set; }

    public string? SavePath { get; set; }
    public string? OpenPath { get; set; }

    public Task<string?> PickFolderAsync() => Task.FromResult<string?>(null);
    public Task<string?> PickSaveFileAsync(string title, string suggestedName, string extension) => Task.FromResult(SavePath);
    public Task<string?> PickOpenFileAsync(string title, params string[] extensions) => Task.FromResult(OpenPath);
    public Task<bool> ReviewImportAsync(ImportReviewViewModel review) => Task.FromResult(false);
    public Task<DuplicateChoice> AskDuplicateAsync(string existingTitle) => Task.FromResult(DuplicateChoice.Cancel);
    public Task<bool> ConfirmAsync(string title, string message, string confirmLabel) => Task.FromResult(true);
    public Task<bool> EditSettingsAsync(SettingsViewModel settings) => Task.FromResult(false);


    public Task ShowServiceCheckAsync(ServiceCheckViewModel check) => Task.CompletedTask;

    /// <summary>All services…: answers with the row this picks from the browser, or null for Cancel.</summary>
    public Func<ServiceBrowserViewModel, ServiceChoice?>? Browse { get; set; }

    public Task<ServiceChoice?> BrowseServicesAsync(ServiceBrowserViewModel browser) => Task.FromResult(Browse?.Invoke(browser));

    public ResumeChoice ResumeAnswer { get; set; } = ResumeChoice.DontResume;
    public ResumeQuestion? ResumeAsked { get; private set; }

    public Task<ResumeChoice> AskResumeAsync(ResumeQuestion question)
    {
        ResumeAsked = question;
        return Task.FromResult(ResumeAnswer);
    }
    public Task<ServiceDetails?> AskServiceDetailsAsync(string title, string confirmLabel, ServiceDetails initial) => Task.FromResult(Details);

    public Task<VariantScopeAnswer?> AskVariantScopeAsync(string variantName, int otherEntries)
    {
        ScopeQuestions++;
        OtherEntriesAsked = otherEntries;
        return Task.FromResult(Scope);
    }

    public Task<string?> AskNameAsync(string title, string label, string initial, string confirmLabel) => Task.FromResult(Name);

    public Task<int?> ChooseAsync(string title, string message, IReadOnlyList<string> choices, string confirmLabel)
    {
        ChooseMessage = message;
        return Task.FromResult(Choice);
    }

    public Task<bool> EditTransitionAsync(TransitionViewModel transition) => Task.FromResult(EditTransition?.Invoke(transition) ?? false);
    public Task<bool> EditRenderAsync(RenderAudioViewModel render) => Task.FromResult(false);

    /// <summary>The pad review and editor: answers with this (default: save as shown), after letting a test change the dialog.</summary>
    public Func<PadSetEditViewModel, PadReviewChoice>? EditPads { get; set; }
    public List<PadSetEditViewModel> PadEdits { get; } = [];

    public Task<PadReviewChoice> EditPadSetAsync(PadSetEditViewModel edit)
    {
        PadEdits.Add(edit);
        return Task.FromResult(EditPads?.Invoke(edit) ?? PadReviewChoice.Save);
    }
    public Task<string?> PickAudioFileAsync(string title) => Task.FromResult<string?>(null);
    public Task<TrackEdit?> EditTrackAsync(TrackEdit initial, IReadOnlyList<string> outputs, string title = "Edit track", string confirmLabel = "Save") => Task.FromResult<TrackEdit?>(null);
}

// SL-47, AT-34 in the app: a pad folder imports as a pad set under Library › Pads, not as a song.
public sealed class PadImportTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rec-pads-vm-" + Guid.NewGuid().ToString("N"));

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
    public async Task AT34_a_folder_of_twelve_key_named_pads_is_a_pad_set_not_a_song()
    {
        var folder = Path.Combine(_root, "OB Pads");
        Directory.CreateDirectory(folder);
        foreach (var key in new[] { "C", "Db", "D", "Eb", "E", "F", "F#", "G", "Ab", "A", "Bb", "B" })
            File.WriteAllBytes(Path.Combine(folder, $"OB Pad {key}.wav"), [0]);

        var store = new DataStore(Path.Combine(_root, "data"));
        var missing = Path.Combine(_root, "no-engine", EnginePaths.ExecutableFileName);
        await using var vm = new MainViewModel(store, new EngineHostOptions(missing, Path.Combine(_root, "e.sock")), new EngineTools(missing), new LockedDispatcher(),
            new ServiceDialogs(), new SpeechModel(store.Root, allowDownload: false));
        await vm.InitializeAsync();
        Assert.True(vm.PadsEmpty);

        await vm.ImportFolderAsync(folder);
        Assert.Empty(vm.Songs);
        Assert.Equal(["OB Pad"], vm.PadSets.Select(p => p.Name));
        Assert.Equal("12 keys", vm.PadSets[0].MetaLine);
        Assert.True(vm.ShowPads);
        Assert.Equal("Imported the pad set OB Pad · 12 keys", vm.Toast);
        Assert.Single(store.LoadPads().PadSets);

        // Importing it again doesn't add a second one.
        await vm.ImportFolderAsync(folder);
        Assert.Single(vm.PadSets);

        // The switch: pressing the selected key changes nothing.
        vm.SongsKey = true;
        Assert.True(vm.ShowSongs);
        vm.SongsKey = false;
        Assert.True(vm.ShowSongs);
    }

    private static readonly string[] Flats = ["C", "Db", "D", "Eb", "E", "F", "Gb", "G", "Ab", "A", "Bb", "B"];

    private string PadFolder(string name, IEnumerable<string> keys, string prefix = "OB Pad")
    {
        var folder = Path.Combine(_root, name);
        Directory.CreateDirectory(folder);
        foreach (var key in keys)
            File.WriteAllBytes(Path.Combine(folder, $"{prefix} {key}.wav"), [0]);
        return folder;
    }

    private async Task<(MainViewModel Vm, DataStore Store)> StartAsync(ServiceDialogs dialogs)
    {
        var store = new DataStore(Path.Combine(_root, "data"));
        var missing = Path.Combine(_root, "no-engine", EnginePaths.ExecutableFileName);
        var vm = new MainViewModel(store, new EngineHostOptions(missing, Path.Combine(_root, "e.sock")), new EngineTools(missing), new LockedDispatcher(),
            dialogs, new SpeechModel(store.Root, allowDownload: false));
        await vm.InitializeAsync();
        return (vm, store);
    }

    [Fact]
    public async Task SL47_eleven_keys_import_as_a_pad_set_after_review_and_the_missing_key_is_off()
    {
        var dialogs = new ServiceDialogs();
        var (vm, store) = await StartAsync(dialogs);
        await using var _ = vm;

        await vm.ImportFolderAsync(PadFolder("OB Pads", Flats[..11]));
        var review = Assert.Single(dialogs.PadEdits);
        Assert.True(review.IsImport);
        Assert.True(review.CanImportAsSong);
        Assert.Equal("This looks like a pad set. 11 of the twelve keys have a file.", review.Guess);
        Assert.True(review.Rows[11].IsMissing);
        Assert.Equal("Make from C, a semitone down", review.Rows[11].FillLabel);
        Assert.Equal("11 keys · B silent", review.Summary);

        Assert.Empty(vm.Songs);
        Assert.Equal("11 keys · B missing", Assert.Single(vm.PadSets).MetaLine);
        Assert.False(vm.Pads.Keys[11].HasFile);
        Assert.Contains("no file", vm.Pads.Keys[11].AccessibleName);
        Assert.True(vm.Pads.Keys[0].HasFile);
        Assert.Single(store.LoadPads().PadSets);
    }

    [Fact]
    public async Task Cancelling_the_review_imports_nothing_and_two_spellings_let_the_person_choose()
    {
        var dialogs = new ServiceDialogs { EditPads = _ => PadReviewChoice.Cancel };
        var (vm, store) = await StartAsync(dialogs);
        await using var _ = vm;
        var folder = PadFolder("OB Pads", [.. Flats, "C#"]);

        await vm.ImportFolderAsync(folder);
        Assert.True(vm.PadsEmpty);
        Assert.Empty(vm.Songs);

        dialogs.EditPads = edit =>
        {
            Assert.Equal("Two files name D♭. Choose the one to use.", edit.ConflictNotice);
            edit.Rows[1].File = edit.Rows[1].Files.Single(f => f.EndsWith("C#.wav", StringComparison.Ordinal));
            return PadReviewChoice.Save;
        };
        await vm.ImportFolderAsync(folder);
        Assert.EndsWith("OB Pad C#.wav", store.LoadPads().PadSets[0].Samples[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_folder_of_pad_set_folders_is_reviewed_set_by_set()
    {
        var dialogs = new ServiceDialogs();
        var (vm, _) = await StartAsync(dialogs);
        await using var __ = vm;
        PadFolder(Path.Combine("Pads", "Warm"), Flats, "Warm");
        PadFolder(Path.Combine("Pads", "Shimmer"), Flats, "Shimmer");

        await vm.ImportFolderAsync(Path.Combine(_root, "Pads"));
        Assert.Equal(2, dialogs.PadEdits.Count);
        Assert.All(dialogs.PadEdits, e => Assert.False(e.CanImportAsSong));
        Assert.Equal(["Shimmer", "Warm"], vm.PadSets.Select(p => p.Name));
    }

    [Fact]
    public async Task The_editor_changes_keys_loop_and_volume_and_undo_puts_them_back()
    {
        var dialogs = new ServiceDialogs();
        var (vm, store) = await StartAsync(dialogs);
        await using var owned = vm;
        await vm.ImportFolderAsync(PadFolder("OB Pads", Flats));
        var id = vm.PadSets[0].Id;

        dialogs.EditPads = edit =>
        {
            Assert.False(edit.IsImport);
            Assert.Equal("Save", edit.ConfirmLabel);
            edit.Rows[2].ClearCommand.Execute(null);
            edit.GainText = "-3";
            edit.LoopMode = PadLoopModeChoice.All.Single(m => m.Mode == PadLoopMode.Custom);
            edit.LoopStartText = "8";
            edit.LoopEndText = "4"; // the end before the start
            Assert.False(edit.TryGetResult(out _, out _));
            Assert.NotNull(edit.Error);
            edit.LoopEndText = "40 s";
            return PadReviewChoice.Save;
        };
        await vm.EditPadSetAsync(id);

        var saved = store.LoadPads().PadSets[0];
        Assert.False(saved.Samples.ContainsKey(2));
        Assert.Equal(-3, saved.GainDb);
        Assert.Equal(new PadLoop { Mode = PadLoopMode.Custom, StartSec = 8, EndSec = 40, CrossfadeSec = 2 }, saved.Loop);
        Assert.False(vm.Pads.Keys[2].HasFile);
        Assert.Equal("11 keys · D missing", vm.PadSets[0].MetaLine);

        vm.UndoCommand.Execute(null);
        saved = store.LoadPads().PadSets[0];
        Assert.True(saved.Samples.ContainsKey(2));
        Assert.Null(saved.Loop);
        Assert.Equal(0, saved.GainDb);
    }

    [Fact]
    public async Task Six_pad_sets_or_more_get_a_search_field()
    {
        var dialogs = new ServiceDialogs();
        var (vm, _) = await StartAsync(dialogs);
        await using var _ = vm;
        foreach (var name in new[] { "Warm", "Shimmer", "Strings", "Air", "Glass" })
            await vm.ImportFolderAsync(PadFolder(name, Flats, name));
        Assert.False(vm.ShowPadSearch);

        await vm.ImportFolderAsync(PadFolder("Deep", Flats, "Deep"));
        Assert.True(vm.ShowPadSearch);
        vm.PadSearch = "s";
        Assert.Equal(["Glass", "Shimmer", "Strings"], vm.PadSets.Select(p => p.Name));
        Assert.Equal(6, vm.AllPadSets.Count); // the sidebar's picker keeps every set
        vm.PadSearch = string.Empty;
        Assert.Equal(6, vm.PadSets.Count);
    }

    [Fact]
    public async Task A_pad_set_can_be_renamed_and_deleted_and_undo_puts_it_back()
    {
        var folder = Path.Combine(_root, "OB Pads");
        Directory.CreateDirectory(folder);
        foreach (var key in new[] { "C", "Db", "D", "Eb", "E", "F", "F#", "G", "Ab", "A", "Bb", "B" })
            File.WriteAllBytes(Path.Combine(folder, $"OB Pad {key}.wav"), [0]);

        var store = new DataStore(Path.Combine(_root, "data"));
        var missing = Path.Combine(_root, "no-engine", EnginePaths.ExecutableFileName);
        var dialogs = new ServiceDialogs { Name = "Warm" };
        await using var vm = new MainViewModel(store, new EngineHostOptions(missing, Path.Combine(_root, "e.sock")), new EngineTools(missing), new LockedDispatcher(),
            dialogs, new SpeechModel(store.Root, allowDownload: false));
        await vm.InitializeAsync();
        await vm.ImportFolderAsync(folder);
        var id = vm.PadSets[0].Id;

        await vm.RenamePadSetAsync(id);
        Assert.Equal(["Warm"], vm.PadSets.Select(p => p.Name));
        Assert.Equal("Warm", store.LoadPads().PadSets[0].Name);
        Assert.Equal("Warm", vm.Pads.CurrentSet?.Name);

        await vm.DeletePadSetAsync(id);
        Assert.True(vm.PadsEmpty);
        Assert.False(vm.Pads.HasSet);
        Assert.Empty(store.LoadPads().PadSets);

        vm.UndoCommand.Execute(null);
        Assert.Equal(["Warm"], vm.PadSets.Select(p => p.Name));
        Assert.Equal(id, vm.CurrentPadSetId);
        vm.UndoCommand.Execute(null);
        Assert.Equal(["OB Pad"], store.LoadPads().PadSets.Select(p => p.Name));
    }

    [Fact]
    public async Task Play_and_stop_wait_while_a_pad_fades()
    {
        var folder = Path.Combine(_root, "OB Pads");
        Directory.CreateDirectory(folder);
        foreach (var key in new[] { "C", "Db", "D", "Eb", "E", "F", "F#", "G", "Ab", "A", "Bb", "B" })
            File.WriteAllBytes(Path.Combine(folder, $"OB Pad {key}.wav"), [0]);

        var store = new DataStore(Path.Combine(_root, "data"));
        var missing = Path.Combine(_root, "no-engine", EnginePaths.ExecutableFileName);
        await using var vm = new MainViewModel(store, new EngineHostOptions(missing, Path.Combine(_root, "e.sock")), new EngineTools(missing), new LockedDispatcher(),
            new ServiceDialogs(), new SpeechModel(store.Root, allowDownload: false));
        await vm.InitializeAsync();
        await vm.ImportFolderAsync(folder);
        vm.Pads.Fade = PadFadeChoice.All[0]; // 1 s

        Assert.True(vm.Pads.PlayStopCommand.CanExecute(null));
        await vm.Pads.PressAsync(0);
        Assert.True(vm.Pads.IsFading);
        Assert.False(vm.Pads.PlayStopCommand.CanExecute(null));

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (vm.Pads.IsFading && DateTime.UtcNow < deadline)
            await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.True(vm.Pads.PlayStopCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_pause_fades_the_pad_by_the_rule_and_a_resume_brings_back_only_what_it_took()
    {
        var folder = Path.Combine(_root, "OB Pads");
        Directory.CreateDirectory(folder);
        foreach (var key in new[] { "C", "Db", "D", "Eb", "E", "F", "F#", "G", "Ab", "A", "Bb", "B" })
            File.WriteAllBytes(Path.Combine(folder, $"OB Pad {key}.wav"), [0]);

        var store = new DataStore(Path.Combine(_root, "data"));
        var missing = Path.Combine(_root, "no-engine", EnginePaths.ExecutableFileName);
        await using var vm = new MainViewModel(store, new EngineHostOptions(missing, Path.Combine(_root, "e.sock")), new EngineTools(missing), new LockedDispatcher(),
            new ServiceDialogs(), new SpeechModel(store.Root, allowDownload: false));
        await vm.InitializeAsync();
        await vm.ImportFolderAsync(folder);
        await vm.Pads.PressAsync(0);
        Assert.Equal(0, vm.Pads.PlayingKey);

        // By default a pause leaves the pad.
        await vm.ApplyPadAsync(TransportCommand.Pause, TransportPhase.Playing);
        Assert.Equal(0, vm.Pads.PlayingKey);

        vm.UpdateSettings(s => s with { Transport = new TransportSettings { PadOnPause = PadOnTransport.FadeOut } });
        await vm.ApplyPadAsync(TransportCommand.Pause, TransportPhase.Playing);
        Assert.Null(vm.Pads.PlayingKey);
        Assert.Equal(0, vm.PadResumeKeyForTests);

        await vm.ApplyPadAsync(TransportCommand.Resume, TransportPhase.Paused);
        Assert.Equal(0, vm.Pads.PlayingKey);
        Assert.Null(vm.PadResumeKeyForTests);

        // A stop takes the pad and does not give it back to the next Play.
        await vm.ApplyPadAsync(TransportCommand.Pause, TransportPhase.Playing);
        await vm.ApplyPadAsync(TransportCommand.Stop, TransportPhase.Paused);
        await vm.ApplyPadAsync(TransportCommand.Play, TransportPhase.Stopped);
        Assert.Null(vm.Pads.PlayingKey);

        // Set to start with Play, a stop's Play starts the pad in the song's key, and leaves a sounding pad alone.
        vm.UpdateSettings(s => s with { Transport = new TransportSettings { PadStartsOnPlay = true } });
        await vm.ApplyPadAsync(TransportCommand.Play, TransportPhase.Stopped);
        Assert.Null(vm.Pads.PlayingKey); // no song key, nothing to start
        vm.Pads.ShowSongKey(7);
        await vm.ApplyPadAsync(TransportCommand.Play, TransportPhase.Stopped);
        Assert.Equal(7, vm.Pads.PlayingKey);
        await vm.Pads.PressAsync(2);
        await vm.ApplyPadAsync(TransportCommand.Play, TransportPhase.Stopped);
        Assert.Equal(2, vm.Pads.PlayingKey);
    }
}
