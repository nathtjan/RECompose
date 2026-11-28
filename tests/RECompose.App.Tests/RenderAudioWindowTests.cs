// SPDX-License-Identifier: AGPL-3.0-or-later
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RECompose.App.Dialogs;
using RECompose.Core.Export;
using RECompose.Presentation.ViewModels;

namespace RECompose.App.Tests;

public sealed class RenderAudioWindowTests
{
    [Fact]
    public async Task The_render_dialog_lists_the_sources_and_the_ticked_ones_become_the_options()
    {
        await HeadlessApp.RunAsync(() =>
        {
            var vm = new RenderAudioViewModel("Champion",
            [
                new("Mixes", new RenderSource(RenderSourceKind.Mix)),
                new("Outputs, as routed", new RenderSource(RenderSourceKind.Cue)),
            ]);
            var window = new RenderAudioWindow { DataContext = vm };
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(2, window.GetVisualDescendants().OfType<CheckBox>().Count(c => vm.Sources.Any(s => Equals(c.Content, s.Label))));
            Assert.Equal([RenderSourceKind.Mix], vm.Options().Sources.Select(s => s.Kind));
            vm.Sources[1].IsChecked = true;
            vm.RespectMute = false;

            var options = vm.Options();
            Assert.Equal([RenderSourceKind.Mix, RenderSourceKind.Cue], options.Sources.Select(s => s.Kind));
            Assert.False(options.RespectMute);
            window.Close();
            return Task.CompletedTask;
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task MP3_shows_a_bitrate_with_variable_choices_and_a_format_keeps_the_rate_it_can()
    {
        await HeadlessApp.RunAsync(() =>
        {
            var vm = new RenderAudioViewModel("Champion", [new("Mixes", new RenderSource(RenderSourceKind.Mix))], songRate: 96000, canWriteAac: true);
            var window = new RenderAudioWindow { DataContext = vm };
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var bitrate = window.FindControl<ComboBox>("BitrateSelect")!;
            Assert.False(bitrate.IsVisible); // WAV has no bitrate
            Assert.Equal("As recorded (96 kHz)", vm.SelectedSampleRate.Name);
            vm.SelectedSampleRate = vm.SampleRates.First(r => r.Value == 88200);

            vm.Format = RenderFormat.Mp3;
            Dispatcher.UIThread.RunJobs();
            Assert.True(bitrate.IsVisible);
            Assert.Equal(44100, vm.SelectedSampleRate.Value); // 88.2 kHz is not an MP3 rate: the nearest that is
            Assert.Equal(new BitrateChoice(320, null), vm.SelectedBitrate);
            Assert.Contains(vm.Bitrates, b => b.VbrQuality == 0);

            vm.SelectedBitrate = vm.Bitrates.First(b => b.VbrQuality == 2);
            var mp3 = vm.Options();
            Assert.Equal((RenderFormat.Mp3, 44100, 2), (mp3.Format, mp3.SampleRate!.Value, mp3.Mp3VbrQuality!.Value));

            vm.Format = RenderFormat.Aac;
            var aac = vm.Options();
            Assert.Equal(192, aac.BitrateKbps); // AAC tops out at 192 kbps
            Assert.Null(aac.Mp3VbrQuality);
            Assert.DoesNotContain(new RenderAudioViewModel("x", [], canWriteAac: false).Formats, f => f.Value == RenderFormat.Aac);
            window.Close();
            return Task.CompletedTask;
        }, TestContext.Current.CancellationToken);
    }
}
