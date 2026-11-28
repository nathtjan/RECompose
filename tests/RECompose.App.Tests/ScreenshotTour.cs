// SPDX-License-Identifier: AGPL-3.0-or-later
// A tour of the real windows with a demo song and service, saved as PNGs: set REC_SHOTS to a folder and run this class
// alone (it skips otherwise). The engine plays with no device, so the tour moves time by rendering.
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
