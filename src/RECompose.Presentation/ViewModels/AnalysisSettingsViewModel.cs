// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;
using RECompose.Core.Analysis;
using RECompose.Presentation.Mvvm;

namespace RECompose.Presentation.ViewModels;

/// <summary>One feature's row in Settings › Analysis: Off · Suggest · Apply (Off · Suggest for the ones that never apply).</summary>
public sealed class AnalysisFeatureRow(AnalysisFeature feature, string name, string applies, AnalysisSettingsViewModel owner) : ObservableObject
{
    public AnalysisFeature Feature { get; } = feature;
    public string Name { get; } = name;

    /// <summary>What Apply does, or that it never applies.</summary>
    public string Applies { get; } = applies;

    public IReadOnlyList<string> Choices { get; } = AnalysisSettings.SuggestOnly(feature) ? ["Off", "Suggest"] : ["Off", "Suggest", "Apply"];

    public string Selected
    {
        get => owner.Settings.For(Feature).ToString();
        set
        {
            if (Enum.TryParse<AnalysisMode>(value, out var mode) && mode != owner.Settings.For(Feature))
                owner.Change(owner.Settings.With(Feature, mode));
        }
    }

    internal void Refresh() => OnPropertyChanged(nameof(Selected));
}

/// <summary>Settings › Analysis (M12): the master switch, each feature's switch and the loudness target. Changes save at once.</summary>
public sealed class AnalysisSettingsViewModel : ObservableObject
{
    private readonly MainViewModel _main;

    public AnalysisSettingsViewModel(MainViewModel main)
    {
        _main = main;
        Rows =
        [
            new(AnalysisFeature.Key, "Key detection", "Apply fills the key when the file name has none.", this),
            new(AnalysisFeature.Tempo, "Tempo from the audio", "Without a click track. Apply replaces the assumed 120 BPM, 4/4.", this),
            new(AnalysisFeature.TempoMap, "Tempo changes (tempo map)", "Apply builds a tempo map when the beats drift from one tempo, from the click or the audio.", this),
            new(AnalysisFeature.Loudness, "Loudness matching", "Apply sets the song's level to the target.", this),
            new(AnalysisFeature.Trim, "Start and end trim", "Apply skips the silence before the first bar and after the last sound.", this),
            new(AnalysisFeature.Sections, "Sections without a guide", "Always a suggestion: Find from the audio in the SECTIONS tab, every section to review.", this),
            new(AnalysisFeature.TrackRoles, "Track roles from the audio", "For files whose name says nothing. Apply sets click or guide in the import review.", this),
            new(AnalysisFeature.SingerRange, "Singer range", "Always a suggestion: the lead vocal's range, and the key that fits a singer's range in the SONG tab.", this),
            new(AnalysisFeature.Transitions, "Transition suggestions", "Always a suggestion, in the transition between two songs.", this),
        ];
        ReanalyseCommand = new RelayCommand(main.ReanalyseAllSmartAsync, () => Enabled);
    }

    internal AnalysisSettings Settings => _main.AnalysisNow;

    public IReadOnlyList<AnalysisFeatureRow> Rows { get; }

    public bool Enabled
    {
        get => Settings.Enabled;
        set
        {
            if (value != Settings.Enabled)
                Change(Settings with { Enabled = value });
        }
    }

    public IReadOnlyList<string> Targets { get; } =
        Enumerable.Range(10, 14).Select(n => $"−{n.ToString(CultureInfo.InvariantCulture)} LUFS").ToList();

    public string Target
    {
        get => $"−{(-Settings.LoudnessTargetLufs).ToString("0", CultureInfo.InvariantCulture)} LUFS";
        set
        {
            if (int.TryParse(value.TrimStart('−').Split(' ')[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && -n != (int)Settings.LoudnessTargetLufs)
                Change(Settings with { LoudnessTargetLufs = -n });
        }
    }

    public RelayCommand ReanalyseCommand { get; }

    internal void Change(AnalysisSettings settings)
    {
        _main.SetAnalysisSettings(settings);
        OnPropertyChanged(nameof(Enabled));
        OnPropertyChanged(nameof(Target));
        foreach (var row in Rows)
            row.Refresh();
        ReanalyseCommand.Refresh();
    }
}
