// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;
using RECompose.Core.Library;
using RECompose.Core.Music;
using RECompose.Core.Timing;

namespace RECompose.Core.Analysis;

/// <summary>What the SONG tab says about smart analysis, and which suggestions it offers.</summary>
public sealed record AnalysisSummary(string Line, Key? KeyToUse, TempoAnalysis? TempoToUse, TrimResult? TrimToUse = null, List<double>? MapToUse = null)
{
    public static readonly AnalysisSummary None = new(string.Empty, null, null);
}

public static class AnalysisText
{
    public static AnalysisSummary Summary(Song song, AnalysisSettings? settings)
    {
        var parts = new List<string>();
        Key? keyToUse = null;
        TempoAnalysis? tempoToUse = null;

        if (AnalysisPolicy.Runs(settings, song, AnalysisFeature.Key) && song.KeyAnalysis is { } ka && Key.TryParse(ka.Key, out var heard))
        {
            var sure = ka.NeedsReview ? "not sure" : "confident";
            switch (AnalysisPolicy.KeyField(song))
            {
                case FieldSource.Unknown:
                    parts.Add($"Key: {heard.ToDisplayString()} ({sure})");
                    keyToUse = heard;
                    break;
                case FieldSource.Detected when Key.TryParse(song.OriginalKey, out var k) && k == heard:
                    parts.Add($"Key {heard.ToDisplayString()} from the audio");
                    break;
                default:
                    if (!Key.TryParse(song.OriginalKey, out var current) || current != heard)
                    {
                        parts.Add($"Audio sounds like {heard.ToDisplayString()}");
                        keyToUse = heard;
                    }
                    break;
            }

            if (ka.SectionKeys is { Count: > 0 } changes)
                parts.Add(changes.Count == 1 ? "1 section in another key" : $"{changes.Count} sections in another key");
        }

        if (AnalysisPolicy.Runs(settings, song, AnalysisFeature.Tempo) && song.TempoAnalysis is { } ta && AnalysisPolicy.TempoField(song) != FieldSource.Click)
        {
            var tempo = $"{Format.Bpm(ta.Bpm)} BPM, {ta.BeatsPerBar}/{song.BeatUnit}";
            var other = ta.AlternativeBpm is { } alt ? $" (or {Format.Bpm(alt)})" : string.Empty;
            switch (AnalysisPolicy.TempoField(song))
            {
                case FieldSource.Assumed or FieldSource.Unknown:
                    parts.Add($"Tempo: {tempo}{other}");
                    tempoToUse = ta;
                    break;
                case FieldSource.Detected when Math.Abs(song.Bpm - ta.Bpm) < 0.05:
                    parts.Add($"{Format.Bpm(ta.Bpm)} BPM from the audio{other}");
                    break;
                default:
                    if (Math.Abs(song.Bpm - ta.Bpm) > 1)
                    {
                        parts.Add($"Audio sounds like {Format.Bpm(ta.Bpm)} BPM{other}");
                        tempoToUse = ta;
                    }
                    break;
            }
        }

        if (AnalysisPolicy.Runs(settings, song, AnalysisFeature.Loudness) && song.Loudness is { } l)
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"Loudness {l.IntegratedLufs:0.0} LUFS")
                      + (song.LoudnessOffsetDb is { } o ? $", {Db(o)} to match" : string.Empty));

        if (AnalysisPolicy.Runs(settings, song, AnalysisFeature.SingerRange) && song.VocalRange is { } vocal)
        {
            var line = $"Lead vocal {vocal.Text}";
            if (SingerRange.ParseRange(song.SingerRange) is { } singer)
                line += $" · {SingerRange.FitText(vocal, singer, Key.TryParse(song.OriginalKey, out var sk) ? sk : null)}";
            parts.Add(line);
        }

        TrimResult? trimToUse = null;
        if (AnalysisPolicy.Runs(settings, song, AnalysisFeature.Trim) && song.TrimAnalysis is { } trim)
        {
            if (trim.StartSec == song.StartSec && trim.EndSec == song.EndSec)
                parts.Add(AnalysisPolicy.TrimText(trim, "Trimmed", song.DurationSec));
            else
            {
                parts.Add(AnalysisPolicy.TrimText(trim, "Silence:", song.DurationSec));
                trimToUse = trim;
            }
        }

        List<double>? mapToUse = null;
        if (AnalysisPolicy.Runs(settings, song, AnalysisFeature.TempoMap) && song.HeardBarTimes is { Count: >= 4 } heardBars)
        {
            var range = TempoMapFit.RangeText(heardBars, song.BeatsPerBar);
            if (song.BarTimes is { } map && map.SequenceEqual(heardBars))
                parts.Add($"Tempo map, {range}");
            else
            {
                parts.Add($"Tempo changes: {range}");
                mapToUse = heardBars;
            }
        }

        return parts.Count == 0 ? AnalysisSummary.None : new AnalysisSummary(string.Join(" · ", parts), keyToUse, tempoToUse, trimToUse, mapToUse);
    }

    /// <summary>"+2.5 dB", "−3.0 dB".</summary>
    public static string Db(double db) =>
        (db < 0 ? "−" : "+") + Math.Abs(db).ToString("0.0", CultureInfo.InvariantCulture) + " dB";
}
