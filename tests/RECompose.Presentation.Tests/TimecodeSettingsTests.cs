// SPDX-License-Identifier: AGPL-3.0-or-later
using RECompose.Core.Controls;
using RECompose.Core.Persistence;
using RECompose.Core.Timecode;
using RECompose.Engine;
using RECompose.Presentation.Services;
using RECompose.Presentation.ViewModels;

namespace RECompose.Presentation.Tests;

// Settings for pause and stop, MIDI clock and timecode (M11): changed as they are edited, saved, and never saved invalid.
public sealed class TimecodeSettingsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rec-tcs-" + Guid.NewGuid().ToString("N"));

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

    private async Task<(MainViewModel Vm, DataStore Store)> OpenAsync()
    {
        var store = new DataStore(Path.Combine(_root, "data"));
        var missing = Path.Combine(_root, "no-engine", EnginePaths.ExecutableFileName);
        var vm = new MainViewModel(store, new EngineHostOptions(missing, Path.Combine(_root, "e.sock")), new EngineTools(missing), new LockedDispatcher(),
            new ServiceDialogs(), new SpeechModel(store.Root, allowDownload: false));
        await vm.InitializeAsync();
        return (vm, store);
    }

    [Fact]
    public async Task The_pause_and_stop_choices_are_saved_as_they_change_and_start_at_the_defaults()
    {
        var (vm, store) = await OpenAsync();
        await using var _ = vm;
        var settings = vm.Controls.Extras;
        Assert.Equal(PadOnTransport.Keep, settings.PadOnPause.Value);
        Assert.Equal(PadOnTransport.FadeOut, settings.PadOnStop.Value);

        settings.PadOnPause = TimecodeSettingsViewModel.PadActions[1];
        settings.StopTarget = TimecodeSettingsViewModel.StopTargets[2];
        settings.PadFadeOut = TimecodeSettingsViewModel.FadeSeconds[5];

        var saved = store.LoadSettings().Transport!;
        Assert.Equal(PadOnTransport.FadeOut, saved.PadOnPause);
        Assert.Equal(StopReturnsTo.StayWhereItIs, saved.StopReturnsTo);
        Assert.Equal(8, saved.PadFadeOutSec);
    }

    [Fact]
    public async Task Timecode_is_off_until_an_output_is_chosen_and_a_bad_label_is_never_saved()
    {
        var (vm, store) = await OpenAsync();
        await using var _ = vm;
        var settings = vm.Controls.Extras;
        Assert.False(vm.HasTimecodeReadout);
        Assert.Equal(TimecodeFollows.AsWritten, settings.Follows.Value);

        settings.LtcChannel = TimecodeSettingsViewModel.LtcChannels[8]; // output 8
        Assert.Equal(8, store.LoadSettings().Timecode!.LtcChannel);
        Assert.True(vm.HasTimecodeReadout);

        settings.ServiceStart = "01:00:00:99";
        Assert.NotNull(settings.ServiceStartError);
        Assert.Equal("01:00:00:00", store.LoadSettings().Timecode!.ServiceStart);
        Assert.Equal("01:00:00:99", settings.ServiceStart); // what was typed stays on screen

        settings.ServiceStart = "02:00:00:00";
        Assert.Null(settings.ServiceStartError);
        Assert.Equal("02:00:00:00", store.LoadSettings().Timecode!.ServiceStart);

        settings.Rate = TimecodeSettingsViewModel.Rates.First(r => r.Value == TimecodeRate.Fps2997Drop);
        Assert.Equal(TimecodeRate.Fps2997Drop, store.LoadSettings().Timecode!.Rate);
    }

    [Fact]
    public async Task MMC_and_program_change_and_clock_are_off_by_default_and_are_saved()
    {
        var (vm, store) = await OpenAsync();
        await using var _ = vm;
        var settings = vm.Controls.Extras;
        Assert.False(settings.AcceptMmc);
        Assert.Equal(ProgramChangeTarget.Nothing, settings.ProgramChange.Value);
        Assert.Equal("None", settings.ClockPort);

        settings.AcceptMmc = true;
        settings.MmcDevice = TimecodeSettingsViewModel.MmcDevices[6];
        settings.ProgramChange = TimecodeSettingsViewModel.ProgramChangeTargets[1];
        var saved = store.LoadSettings().MidiControl!;
        Assert.True(saved.AcceptMmc);
        Assert.Equal(5, saved.MmcDeviceId);
        Assert.Equal(ProgramChangeTarget.Song, saved.ProgramChange);
    }

    [Fact]
    public async Task The_controller_lights_stop_when_stopped_and_nothing_pending_when_idle()
    {
        var (vm, _) = await OpenAsync();
        await using var _ = vm;
        ControlBinding On(ControlAction action) => new(action, ControlInput.Learned(new MidiMessage(ControlKind.Note, 1, 36, 100)));

        Assert.Equal(127, vm.Controls.FeedbackValue(On(ControlAction.Stop)));
        Assert.Equal(0, vm.Controls.FeedbackValue(On(ControlAction.Pause)));
        Assert.Equal(0, vm.Controls.FeedbackValue(On(ControlAction.Play)));
        Assert.Equal(0, vm.Controls.FeedbackValue(On(ControlAction.Go)));
        Assert.Equal(0, vm.Controls.FeedbackValue(On(ControlAction.Vamp)));
        Assert.Null(vm.Controls.FeedbackValue(On(ControlAction.Panic)));
    }

    [Fact]
    public async Task The_log_says_when_timecode_starts_and_stops()
    {
        var (vm, _) = await OpenAsync();
        await using var _ = vm;
        vm.Controls.Extras.LtcChannel = TimecodeSettingsViewModel.LtcChannels[8];
        var lines = new List<string>();
        void OnLog(Core.Logging.LogEntry e)
        {
            if (e.Text.StartsWith("Timecode", StringComparison.Ordinal))
                lock (lines)
                    lines.Add(e.Text);
        }

        AppLog.Added += OnLog;
        try
        {
            vm.ApplyTimecode(null);
            vm.ApplyTimecode(108000);
            vm.ApplyTimecode(108001); // counting on says nothing
            vm.ApplyTimecode(null);
        }
        finally
        {
            AppLog.Added -= OnLog;
        }

        Assert.Equal(["Timecode: starts at 01:00:00:00 (30 fps)", "Timecode: stopped"], lines);
        Assert.Equal(string.Empty, vm.TimecodeText);
    }
}
