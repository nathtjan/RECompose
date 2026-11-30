// SPDX-License-Identifier: AGPL-3.0-or-later
// A tour of the real windows with a demo song and service, saved as PNGs: set REC_SHOTS to a folder and run this class
// alone (it skips otherwise). The engine plays with no device, so the tour moves time by rendering.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RECompose.App.Dialogs;
using RECompose.Core.Arrangements;
using RECompose.Core.Controls;
using RECompose.Core.Export;
using RECompose.Core.Library;
using RECompose.Core.Persistence;
using RECompose.Core.Sections;
using RECompose.Core.Services;
using RECompose.Core.Timecode;
using RECompose.Engine;
using RECompose.Presentation.Services;
using RECompose.Presentation.ViewModels;

namespace RECompose.App.Tests;

public sealed class ScreenshotTour
{
    private const int Rate = 48000;
    private const double Bpm = 72, Bar = 4 * 60 / Bpm;

    private static readonly (string Name, int Bars, double Level)[] Form =
    [
        ("Intro", 4, 0.35), ("Verse 1", 8, 0.55), ("Chorus", 8, 0.9), ("Verse 2", 8, 0.6), ("Chorus", 8, 0.95),
        ("Bridge", 8, 0.75), ("Chorus", 8, 1.0), ("Outro", 4, 0.4),
    ];

    private static double LevelAt(double t)
    {
        var start = 0.0;
        foreach (var (_, bars, level) in Form)
        {
            var end = start + bars * Bar;
            if (t < end)
                return level;
            start = end;
        }
        return 0;
    }

    private static void Wav(string path, double seconds, Func<double, double> sample)
    {
        var frames = (int)(seconds * Rate);
        using var w = new BinaryWriter(File.Create(path));
        var bytes = frames * 2;
        w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(bytes);
        for (var i = 0; i < frames; i++)
            w.Write((short)(Math.Clamp(sample((double)i / Rate), -1, 1) * 30000));
    }

    private static Song MakeSong(string folder, string id, string title, string key, double bpmLabel)
    {
        Directory.CreateDirectory(folder);
        var duration = Form.Sum(f => f.Bars) * Bar;
        var rng = new Random(7);
        var beat = 60 / Bpm;
        double Env(double t, double attack, double decay) { var p = t % beat; return p < attack ? p / attack : Math.Exp(-(p - attack) / decay); }
        var stems = new (string Name, string Group, Func<double, double> Fn)[]
        {
            ("Click", TrackGroups.Click, t => (t % beat < 0.02 ? Math.Sin(2 * Math.PI * (t % (4 * beat) < beat ? 1500 : 1000) * t) : 0) * 0.6),
            ("Guide", TrackGroups.Guide, t => { var p = Form.Aggregate((s: 0.0, hit: false), (a, f) => (a.s + f.Bars * Bar, a.hit || (t > a.s - 2 * beat && t < a.s - beat))); return p.hit ? 0.5 * Math.Sin(2 * Math.PI * 220 * t) : 0; }),
            ("Drums", TrackGroups.Drums, t => LevelAt(t) > 0.5 ? (rng.NextDouble() * 2 - 1) * Env(t, 0.002, 0.08) * LevelAt(t) : 0),
            ("Bass", TrackGroups.Bass, t => Math.Sin(2 * Math.PI * 58.27 * t) * Env(t, 0.01, 0.5) * LevelAt(t) * 0.9),
            ("Keys", TrackGroups.Keys, t => (Math.Sin(2 * Math.PI * 233.08 * t) + Math.Sin(2 * Math.PI * 293.66 * t) + Math.Sin(2 * Math.PI * 349.23 * t)) / 3 * (0.6 + 0.4 * Math.Sin(t * 0.4)) * LevelAt(t)),
            ("Lead Vox", TrackGroups.Vocals, t => LevelAt(t) is > 0.5 and var l ? Math.Sin(2 * Math.PI * (440 + 40 * Math.Sin(t * 1.3)) * t) * Math.Abs(Math.Sin(t * 1.7)) * l : 0),
            ("Pad", TrackGroups.Keys, t => Math.Sin(2 * Math.PI * 116.54 * t) * 0.35 * Math.Min(1, LevelAt(t) + 0.3)),
        };

        var tracks = new List<Track>();
        foreach (var (name, group, fn) in stems)
        {
            var file = Path.Combine(folder, name + ".wav");
            if (!File.Exists(file))
                Wav(file, duration, fn);
            tracks.Add(new Track { Id = name.ToLowerInvariant().Replace(' ', '-'), Name = name, File = file, Group = group, Channels = 1, SampleRate = Rate, Frames = (long)(duration * Rate) });
        }

        var sections = new List<Section>();
        var at = 0.0;
        foreach (var (name, bars, _) in Form)
        {
            sections.Add(Section.Create(name, at, SectionOrigin.Manual));
            at += bars * Bar;
        }

        var song = new Song
        {
            Id = id, Title = title, Artist = "Demo Band", Source = new SongSource { Path = folder }, OriginalKey = key, Bpm = bpmLabel, BeatsPerBar = 4,
            DurationSec = duration, Sections = sections, Tracks = tracks, MixPresets = [new MixPreset { Id = "default" }], DefaultMixPresetId = "default",
        };
        var infos = SectionList.Describe(song.Sections, song.Grid, song.DurationSec);
        var parsed = QuickOrder.Parse("I V1 C1 V2 C2 B C3 C3 O", infos);
        Assert.False(parsed.HasProblems, string.Join("; ", parsed.Problems.Select(p => p.Message)));
        return song with { Arrangements = [new Arrangement { Id = "sunday", Name = "Sunday", Entries = [.. parsed.Entries] }], DefaultArrangementId = "sunday" };
    }

    /// <summary>
    /// A stems-only song for smart analysis (M12): no click, no guide, no key in its name. B♭ major at 72 BPM in the form
    /// above, chords per bar, the last chorus up a tone; drums with a kick on one and three, bass on the root, a lead vocal.
    /// </summary>
    private static Song MakeStemsOnlySong(string folder, string id, string title)
    {
        Directory.CreateDirectory(folder);
        int[] I = [10, 0], V = [5, 0], vi = [7, 1], IV = [3, 0]; // root pitch class, minor
        var parts = new Dictionary<string, int[][]>
        {
            ["Intro"] = [I, I, IV, IV], ["Verse"] = [I, V, vi, IV, I, V, vi, IV], ["Chorus"] = [IV, I, V, V, IV, I, V, I],
            ["Bridge"] = [vi, IV, I, V, vi, IV, I, V], ["Outro"] = [I, I, IV, I],
        };
        var bars = new List<(int Root, bool Minor, int Shift, double Level)>();
        var choruses = 0;
        foreach (var (name, _, level) in Form)
        {
            var part = name.Split(' ')[0];
            var shift = part == "Chorus" && ++choruses == 3 ? 2 : 0;
            bars.AddRange(parts[part].Select(c => (c[0], c[1] == 1, shift, level)));
        }
        var duration = bars.Count * Bar + 4;
        var beat = 60 / Bpm;
        double Hz(double midi) => 440 * Math.Pow(2, (midi - 69) / 12);
        (int Root, bool Minor, int Shift, double Level)? At(double t) => t / Bar is var b && b < bars.Count ? bars[(int)b] : null;

        var rng = new Random(11);
        var stems = new (string Name, string Group, Func<double, double> Fn)[]
        {
            ("Drums", TrackGroups.Drums, t =>
            {
                if (At(t) is not { } c) return 0;
                var n = (int)(t / beat); var p = t - n * beat;
                return n % 2 == 0 ? Math.Sin(2 * Math.PI * 55 * p) * Math.Exp(-p / 0.12) * 0.9 : (rng.NextDouble() * 2 - 1) * Math.Exp(-p / 0.05) * 0.5 * c.Level;
            }),
            ("Bass", TrackGroups.Bass, t => At(t) is { } c ? Math.Sin(2 * Math.PI * Hz(36 + (c.Root + c.Shift) % 12) * t) * 0.6 * c.Level : 0),
            ("Keys", TrackGroups.Keys, t =>
            {
                if (At(t) is not { } c) return 0;
                var root = 60 + (c.Root + c.Shift) % 12;
                return (Math.Sin(2 * Math.PI * Hz(root) * t) + Math.Sin(2 * Math.PI * Hz(root + (c.Minor ? 3 : 4)) * t) + Math.Sin(2 * Math.PI * Hz(root + 7) * t)) / 3 * 0.7 * c.Level;
            }),
            ("Lead Vox", TrackGroups.Vocals, t =>
            {
                if (At(t) is not { } c || c.Level < 0.5 || t % beat > 0.85 * beat) return 0;
                var steps = new[] { 0, 4, 7, 12 }; // the chord's notes, one per beat
                return Math.Sin(2 * Math.PI * Hz(62 + (c.Root + c.Shift) % 12 + steps[(int)(t / beat) % 4]) * t) * 0.5;
            }),
        };

        var tracks = new List<Track>();
        foreach (var (name, group, fn) in stems)
        {
            var file = Path.Combine(folder, name + ".wav");
            if (!File.Exists(file))
                Wav(file, duration, fn);
            tracks.Add(new Track { Id = name.ToLowerInvariant().Replace(' ', '-'), Name = name, File = file, Group = group, Channels = 1, SampleRate = Rate, Frames = (long)(duration * Rate) });
        }

        return new Song
        {
            Id = id, Title = title, Source = new SongSource { Path = folder }, Bpm = 120, BeatsPerBar = 4, TempoAssumed = true, TempoSource = TempoSource.Assumed,
            MeterAssumed = true, DurationSec = duration, Tracks = tracks, MixPresets = [new MixPreset { Id = "default" }], DefaultMixPresetId = "default",
        };
    }

    /// <summary>Milestone 12 with the real engine's analysis tools: Settings › Analysis, the SONG tab, sections and key changes, a transition.</summary>
    [Fact]
    public async Task SmartAnalysisTour()
    {
        if (Environment.GetEnvironmentVariable("REC_SHOTS") is null)
            Assert.Skip("Set REC_SHOTS to a folder to take the tour.");
        Environment.SetEnvironmentVariable("RECOMPOSE_NO_DEVICE", "1");
        var executable = Path.Combine(AppContext.BaseDirectory, EnginePaths.ExecutableFileName);
        var root = Path.Combine(Path.GetTempPath(), "rec-tour");
        var endpoint = Path.Combine(Path.GetTempPath(), $"rec-{Guid.NewGuid():N}"[..14] + ".sock");
        var log = new List<string>();

        await HeadlessApp.RunAsync(async () =>
        {
            var store = new DataStore(Path.Combine(root, "data-" + Guid.NewGuid().ToString("N")[..6]));
            var song = MakeStemsOnlySong(Path.Combine(root, "Firm Foundation"), "firm", "Firm Foundation");
            var other = MakeSong(Path.Combine(root, "Morning Light"), "morning", "Morning Light", "B♭", 72);
            store.SaveSong(song);
            store.SaveSong(other);
            store.SaveLibrary(new LibraryIndex { Songs = [SongSummary.From(song), SongSummary.From(other)] });
            var service = new Service { Id = "sun", Name = "Sunday 10:30", Date = new DateTime(2026, 11, 29), Entries = [ServiceEdit.NewEntry(other), ServiceEdit.NewEntry(song)] };
            store.SaveService(service);

            await using var vm = new MainViewModel(store, new EngineHostOptions(executable, endpoint) { IdleExitSeconds = 3 }, new EngineTools(executable),
                new AvaloniaDispatcher(), new AcceptingDialogs(), new SpeechModel(store.Root, allowDownload: false));
            var window = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
            window.Show();
            await vm.InitializeAsync();
            vm.SetAnalysisSettings(new Core.Analysis.AnalysisSettings
            {
                SingerRange = Core.Analysis.AnalysisMode.Suggest,
                TempoMap = Core.Analysis.AnalysisMode.Suggest,
                Loudness = Core.Analysis.AnalysisMode.Suggest,
            });

            // Settings › Analysis.
            var settingsVm = new SettingsViewModel(vm, null, SettingsTab.Analysis);
            var settings = new SettingsWindow { DataContext = settingsVm };
            settings.Show();
            await Settle();
            Shot(settings, "m12-01-settings-analysis.png");
            settings.Close();

            // The song with stems only: analysis through the engine's chroma, envelope, loudness and pitch.
            await vm.LoadSongAsync(song.Id);
            for (var i = 0; i < 100 && vm.Song!.Tracks.Any(t => t.Peaks is null); i++)
                await Settle(50);
            var started = DateTime.UtcNow;
            await vm.SmartAnalyseAsync(song.Id, byHand: true);
            for (var i = 0; i < 600 && vm.Song!.Model.KeyAnalysis is null; i++)
                await Settle(100);
            log.Add($"analysis took {(DateTime.UtcNow - started).TotalSeconds:0.0} s");
            log.Add($"SONG tab: {vm.Song!.AnalysisLine}");
            log.Add($"key {vm.Song.Model.KeyAnalysis?.Key} ({vm.Song.Model.KeyAnalysis?.Confidence}), section keys {vm.Song.Model.KeyAnalysis?.SectionKeys?.Count ?? 0}");
            log.Add($"tempo {vm.Song.Model.TempoAnalysis?.Bpm} {vm.Song.Model.TempoAnalysis?.BeatsPerBar}/4 downbeat {vm.Song.Model.TempoAnalysis?.FirstDownbeatSec} alt {vm.Song.Model.TempoAnalysis?.AlternativeBpm}");
            log.Add($"loudness {vm.Song.Model.Loudness}; vocal {vm.Song.Model.VocalRange?.Text}; trim {vm.Song.Model.TrimAnalysis}; map {vm.Song.Model.HeardBarTimes?.Count}");
            vm.SelectedTab = MainViewModel.SongTab;
            vm.Song.SingerRangeText = "A2–E4";
            vm.ApplySongEditsCommand.Execute(null);
            await Settle();
            Shot(window, "m12-02-song-tab-suggestions.png");
            window.Width = 1280; // the narrowest the window goes
            await Settle();
            Shot(window, "m12-02b-song-tab-narrow.png");
            window.Width = 1440;

            vm.AcceptKeyCommand.Execute(null);
            vm.AcceptTempoCommand.Execute(null);
            await Settle();
            log.Add($"after accepting: {vm.Songs.First(s => s.Id == song.Id).MetaLine}");
            Shot(window, "m12-03-song-tab-accepted.png");

            // Sections from the audio, then the key changes they reveal.
            vm.SelectedTab = MainViewModel.SectionsTab;
            await vm.FindSectionsFromAudioAsync();
            await Settle();
            log.Add($"sections: {vm.Sections.ResultText}");
            Shot(window, "m12-04-sections-from-audio.png");

            await vm.SmartAnalyseAsync(song.Id, byHand: true); // with sections, the key per section
            for (var i = 0; i < 300 && vm.Song.Model.KeyAnalysis?.SectionKeys is null; i++)
                await Settle(100);
            await Settle();
            log.Add($"key hint: {vm.Sections.KeyHint}");
            Shot(window, "m12-05-key-change-hint.png");
            if (vm.Sections.HasKeyHint)
            {
                vm.Sections.ShowKeyChangesCommand.Execute(null);
                vm.Sections.Rows.FirstOrDefault(r => r.HasHeardKey)?.UseHeardKeyCommand.Execute(null);
                await Settle();
                Shot(window, "m12-06-key-column.png");
            }

            // A transition between the two songs.
            var transition = new TransitionViewModel(service.Entries[0].TransitionAfter, "Morning Light", "Firm Foundation",
                Core.Music.Key.TryParse(vm.Song.Model.OriginalKey, out var k) ? k : null, vm.Song.Model.Bpm,
                vm.TransitionHintFor(other, service.Entries[0], vm.Song.Model, service.Entries[1]));
            log.Add($"transition: {transition.HintText}");
            var transitionWindow = new TransitionWindow { DataContext = transition };
            transitionWindow.Show();
            await Settle();
            Shot(transitionWindow, "m12-07-transition-hint.png");
            transitionWindow.Close();
            window.Close();
        }, TestContext.Current.CancellationToken, timeoutMs: 600000);

        File.WriteAllLines(Out("m12-log.txt"), log);
    }

    /// <summary>
    /// Every window at its smallest, every tab, with long names and a long path: controls cut off by the window or a
    /// scroller that cannot scroll that way, and text cut inside its own box. Written to overflow.txt with a shot of each state.
    /// </summary>
    [Fact]
    public async Task OverflowTour()
    {
        if (Environment.GetEnvironmentVariable("REC_SHOTS") is null)
            Assert.Skip("Set REC_SHOTS to a folder to take the tour.");
        Environment.SetEnvironmentVariable("RECOMPOSE_NO_DEVICE", "1");
        var executable = Path.Combine(AppContext.BaseDirectory, EnginePaths.ExecutableFileName);
        var root = Path.Combine(Path.GetTempPath(), "rec-tour");
        var endpoint = Path.Combine(Path.GetTempPath(), $"rec-{Guid.NewGuid():N}"[..14] + ".sock");
        var report = new List<string>();

        void Check(TopLevel top, string where, string shot)
        {
            Dispatcher.UIThread.RunJobs();
            var found = Overflows(top);
            if (top is Window w)
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                if (w.CaptureRenderedFrame() is { } frame)
                    frame.Save(Out("ovf-" + shot + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
                else
                    report.Add($"(no frame for {shot})");
            }
            // Below the fold too: each scroller a page at a time, then back.
            foreach (var sv in top.GetVisualDescendants().OfType<ScrollViewer>().Where(s => s.IsEffectivelyVisible && s.Extent.Height > s.Viewport.Height + 1).ToList())
            {
                var start = sv.Offset;
                for (var y = sv.Viewport.Height; y < sv.Extent.Height; y += Math.Max(40, sv.Viewport.Height - 40))
                {
                    sv.Offset = new Vector(start.X, y);
                    Dispatcher.UIThread.RunJobs();
                    found.AddRange(Overflows(top).Where(f => !found.Any(g => Key(g) == Key(f))));
                }
                sv.Offset = start;
                Dispatcher.UIThread.RunJobs();
            }
            static string Key(string f) => f.Split(" at ")[0]; // the same control, wherever the scroll put it
            report.Add($"== {where}: {found.Count}");
            report.AddRange(found.Select(f => "  " + f));
        }

        await HeadlessApp.RunAsync(async () =>
        {
            var store = new DataStore(Path.Combine(root, "data-" + Guid.NewGuid().ToString("N")[..6]));
            var folder = Path.Combine(root, "Sunday Services Archive 2026", "November", "Morning Light - Live at the Gathering - Extended Worship Version - Bb - 72bpm");
            var a = MakeSong(folder, "morning", "Morning Light (Live at the Gathering 2026, Extended Worship Version)", "B♭", 72);
            var b = MakeStemsOnlySong(Path.Combine(root, "Firm Foundation"), "firm", "Firm Foundation He Won't Fail Medley With Tag");
            store.SaveSong(a);
            store.SaveSong(b);
            store.SaveLibrary(new LibraryIndex { Songs = [SongSummary.From(a), SongSummary.From(b)] });
            var first = ServiceEdit.NewEntry(a) with { Arrangement = ArrangementChoice.OfVariant("sunday"), TransitionAfter = new Transition { Type = TransitionType.Crossfade } };
            var service = new Service { Id = "sun", Name = "Sunday 10:30 Morning Worship Celebration Service", Date = new DateTime(2026, 11, 29), Entries = [first, ServiceEdit.NewEntry(b) with { KeyOffset = -2 }] };
            store.SaveService(service);

            await using var vm = new MainViewModel(store, new EngineHostOptions(executable, endpoint) { IdleExitSeconds = 3 }, new EngineTools(executable),
                new AvaloniaDispatcher(), new AcceptingDialogs(), new SpeechModel(store.Root, allowDownload: false));
            var window = new MainWindow { DataContext = vm, Width = 1280, Height = 760 };
            window.Show();
            await vm.InitializeAsync();
            await Settle();
            Check(window, "main, nothing loaded", "main-empty");

            await vm.LoadEntryAsync(first.Id);
            for (var i = 0; i < 100 && vm.Song!.Tracks.Any(t => t.Peaks is null); i++)
                await Settle(50);
            await vm.SmartAnalyseAsync(a.Id, byHand: true);
            for (var i = 0; i < 300 && vm.Song!.Model.KeyAnalysis is null; i++)
                await Settle(100);
            vm.Sections.ShowKeys = true; // the key column, off by default
            foreach (var tab in new[] { MainViewModel.EntryTab, MainViewModel.SectionsTab, MainViewModel.CuesTab, MainViewModel.LogTab, MainViewModel.MixerTab, MainViewModel.SongTab, MainViewModel.TimecodeTab })
            {
                vm.SelectedTab = tab;
                await Settle();
                Check(window, $"main, tab {tab}", $"main-tab{tab}");
            }
            vm.IsPerform = true;
            await Settle(1000);
            Check(window, "perform", "perform");
            vm.IsPerform = false;
            await Settle();

            var settingsVm = new SettingsViewModel(vm, new AudioSettingsViewModel(
                [new DeviceTypeInfo("Windows Audio", ["Speakers (Realtek High Definition Audio)", "Focusrite USB"])],
                new DeviceInfo("Windows Audio", "Speakers (Realtek High Definition Audio)", 48000, 256, ["Out 1", "Out 2", "Out 3", "Out 4"], [44100, 48000], [128, 256, 512], 312),
                new Core.Settings.AudioSettings()), SettingsTab.Audio);
            var settings = new SettingsWindow { DataContext = settingsVm };
            settings.Show();
            settings.Width = Math.Max(settings.MinWidth, 680);
            settings.Height = Math.Max(settings.MinHeight, 420);
            foreach (var tab in Enum.GetValues<SettingsTab>())
            {
                settingsVm.SelectedIndex = (int)tab;
                await Settle();
                if (tab == SettingsTab.Controls)
                {
                    Check(settings, "settings Controls, the short list", "settings-Controls-short");
                    settingsVm.Controls.ShowMore = true; // every section type, tiles, pads and faders
                    await Settle();
                }
                Check(settings, $"settings {tab} at {settings.Width}x{settings.Height}", $"settings-{tab}");
                if (tab == SettingsTab.Controls)
                {
                    var rows = settings.FindControl<ItemsControl>("ControlRows")!;
                    var scroller = rows.GetVisualAncestors().OfType<ScrollViewer>().First();
                    scroller.Offset = new Vector(0, rows.TranslatePoint(default, scroller.Content as Visual ?? scroller)!.Value.Y + 400);
                    await Settle();
                    Shot(settings, "ovf-settings-Controls-sections.png");
                }
            }
            settings.Close();

            var transition = new TransitionWindow { DataContext = new TransitionViewModel(first.TransitionAfter, a.Title, b.Title, null, 72, null) };
            transition.Show();
            await Settle();
            Check(transition, "transition", "transition");
            transition.Close();

            var render = new RenderAudioViewModel(a.Title, [new("Tracks", new RenderSource(RenderSourceKind.Track, "Lead Vox", "lead-vox"))], 48000, canWriteAac: true);
            var renderWindow = new RenderAudioWindow { DataContext = render };
            renderWindow.Show();
            renderWindow.Width = renderWindow.MinWidth;
            renderWindow.Height = renderWindow.MinHeight;
            await Settle();
            Check(renderWindow, "render audio at min", "render");
            renderWindow.Close();

            var files = Enumerable.Range(0, 11).Select(k => $"{folder}/OB Pad Warm Analog Strings {k}.wav").ToList();
            var set = new PadSet { Id = "ob", Name = "OB Pad Warm Analog Strings", Folder = folder, Samples = Enumerable.Range(0, 11).ToDictionary(k => k, k => files[k]) };
            var padWindow = new PadSetWindow
            {
                DataContext = new PadSetEditViewModel(set, null, isImport: true, "This looks like a pad set.", canImportAsSong: true,
                    _ => Task.CompletedTask, (_, _) => Task.CompletedTask, _ => Task.FromResult<string?>(null)),
            };
            padWindow.Show();
            padWindow.Width = padWindow.MinWidth;
            padWindow.Height = padWindow.MinHeight;
            await Settle();
            Check(padWindow, "pad set at min", "padset");
            padWindow.Close();

            var scan = await new ImportService(store, new EngineTools(executable)).ScanAsync(folder, []);
            var review = new ImportReviewWindow { DataContext = new ImportReviewViewModel(scan, 4) };
            review.Show();
            review.Width = review.MinWidth;
            review.Height = review.MinHeight;
            await Settle();
            Check(review, "import review at min", "import");
            review.Close();
            window.Close();
        }, TestContext.Current.CancellationToken, timeoutMs: 600000);

        File.WriteAllLines(Out("overflow.txt"), report);
    }

    /// <summary>Visible controls that stick out of what shows them with no scrolling that way, and text cut in its own box.</summary>
    private static List<string> Overflows(TopLevel top)
    {
        var found = new List<string>();
        var reported = new HashSet<Visual>();
        foreach (var c in top.GetVisualDescendants().OfType<Control>())
        {
            if (!c.IsEffectivelyVisible || c.Bounds.Width < 1 || c.Bounds.Height < 1 || TopLevel.GetTopLevel(c) != top)
                continue;
            if (c.GetVisualAncestors().Any(reported.Contains))
                continue;
            // A control's own parts (scroll bar arrows, slider tracks, the drop-down's popup and glyph) are its business.
            if (c is Avalonia.Controls.Primitives.Popup or Avalonia.Controls.Primitives.Thumb or Viewbox || c.GetType().Name == "ViewboxContainer"
                || c.GetVisualAncestors().Any(a => a is Avalonia.Controls.Primitives.ScrollBar or Slider or Viewbox))
                continue;
            if (c.TranslatePoint(default, top) is not { } at)
                continue;
            var r = new Rect(at, c.Bounds.Size);
            double left = 0, right = top.Bounds.Width, topY = 0, bottom = top.Bounds.Height;
            bool scrollX = false, scrollY = false;
            foreach (var a in c.GetVisualAncestors().OfType<Control>())
            {
                if (a == top)
                    break;
                if (a.TranslatePoint(default, top) is not { } aat)
                    continue;
                var ar = new Rect(aat, a.Bounds.Size);
                if (a is ScrollViewer sv)
                {
                    scrollX |= sv.HorizontalScrollBarVisibility != Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
                    scrollY |= sv.VerticalScrollBarVisibility != Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
                }
                if (a is ScrollViewer or Avalonia.Controls.Presenters.ScrollContentPresenter || a.ClipToBounds)
                {
                    if (!scrollX) { left = Math.Max(left, ar.Left); right = Math.Min(right, ar.Right); }
                    if (!scrollY) { topY = Math.Max(topY, ar.Top); bottom = Math.Min(bottom, ar.Bottom); }
                }
            }
            var what = Describe(c);
            if (r.Left >= right || r.Right <= left || r.Top >= bottom || r.Bottom <= topY)
                continue; // wholly out of view: scrolled away, or a hidden part
            if ((!scrollX && (r.Right > right + 1 || r.Left < left - 1)) || (!scrollY && (r.Bottom > bottom + 1 || r.Top < topY - 1)))
            {
                found.Add($"CUT {what} at {r} shown in x {left:0}-{right:0} y {topY:0}-{bottom:0}");
                reported.Add(c);
                continue;
            }
            if (c is TextBlock tb && tb.TextTrimming == Avalonia.Media.TextTrimming.None && tb.TextLayout is { } layout)
            {
                var inner = tb.Bounds.Deflate(tb.Padding);
                // Wrapped text only needs its height; its lines measure a pixel or two over the box after rounding.
                var wide = tb.TextWrapping == Avalonia.Media.TextWrapping.NoWrap && layout.WidthIncludingTrailingWhitespace > inner.Width + 1.5;
                if (wide || layout.Height > inner.Height + 1.5)
                {
                    found.Add($"TEXT {what} needs {layout.WidthIncludingTrailingWhitespace:0}x{layout.Height:0} in {inner.Width:0}x{inner.Height:0}");
                    reported.Add(c);
                }
            }
        }
        return found;
    }

    private static string Describe(Control c)
    {
        var text = c switch
        {
            TextBlock t => t.Text,
            ContentControl cc => cc.Content as string,
            TextBox tb => tb.Text,
            _ => null,
        };
        var path = string.Join("/", c.GetVisualAncestors().OfType<Control>().Where(a => a.Name is not null).Take(2).Select(a => a.Name).Reverse());
        return $"{c.GetType().Name}{(c.Name is null ? "" : "#" + c.Name)} \"{text}\" in {path}";
    }

    private static string Out(string name) => Path.Combine(Environment.GetEnvironmentVariable("REC_SHOTS")!, name);

    private static async Task Settle(int ms = 600)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < until)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }
    }

    private static void Shot(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        window.CaptureRenderedFrame()!.Save(Out(name), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    [Fact]
    public async Task Tour()
    {
        if (Environment.GetEnvironmentVariable("REC_SHOTS") is null)
            Assert.Skip("Set REC_SHOTS to a folder to take the tour.");
        Environment.SetEnvironmentVariable("RECOMPOSE_NO_DEVICE", "1"); // the tour moves time by rendering
        var executable = Path.Combine(AppContext.BaseDirectory, EnginePaths.ExecutableFileName);
        var root = Path.Combine(Path.GetTempPath(), "rec-tour");
        var endpoint = Path.Combine(Path.GetTempPath(), $"rec-{Guid.NewGuid():N}"[..14] + ".sock");

        await HeadlessApp.RunAsync(async () =>
        {
            var store = new DataStore(Path.Combine(root, "data-" + Guid.NewGuid().ToString("N")[..6]));
            var a = MakeSong(Path.Combine(root, "Morning Light"), "morning", "Morning Light", "B♭", 72);
            var b = MakeSong(Path.Combine(root, "Morning Light"), "hold", "Hold On to Grace", "D", 72) with { };
            store.SaveSong(a);
            store.SaveSong(b);
            store.SaveLibrary(new LibraryIndex { Songs = [SongSummary.From(a), SongSummary.From(b)] });
            var first = ServiceEdit.NewEntry(a) with { Arrangement = ArrangementChoice.OfVariant("sunday"), TransitionAfter = new Transition { Type = TransitionType.Crossfade } };
            var service = new Service { Id = "sun", Name = "Sunday 10:30", Date = new DateTime(2026, 11, 29), Entries = [first, ServiceEdit.NewEntry(b) with { KeyOffset = -2 }] };
            store.SaveService(service);

            await using var vm = new MainViewModel(store, new EngineHostOptions(executable, endpoint) { IdleExitSeconds = 3 }, new EngineTools(executable),
                new AvaloniaDispatcher(), new AcceptingDialogs(), new SpeechModel(store.Root, allowDownload: false));
            var window = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
            window.Show();
            await vm.InitializeAsync();
            vm.UpdateSettings(s => s with
            {
                Timecode = new TimecodeSettings { LtcChannel = 3, Rate = TimecodeRate.Fps30, ShowInPerform = true },
                Transport = new Core.Controls.TransportSettings { PadOnPause = PadOnTransport.FadeOut },
            });
            vm.ReopenTimecode(); // as Settings does after an edit
            await vm.LoadEntryAsync(first.Id);
            for (var i = 0; i < 100 && vm.Song!.Tracks.Any(t => t.Peaks is null); i++)
                await Settle(50);

            var chorus = vm.Song!.Plan.Items.First(i => i.Label.StartsWith("Chorus", StringComparison.Ordinal));
            await vm.SeekPlanAsync(chorus.PlanStart + 6);
            await Settle(800);
            vm.SelectedTab = MainViewModel.SectionsTab;
            await Settle();
            Shot(window, "01-prepare-sections.png");

            vm.SelectedTab = MainViewModel.TimecodeTab;
            vm.EntryOverrides.Offset = "02:00:00:00";
            await Settle();
            Shot(window, "02-timecode-tab.png");

            vm.SelectedTab = MainViewModel.MixerTab;
            await Settle();
            Shot(window, "03-mixer.png");

            await vm.EngineForTests!.PlayAsync(TestContext.Current.CancellationToken);
            for (var i = 0; i < 6; i++)
            {
                await vm.EngineForTests!.RenderOfflineAsync(Rate / 2, 2);
                await Settle(150);
            }
            vm.IsPerform = true;
            await Settle(1500);
            Shot(window, "04-perform-playing.png");

            var bridge = vm.Song.Plan.Items.First(i => i.Label.StartsWith("Bridge", StringComparison.Ordinal));
            await vm.LiveAsync(Core.Planning.LiveActionKind.JumpToItem, bridge.Id, source: Core.Planning.ActionSource.Pedal);
            await vm.EngineForTests!.RenderOfflineAsync(Rate, 2);
            await Settle(800);
            Shot(window, "05-perform-pending-jump.png");
            await vm.EngineForTests!.PauseAsync(TestContext.Current.CancellationToken);
            vm.IsPerform = false;
            await Settle();

            var settingsVm = new SettingsViewModel(vm, new AudioSettingsViewModel(
                [new DeviceTypeInfo("Core Audio", ["MacBook Pro Speakers", "Focusrite Scarlett 8i6"])],
                new DeviceInfo("Core Audio", "Focusrite Scarlett 8i6", 48000, 256, ["Out 1", "Out 2", "Out 3", "Out 4", "Out 5", "Out 6"], [44100, 48000], [128, 256, 512], 312),
                new Core.Settings.AudioSettings()), SettingsTab.Timecode);
            var settings = new SettingsWindow { DataContext = settingsVm };
            settings.Show();
            await Settle();
            Shot(settings, "06-settings-timecode.png");
            settingsVm.SelectedIndex = (int)SettingsTab.Controls;
            await Settle();
            Shot(settings, "07-settings-controls.png");
            settings.FindControl<ItemsControl>("ControlRows")!.GetVisualAncestors().OfType<ScrollViewer>().First().Offset = new Avalonia.Vector(0, 520);
            await Settle();
            Shot(settings, "07b-settings-control-bindings.png");
            settings.Close();

            var render = new RenderAudioViewModel("Morning Light",
            [
                new("Mixes", new RenderSource(RenderSourceKind.Mix)),
                new("Outputs, as routed", new RenderSource(RenderSourceKind.Main)),
                new("Outputs, as routed", new RenderSource(RenderSourceKind.Cue)),
                new("Buses", new RenderSource(RenderSourceKind.Bus, "Drums")),
                new("Buses", new RenderSource(RenderSourceKind.Bus, "Keys")),
                new("Tracks", new RenderSource(RenderSourceKind.Track, "Lead Vox", "lead-vox")),
            ], 48000, canWriteAac: true);
            render.Format = RenderFormat.Mp3;
            render.SelectedBitrate = render.Bitrates.First(x => x.VbrQuality == 0);
            render.Sources[5].IsChecked = true;
            var renderWindow = new RenderAudioWindow { DataContext = render };
            renderWindow.Show();
            await Settle();
            Shot(renderWindow, "08-render-audio-mp3.png");
            renderWindow.Close();
            window.Close();
        }, TestContext.Current.CancellationToken, timeoutMs: 180000);
    }
}
