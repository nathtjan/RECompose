// SPDX-License-Identifier: AGPL-3.0-or-later
using RECompose.Core.Export;
using RECompose.Presentation.Mvvm;

namespace RECompose.Presentation.ViewModels;

/// <summary>One file the render can make, in its group of the list.</summary>
public sealed class RenderSourceChoice(string group, RenderSource source) : ObservableObject
{
    private bool _isChecked;

    public string Group { get; } = group;
    public RenderSource Source { get; } = source;
    public string Label => Source.Kind is RenderSourceKind.Bus or RenderSourceKind.Track ? Source.Name : Source.Label;

    public bool IsChecked
    {
        get => _isChecked;
        set => Set(ref _isChecked, value);
    }
}

/// <summary>An MP3 or AAC setting: a constant bitrate, or (MP3) a variable one at a quality.</summary>
public readonly record struct BitrateChoice(int Kbps, int? VbrQuality)
{
    public override string ToString() => VbrQuality is { } q
        ? $"Variable, V{q} (about {RenderFormats.Mp3VbrQualities.First(v => v.Quality == q).TypicalKbps} kbps)"
        : $"{Kbps} kbps";
}

/// <summary>Song › Render audio…: which files to make, how closely they follow the mixer, and the file format.</summary>
public sealed class RenderAudioViewModel : ObservableObject
{
    private Choice<RenderFormat> _format;
    private Choice<int?> _sampleRate;
    private BitrateChoice _bitrate;
    private IReadOnlyList<Choice<int?>> _sampleRates = [];
    private IReadOnlyList<BitrateChoice> _bitrates = [];
    private bool _respectMute = true, _respectSolo = true, _respectTrackVolume = true, _respectMasterVolume = true, _respectArrangementMutes = true;

    /// <param name="songRate">The song's own rate, for "As recorded".</param>
    /// <param name="canWriteAac">AAC needs the system's encoder: macOS and Windows have one.</param>
    public RenderAudioViewModel(string songTitle, IEnumerable<RenderSourceChoice> sources, int songRate = 48000, bool? canWriteAac = null)
    {
        SongTitle = songTitle;
        SongRate = songRate;
        Sources = sources.ToList();
        Sources.FirstOrDefault(s => s.Source.Kind == RenderSourceKind.Mix)?.IsChecked = true;
        var aac = canWriteAac ?? (OperatingSystem.IsMacOS() || OperatingSystem.IsWindows());
        Formats = Enum.GetValues<RenderFormat>().Where(f => aac || f != RenderFormat.Aac).Select(f => new Choice<RenderFormat>(f.Label(), f)).ToList();
        _format = Formats.First(f => f.Value == RenderFormat.Wav24);
        _sampleRate = new Choice<int?>(string.Empty, null);
        RefreshFormatChoices();
    }

    public string SongTitle { get; }
    public int SongRate { get; }
    public IReadOnlyList<RenderSourceChoice> Sources { get; }
    public IReadOnlyList<Choice<RenderFormat>> Formats { get; }

    public Choice<RenderFormat> SelectedFormat
    {
        get => _format;
        set
        {
            if (value is not null && Set(ref _format, value))
            {
                RefreshFormatChoices();
                OnPropertyChanged(nameof(Format));
                OnPropertyChanged(nameof(IsLossy));
            }
        }
    }

    public RenderFormat Format
    {
        get => _format.Value;
        set => SelectedFormat = Formats.First(f => f.Value == value);
    }

    /// <summary>MP3 and AAC show a bitrate.</summary>
    public bool IsLossy => Format.IsLossy();

    /// <summary>"As recorded" and the rates the format holds.</summary>
    public IReadOnlyList<Choice<int?>> SampleRates
    {
        get => _sampleRates;
        private set => Set(ref _sampleRates, value);
    }

    public Choice<int?> SelectedSampleRate
    {
        get => _sampleRate;
        set
        {
            if (value is not null)
                Set(ref _sampleRate, value);
        }
    }

    public IReadOnlyList<BitrateChoice> Bitrates
    {
        get => _bitrates;
        private set => Set(ref _bitrates, value);
    }

    public BitrateChoice SelectedBitrate
    {
        get => _bitrate;
        set => Set(ref _bitrate, value);
    }

    // A new format keeps the rate and bitrate when it holds them, else takes the nearest.
    private void RefreshFormatChoices()
    {
        var format = Format;
        var asRecorded = format.OutputRate(null, SongRate);
        var rates = new List<Choice<int?>> { new($"As recorded ({Khz(asRecorded)})", null) };
        rates.AddRange(format.SampleRates().Select(r => new Choice<int?>(Khz(r), r)));
        SampleRates = rates;
        int? wanted = _sampleRate.Value is { } chosen ? format.OutputRate(chosen, SongRate) : null; // the rule the render uses
        SelectedSampleRate = rates.FirstOrDefault(r => r.Value == wanted)
            ?? rates.Where(r => r.Value is not null).MinBy(r => Math.Abs(r.Value!.Value - wanted!.Value))!;

        var bitrates = format.Bitrates().Select(k => new BitrateChoice(k, null)).ToList();
        if (format == RenderFormat.Mp3)
            bitrates.AddRange(RenderFormats.Mp3VbrQualities.Select(v => new BitrateChoice(v.TypicalKbps, v.Quality)));
        Bitrates = bitrates;
        if (bitrates.Count > 0)
            SelectedBitrate = bitrates.Contains(_bitrate) ? _bitrate
                : bitrates.Where(b => b.VbrQuality is null).MinBy(b => Math.Abs(b.Kbps - (_bitrate.Kbps > 0 ? _bitrate.Kbps : format.DefaultBitrate())));
    }

    private static string Khz(int rate) => $"{(rate / 1000.0).ToString(rate % 1000 == 0 ? "0" : "0.0", System.Globalization.CultureInfo.InvariantCulture)} kHz";

    public bool RespectMute
    {
        get => _respectMute;
        set => Set(ref _respectMute, value);
    }

    public bool RespectSolo
    {
        get => _respectSolo;
        set => Set(ref _respectSolo, value);
    }

    public bool RespectTrackVolume
    {
        get => _respectTrackVolume;
        set => Set(ref _respectTrackVolume, value);
    }

    public bool RespectMasterVolume
    {
        get => _respectMasterVolume;
        set => Set(ref _respectMasterVolume, value);
    }

    public bool RespectArrangementMutes
    {
        get => _respectArrangementMutes;
        set => Set(ref _respectArrangementMutes, value);
    }

    public RenderOptions Options() => new()
    {
        Sources = Sources.Where(s => s.IsChecked).Select(s => s.Source).ToList(),
        Format = Format,
        SampleRate = SelectedSampleRate.Value,
        BitrateKbps = IsLossy ? SelectedBitrate.Kbps : Format.DefaultBitrate(),
        Mp3VbrQuality = Format == RenderFormat.Mp3 ? SelectedBitrate.VbrQuality : null,
        RespectMute = RespectMute,
        RespectSolo = RespectSolo,
        RespectTrackVolume = RespectTrackVolume,
        RespectMasterVolume = RespectMasterVolume,
        RespectArrangementMutes = RespectArrangementMutes,
    };
}
