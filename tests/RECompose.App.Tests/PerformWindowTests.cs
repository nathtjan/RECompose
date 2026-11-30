// SPDX-License-Identifier: AGPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Track = RECompose.Core.Library.Track;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Logging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RECompose.App.Controls;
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

namespace RECompose.App.Tests;

// The Perform screen at the minimum window, 1280 x 760 (UI-40, UI-14, LIVE-20…22, WF-11, PB-52). No engine: the view model is
// fed snapshots as the engine would send them. Frames are saved under screenshots/ next to the test assembly.
public sealed class PerformWindowTests : IDisposable
{
    private static HeadlessUnitTestSession Session => HeadlessApp.Session;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rec-app-perf-" + Guid.NewGuid().ToString("N"));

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

    private DataStore SaveLibrary()
    {
        var grid = new TempoGrid(72, 3, 0.02);
        var sections = new[] { ("Intro", 1), ("Verse 1", 11), ("Chorus", 27), ("Verse 2", 41), ("Ending", 57) }
            .Select(s => Section.Create(s.Item1, grid.BarToTime(s.Item2), SectionOrigin.Guide)).ToList();
        var infos = SectionList.Describe(sections, grid, 130);
        var parsed = QuickOrder.Parse("V1 HOLD C x? V2 E", infos);
        var song = new Song
        {
            Id = "champion",
            Title = "Champion",
            Source = new SongSource { Path = _root },
            OriginalKey = "Bb",
            Bpm = 72,
            BeatsPerBar = 3,
            FirstDownbeatSec = 0.02,
            DurationSec = 130,
            Sections = sections,
            Arrangements = [new Arrangement { Id = "live", Name = "Live", Entries = [.. parsed.Entries] }],
            DefaultArrangementId = "live",
            Tracks =
            [
                new Track { Id = "click", Name = "Click", File = Path.Combine(_root, "click.wav"), Role = TrackRole.Click, Group = TrackGroups.Click },
                new Track { Id = "keys", Name = "Keys", File = Path.Combine(_root, "keys.wav"), Group = TrackGroups.Keys },
            ],
        };
        var other = song with { Id = "goodness", Title = "Goodness", OriginalKey = "Db", Arrangements = [], DefaultArrangementId = null };

        var store = new DataStore(Path.Combine(_root, "data"));
        store.SaveSong(song);
        store.SaveSong(other);
        store.SaveLibrary(new LibraryIndex { Songs = [SongSummary.From(song), SongSummary.From(other)] });
        var service = ServiceEdit.New("Sunday 26 Oct", new DateTime(2026, 10, 26, 9, 0, 0));
        service = ServiceEdit.Add(service, ServiceEdit.NewEntry(song));
        service = ServiceEdit.Add(service, ServiceEdit.NewEntry(other));
        store.SaveService(service);
        return store;
    }

    private static EngineSnapshot Snapshot(MainViewModel vm, double planSec, bool holding = false, double holdSec = 0) =>
        new(TransportState.Playing, (long)(planSec * 48000), 0, 0, 48000, vm.Song!.Id, 48000L * 130, true, false, 0, 0, 0, true,
            new Dictionary<string, float>(), 0, 0, Holding: holding, HoldSec: holdSec);

    [Fact]
    public async Task Panic_works_from_the_keyboard_and_Service_lock_keeps_stray_keys_off_the_song()
    {
        await HeadlessApp.RunAsync(async () =>
        {
            var store = SaveLibrary();
            var missing = Path.Combine(_root, "no-engine", EnginePaths.ExecutableFileName);
            await using var vm = new MainViewModel(store, new EngineHostOptions(missing, Path.Combine(_root, "e.sock")), new EngineTools(missing),
                new AvaloniaDispatcher(), new AcceptingDialogs(), new SpeechModel(store.Root, allowDownload: false));
            var window = new MainWindow { DataContext = vm, Width = 1280, Height = 760 };
            window.Show();
            await vm.InitializeAsync();
            await vm.LoadEntryAsync(vm.Setlist.Rows[0].Id);
            Dispatcher.UIThread.RunJobs();

            void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
            {
                window.KeyPressQwerty(key, modifiers);
                window.KeyReleaseQwerty(key, modifiers);
                Dispatcher.UIThread.RunJobs();
            }

            foreach (var perform in new[] { false, true })
            {
                vm.IsPerform = perform;
                foreach (var (key, modifiers) in new[] { (PhysicalKey.Space, RawInputModifiers.Control | RawInputModifiers.Shift), (PhysicalKey.Period, RawInputModifiers.Control) })
                {
                    vm.ShowToast("none");
                    await Task.Delay(300); // a key twice within the debounce counts once
                    Press(key, modifiers);
                    Assert.Equal("Stopped.", vm.Toast);
                }
            }

            // Perform, Service lock: mark, cue, split and delete change nothing.
            vm.IsServiceLock = true;
            vm.SelectedTab = MainViewModel.SectionsTab;
            await vm.SeekPlanAsync(30);
            vm.Sections.Selected = vm.Sections.Rows[^1];
            var sections = vm.Song!.Model.Sections.Count;
            foreach (var key in new[] { PhysicalKey.C, PhysicalKey.S, PhysicalKey.Delete, PhysicalKey.Backspace })
                Press(key);
            vm.MarkCommand.Execute(null); // the menu bar of macOS
            vm.AddCueCommand.Execute(null);
            Assert.Equal((sections, 0), (vm.Song.Model.Sections.Count, vm.Song.Model.Cues.Count));
            Assert.True(window.FindControl<PerformView>("Perform")!.FindControl<HoldButton>("ToStartKey")!.HoldRequired);

            // Rehearsal allows a cue; splitting stays in Prepare.
            vm.IsServiceLock = false;
            Press(PhysicalKey.S);
            Press(PhysicalKey.C);
            Assert.Equal((sections, 1), (vm.Song.Model.Sections.Count, vm.Song.Model.Cues.Count));
            window.Close();
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task The_live_keys_and_the_number_keys_work_in_Prepare_and_Perform()
    {
        await HeadlessApp.RunAsync(async () =>
        {
            var store = SaveLibrary();
            var missing = Path.Combine(_root, "no-engine", EnginePaths.ExecutableFileName);
            await using var vm = new MainViewModel(store, new EngineHostOptions(missing, Path.Combine(_root, "e.sock")), new EngineTools(missing),
                new AvaloniaDispatcher(), new AcceptingDialogs(), new SpeechModel(store.Root, allowDownload: false));
            var window = new MainWindow { DataContext = vm, Width = 1280, Height = 760 };
            window.Show();
            await vm.InitializeAsync();
            await vm.LoadEntryAsync(vm.Setlist.Rows[0].Id);
            vm.ApplySnapshotForTests(Snapshot(vm, 6)); // playing, in verse 1
            Dispatcher.UIThread.RunJobs();

            async Task<string?> PendingAfter(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
            {
                await Task.Delay(300); // a key twice within the debounce counts once
                window.KeyPressQwerty(key, modifiers);
                window.KeyReleaseQwerty(key, modifiers);
                Dispatcher.UIThread.RunJobs();
                var pending = vm.IsPending ? vm.NextLabel : null;
                await vm.CancelLiveAsync();
                Dispatcher.UIThread.RunJobs();
                return pending;
            }

            foreach (var perform in new[] { false, true })
            {
                vm.IsPerform = perform;
                Assert.NotNull(await PendingAfter(PhysicalKey.V));
                Assert.NotNull(await PendingAfter(PhysicalKey.E));
                Assert.Equal("ENDING", await PendingAfter(PhysicalKey.Digit5)); // the fifth section of the song
                Assert.NotNull(await PendingAfter(PhysicalKey.Digit4, RawInputModifiers.Shift)); // the fourth item of the plan
            }

            // Esc cancels what is pending, in Prepare too.
            vm.IsPerform = false;
            await vm.LiveAsync(LiveActionKind.Vamp);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.CanCancel);
            window.Close();
        }, TestContext.Current.CancellationToken);
    }

    // 14
    [Fact]
    public void A_drop_imports_each_folder_once_and_a_service_file_as_itself()
    {
        var stems = Path.Combine(_root, "Champion");
        Directory.CreateDirectory(stems);
        var service = Path.Combine(_root, "Sunday.recservice");

        Assert.Equal([stems, service],
            MainWindow.DroppedImports([Path.Combine(stems, "Click.wav"), Path.Combine(stems, "Keys.wav"), stems, service]));
    }

    private static string Shot(TopLevel window, string name)
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "screenshots");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name + ".png");
        window.CaptureRenderedFrame()!.Save(path, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        return path;
    }

    [Fact]
    public async Task Perform_shows_now_next_the_strip_and_the_deck_and_follows_a_pending_jump_a_hold_and_the_lock()
    {
        var sink = new CollectingSink();
        await HeadlessApp.RunAsync(async () =>
        {
            Logger.Sink = sink;
            var store = SaveLibrary();
            var missing = Path.Combine(_root, "no-engine", EnginePaths.ExecutableFileName);
            await using var vm = new MainViewModel(store, new EngineHostOptions(missing, Path.Combine(_root, "e.sock")), new EngineTools(missing),
                new AvaloniaDispatcher(), new AcceptingDialogs(), new SpeechModel(store.Root, allowDownload: false));

            var window = new MainWindow { DataContext = vm, Width = 1280, Height = 760 };
            window.Show();
            await vm.InitializeAsync();
            await vm.LoadEntryAsync(vm.Setlist.Rows[0].Id);
            Dispatcher.UIThread.RunJobs();


            // Ctrl+P enters Perform; playback is not touched (WF-10).
            Assert.False(vm.IsPerform);
            window.KeyPressQwerty(PhysicalKey.P, RawInputModifiers.Control);
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.IsPerform);

            var perform = window.FindControl<PerformView>("Perform")!;
            Assert.True(perform.IsVisible);
            Assert.True(perform.Bounds.Width >= 1279 && perform.Bounds.Height >= 759 - 32); // below the title row with the menu
            Assert.Equal(32, perform.Bounds.Y);

            // During Verse 1: NOW names the section, the strip has a tile per plan item with the current one marked.
            vm.ApplySnapshotForTests(Snapshot(vm, 6));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("VERSE 1", perform.FindControl<TextBlock>("NowLabel")!.Text);
            Assert.Equal("HOLD", perform.FindControl<TextBlock>("NextLabelText")!.Text);
            Assert.Contains(vm.Tiles, t => t.Label == "Verse 1" && t.IsCurrent);
            Assert.Contains(vm.Tiles, t => t.Label == "Chorus" && t.State == TileState.Upcoming);
            Assert.Equal(1, vm.Tiles.Count(t => t.IsHold));
            Assert.Equal("Play", vm.PlayLabel.Replace("Pause", "Play"));
            Shot(window, "perform-1-playing");

            // A jump to the ending: the NEXT card turns pending, the target is outlined, the skipped tiles are struck through (LIVE-21).
            var ending = vm.Song!.Plan.Items.Last(i => i.Kind == PlanItemKind.Section);
            var result = await vm.LiveAsync(LiveActionKind.JumpToItem, ending.Id, source: ActionSource.Keys);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(LiveOutcome.Queued, result.Outcome);
            Assert.Equal("NEXT · KEYS · PENDING", perform.FindControl<TextBlock>("NextTagText")!.Text);
            Assert.Contains("pending", perform.FindControl<Border>("NextCard")!.Classes);
            Assert.Contains(vm.Tiles, t => t.IsTarget && t.Label == "Ending");
            Assert.Contains(vm.Tiles, t => t.IsSkipped);
            Assert.True(vm.CanCancel);
            Assert.True(perform.FindControl<Button>("CancelKey")!.Command!.CanExecute(null));
            Shot(window, "perform-2-pending");

            // Cancel clears it.
            await vm.CancelLiveAsync();
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.IsPending);
            Assert.DoesNotContain(vm.Tiles, t => t.IsSkipped);

            // The song waits at the hold: HOLD in the NOW block, the timer, the NEXT card says what GO starts, the play key is GO.
            var hold = vm.Song.Plan.Holds()[0];
            vm.ApplySnapshotForTests(Snapshot(vm, hold.AtSec, holding: true, holdSec: 23.4));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("HOLD", perform.FindControl<TextBlock>("NowLabel")!.Text);
            Assert.Equal("0:23", perform.FindControl<TextBlock>("HoldTimer")!.Text);
            Assert.Equal("Holding for 0:23", vm.HoldText);
            Assert.Equal("on GO", perform.FindControl<TextBlock>("NextCountdown")!.Text);
            Assert.Equal("GO", vm.PlayLabel);
            Assert.Equal("HOLD", vm.Status);
            Shot(window, "perform-3-hold");

            // Service lock: stop and next song need a hold; a tile needs a second tap (WF-11).
            vm.ApplySnapshotForTests(Snapshot(vm, 6));
            vm.IsServiceLock = true;
            Dispatcher.UIThread.RunJobs();
            Assert.True(perform.FindControl<HoldButton>("StopKey")!.HoldRequired);
            Assert.True(perform.FindControl<HoldButton>("NextSongKey")!.HoldRequired);
            Assert.True(perform.FindControl<MiniTimeline>("Mini")!.Locked);

            var chorus = vm.Tiles.First(t => t.Label == "Chorus");
            await vm.TapTileAsync(chorus);
            Dispatcher.UIThread.RunJobs();
            Assert.True(chorus.Armed);
            Assert.False(vm.IsPending);
            Shot(window, "perform-4-service-lock-armed");
            await vm.TapTileAsync(chorus);
            Assert.False(chorus.Armed);
            Assert.True(vm.IsPending);

            // Prepare is back with Ctrl+P and the Prepare layout is intact.
            window.KeyPressQwerty(PhysicalKey.P, RawInputModifiers.Control);
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.IsPerform);
            Assert.False(perform.IsVisible);
            Assert.NotNull(window.CaptureRenderedFrame());
            window.Close();
        }, TestContext.Current.CancellationToken);

        List<string> problems;
        lock (sink.Messages)
        {
            problems = sink.Messages
                .Where(m => m.StartsWith("Error", StringComparison.Ordinal)
                         || (m.Contains("Binding", StringComparison.Ordinal) && !m.EndsWith("Value is null.", StringComparison.Ordinal)))
                .ToList();
        }

        Assert.True(problems.Count == 0, "Avalonia reported:\n" + string.Join("\n", problems.Take(30)));
    }

    [Fact]
    public async Task A_hold_button_acts_only_after_it_has_been_held_for_the_hold_time()
    {
        await Session.Dispatch(() =>
        {
            var pressed = 0;
            var button = new HoldButton { Content = "Stop", HoldRequired = true, Width = 100, Height = 56 };
            button.Click += (_, _) => pressed++;
            var window = new Window { Content = button, Width = 200, Height = 100 };
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var center = new Point(50, 28);

            // A tap is too short.
            window.MouseDown(center, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(80);
            Dispatcher.UIThread.RunJobs();
            window.MouseUp(center, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, pressed);
            Assert.Equal(0, button.HoldProgress);

            // Held for the hold time: it acts once.
            window.MouseDown(center, MouseButton.Left);
            var end = DateTime.UtcNow.AddMilliseconds(900);
            while (DateTime.UtcNow < end)
            {
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(10);
            }

            window.MouseUp(center, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, pressed);

            // Without the requirement it is an ordinary button.
            button.HoldRequired = false;
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, pressed);
            window.Close();
            return Task.CompletedTask;
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task The_page_turner_keys_act_in_Perform_and_Settings_Controls_learns_a_key_and_renders()
    {
        var sink = new CollectingSink();
        await HeadlessApp.RunAsync(async () =>
        {
            Logger.Sink = sink;
            var store = SaveLibrary();
            var missing = Path.Combine(_root, "no-engine", EnginePaths.ExecutableFileName);
            await using var vm = new MainViewModel(store, new EngineHostOptions(missing, Path.Combine(_root, "e.sock")), new EngineTools(missing),
                new AvaloniaDispatcher(), new AcceptingDialogs(), new SpeechModel(store.Root, allowDownload: false));

            var window = new MainWindow { DataContext = vm, Width = 1280, Height = 760 };
            window.Show();
            await vm.InitializeAsync();
            await vm.LoadEntryAsync(vm.Setlist.Rows[0].Id);
            vm.IsPerform = true;
            vm.ApplySnapshotForTests(Snapshot(vm, 6));
            Dispatcher.UIThread.RunJobs();

            // The rehearsal helpers are under the rail in Rehearsal lock and gone in Service lock.
            var perform = window.FindControl<PerformView>("Perform")!;
            Assert.True(perform.FindControl<ToggleButton>("LoopKey")!.IsVisible);
            Assert.True(perform.FindControl<ComboBox>("PracticeSelect")!.IsVisible);
            vm.PracticePercent = 85;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Practice 85%", perform.FindControl<TextBlock>("PracticeBadgeText")!.Text);
            Shot(window, "perform-5-rehearsal");

            // PageDown: the next plan item (with a change pending, as Immediately would be at once).
            vm.Timing = JumpTiming.Immediately;
            window.KeyPressQwerty(PhysicalKey.PageDown, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.IsPending);

            // PageUp cancels it.
            window.KeyPressQwerty(PhysicalKey.PageUp, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.IsPending);

            // Settings › Controls: the rows, Learn on a key, and the playback options render.
            var controls = new RECompose.App.Dialogs.SettingsWindow { DataContext = new SettingsViewModel(vm, null, SettingsTab.Controls), Width = 760, Height = 720 };
            controls.Show();
            Dispatcher.UIThread.RunJobs();
            var go = vm.Controls.Rows.First(r => r.Action == RECompose.Core.Controls.ControlAction.Go);
            Assert.Contains("G", go.Inputs);
            go.LearnCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(go.Learning);
            Assert.Equal("Press a key or a pedal…", go.LearnLabel);
            Shot(controls, "controls-1-learning");

            controls.KeyPressQwerty(PhysicalKey.F9, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(go.Learning);
            Assert.Contains("F9", go.Inputs);
            Assert.Equal("Not bound", vm.Controls.Rows.First(r => r.Action == RECompose.Core.Controls.ControlAction.Vamp).Inputs.Replace("V", "Not bound"));
            controls.Close();
            window.Close();
        }, TestContext.Current.CancellationToken);

        List<string> problems;
        lock (sink.Messages)
        {
            problems = sink.Messages
                .Where(m => m.StartsWith("Error", StringComparison.Ordinal)
                         || (m.Contains("Binding", StringComparison.Ordinal) && !m.EndsWith("Value is null.", StringComparison.Ordinal)))
                .ToList();
        }

        Assert.True(problems.Count == 0, "Avalonia reported:" + Environment.NewLine + string.Join(Environment.NewLine, problems.Take(30)));
    }

    [Fact]
    public async Task The_automatic_cue_options_fold_into_a_button_that_says_what_is_on()
    {
        await HeadlessApp.RunAsync(async () =>
        {
            var store = SaveLibrary();
            var missing = Path.Combine(_root, "no-engine", EnginePaths.ExecutableFileName);
            await using var vm = new MainViewModel(store, new EngineHostOptions(missing, Path.Combine(_root, "e.sock")), new EngineTools(missing),
                new AvaloniaDispatcher(), new AcceptingDialogs(), new SpeechModel(store.Root, allowDownload: false));

            var window = new MainWindow { DataContext = vm, Width = 1280, Height = 760 };
            window.Show();
            await vm.InitializeAsync();
            await vm.LoadEntryAsync(vm.Setlist.Rows[0].Id);
            vm.SelectedTab = MainViewModel.SectionsTab;
            Dispatcher.UIThread.RunJobs();

            // Folded: no option takes room in the tab, the button says what is on.
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<CheckBox>(), c => c.IsEffectivelyVisible && c.Content is string s && s.StartsWith("Spoken guide", StringComparison.Ordinal));
            var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "AutoCuesButton" && b.IsEffectivelyVisible);
            Assert.Contains(button.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Auto-cues: off");

            // Opened: the options change the song, and the button follows.
            button.Flyout!.ShowAt(button);
            Dispatcher.UIThread.RunJobs();
            var options = (StackPanel)((Flyout)button.Flyout).Content!;
            options.Children.OfType<CheckBox>().Single(c => c.Content is string s && s.StartsWith("Spoken guide", StringComparison.Ordinal)).IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.SpokenGuide);
            Assert.Contains(button.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Auto-cues: spoken");
            button.Flyout.Hide();
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Without_a_guide_Detect_is_disabled_and_looks_it_and_sections_without_a_call_show_a_dash()
    {
        await HeadlessApp.RunAsync(async () =>
        {
            var store = SaveLibrary(); // click and keys, no guide
            var missing = Path.Combine(_root, "no-engine", EnginePaths.ExecutableFileName);
            await using var vm = new MainViewModel(store, new EngineHostOptions(missing, Path.Combine(_root, "e.sock")), new EngineTools(missing),
                new AvaloniaDispatcher(), new AcceptingDialogs(), new SpeechModel(store.Root, allowDownload: false));

            var window = new MainWindow { DataContext = vm, Width = 1280, Height = 760 };
            window.Show();
            await vm.InitializeAsync();
            await vm.LoadEntryAsync(vm.Setlist.Rows[0].Id);
            vm.SelectedTab = MainViewModel.SectionsTab;
            Dispatcher.UIThread.RunJobs();

            var detect = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "DetectButton" && b.IsEffectivelyVisible);
            Assert.False(detect.IsEffectivelyEnabled);
            var face = detect.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().First(p => p.Name == "PART_ContentPresenter");
            window.TryFindResource("accent", window.ActualThemeVariant, out var accent);
            Assert.NotEqual(((Avalonia.Media.ISolidColorBrush)accent!).Color, ((Avalonia.Media.ISolidColorBrush)face.Background!).Color);

            // No call heard for these sections: a dash with the reason, no play key that does nothing.
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(b) == "Play the guide call");
            var dash = window.GetVisualDescendants().OfType<TextBlock>().First(t => t.IsEffectivelyVisible && t.Text == "–");
            Assert.StartsWith("No guide call", (string)ToolTip.GetTip(dash)!, StringComparison.Ordinal);
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Space_never_also_presses_the_focused_key_and_a_double_clicked_key_takes_typing()
    {
        await HeadlessApp.RunAsync(async () =>
        {
            var store = SaveLibrary();
            var missing = Path.Combine(_root, "no-engine", EnginePaths.ExecutableFileName);
            await using var vm = new MainViewModel(store, new EngineHostOptions(missing, Path.Combine(_root, "e.sock")), new EngineTools(missing),
                new AvaloniaDispatcher(), new AcceptingDialogs(), new SpeechModel(store.Root, allowDownload: false));

            var window = new MainWindow { DataContext = vm, Width = 1280, Height = 760 };
            window.Show();
            await vm.InitializeAsync();
            await vm.LoadEntryAsync(vm.Setlist.Rows[0].Id);
            Dispatcher.UIThread.RunJobs();

            // KEY-1: a button keeps focus after its dialog closes; Space on it is play, not a second click (press and release).
            var settings = window.GetVisualDescendants().OfType<Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Audio" && b.IsEffectivelyVisible);
            Assert.Equal(0, Clicks(settings));

            // PB-60: double-click KEY to type it; Enter applies.
            var key = window.FindControl<TextBlock>("HeaderKey")!;
            var keyEdit = window.FindControl<TextBox>("HeaderKeyEdit")!;
            Assert.Equal("B♭", key.Text);
            var box = (Control)key.Parent!;
            var (boxBefore, keyBefore) = (box.Bounds, key.Bounds);
            DoubleClick(key);
            Assert.True(keyEdit.IsVisible);
            Assert.True(keyEdit.IsFocused);
            Assert.Equal(boxBefore, box.Bounds); // nothing moves when the field shows
            Assert.Equal(keyBefore, key.Bounds);
            Assert.Equal(keyBefore.Width, keyEdit.Bounds.Width);
            keyEdit.Text = "C";
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(keyEdit.IsVisible);
            Assert.Equal("C (+2)", key.Text);
            Assert.False(keyEdit.IsFocused);

            // A click on something that takes no focus (the TEMPO label) applies and closes it too.
            var tempo = window.FindControl<TextBlock>("HeaderTempo")!;
            var tempoEdit = window.FindControl<TextBox>("HeaderTempoEdit")!;
            DoubleClick(tempo);
            Assert.True(tempoEdit.IsVisible);
            tempoEdit.Text = "90";
            var label = ((Panel)tempo.Parent!).Children.OfType<TextBlock>().First(t => t.Text == "TEMPO");
            var labelAt = label.TranslatePoint(new Point(label.Bounds.Width / 2, label.Bounds.Height / 2), window)!.Value;
            window.MouseDown(labelAt, MouseButton.Left);
            window.MouseUp(labelAt, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.False(tempoEdit.IsVisible);
            Assert.Equal("90%", tempo.Text);

            vm.IsPerform = true;
            vm.ApplySnapshotForTests(Snapshot(vm, 6));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, Clicks(window.FindControl<PerformView>("Perform")!.FindControl<ToggleButton>("LoopKey")!));

            // Perform's key deck types a key like Prepare's header, and one lock key sits beside the service name.
            var deck = window.FindControl<PerformView>("Perform")!;
            var deckKey = deck.FindControl<TextBlock>("KeyValue")!;
            var deckKeyEdit = deck.FindControl<TextBox>("KeyEdit")!;
            DoubleClick(deckKey);
            Assert.True(deckKeyEdit.IsVisible);
            var keyDown = deck.GetVisualDescendants().OfType<Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Key down");
            Assert.Equal(keyDown.Bounds.Height, deckKeyEdit.Bounds.Height);
            deckKeyEdit.Text = "D";
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(deckKeyEdit.IsVisible);
            Assert.Equal("D (+4)", deckKey.Text);

            var lockKey = deck.FindControl<ToggleButton>("LockKey")!;
            var lockAt = lockKey.Bounds.X;
            lockKey.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.IsServiceLock);
            Assert.Equal(lockAt, lockKey.Bounds.X);
            Assert.Equal("100%", ((TextBlock)deck.FindControl<ComboBox>("PracticeSelect")!.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text?.EndsWith('%') == true)).Text);
            window.Close();

            void DoubleClick(Control target)
            {
                var at = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
                for (var i = 0; i < 2; i++)
                {
                    window.MouseDown(at, MouseButton.Left);
                    window.MouseUp(at, MouseButton.Left);
                }
                Dispatcher.UIThread.RunJobs();
            }

            int Clicks(Button key)
            {
                var clicks = 0;
                key.Click += (_, _) => clicks++;
                Assert.True(key.Focus());
                window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
                return clicks;
            }
        }, TestContext.Current.CancellationToken);
    }
}
