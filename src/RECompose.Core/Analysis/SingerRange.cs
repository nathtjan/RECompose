// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;
using RECompose.Core.Music;

namespace RECompose.Core.Analysis;

/// <summary>The lowest and highest notes a lead vocal sings (MIDI numbers, 60 = C4), from its pitch track (M12).</summary>
public sealed record VocalRange(int Low, int High)
{
    public string Text => $"{SingerRange.NoteName(Low)}–{SingerRange.NoteName(High)}";
}

/// <summary>
/// Singer range (M12): the lead vocal's range from the engine's <c>pitch</c> tool (the 5th to 95th percentile of the
/// confident voiced frames, so a slide or a breath doesn't count), and the key that fits a range the MD gives. Only ever
/// a suggestion.
/// </summary>
public static class SingerRange
{
    private static readonly string[] Names = ["C", "C♯", "D", "E♭", "E", "F", "F♯", "G", "A♭", "A", "B♭", "B"];

    /// <summary>"G3" (C4 is middle C, MIDI 60).</summary>
    public static string NoteName(int midi) => Names[((midi % 12) + 12) % 12] + ((midi / 12) - 1).ToString(CultureInfo.InvariantCulture);

    /// <summary>Parses "G3", "Bb2", "F#4", "E♭3"; null if not a note.</summary>
    public static int? ParseNote(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var s = text.Trim();
        var digits = s.IndexOfAny("-0123456789".ToCharArray());
        if (digits <= 0 || !int.TryParse(s[digits..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var octave) || octave is < 0 or > 8)
            return null;
        return Key.TryParse(s[..digits], out var key) && key.Mode == KeyMode.Major ? (octave + 1) * 12 + key.PitchClass : null;
    }

    /// <summary>"A2–E4", "A2-E4", "A2 to E4".</summary>
    public static VocalRange? ParseRange(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var parts = text.Replace(" to ", "–", StringComparison.OrdinalIgnoreCase).Split(['–', '-', '—'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 2 && ParseNote(parts[0]) is { } low && ParseNote(parts[1]) is { } high && high > low ? new VocalRange(low, high) : null;
    }

    /// <summary>The range of the confident voiced frames; null with less than three seconds of singing (at 50 frames a second).</summary>
    public static VocalRange? FromPitch(IReadOnlyList<float> f0, IReadOnlyList<float> confidence, double minConfidence = 0.85)
    {
        var notes = new List<double>();
        for (var i = 0; i < f0.Count && i < confidence.Count; i++)
            if (f0[i] is > 60 and < 1200 && confidence[i] >= minConfidence)
                notes.Add(69 + 12 * Math.Log2(f0[i] / 440.0));
        if (notes.Count < 150)
            return null;
        notes.Sort();
        var low = (int)Math.Round(notes[(int)(notes.Count * 0.05)]);
        var high = (int)Math.Round(notes[(int)(notes.Count * 0.95)]);
        return new VocalRange(low, high);
    }

    /// <summary>
    /// The smallest key move (−6 to +6 semitones) that puts the song's range inside the singer's, sung where it is or an
    /// octave down or up (a man leading a song a woman recorded); when none fits, the one that leaves the least outside,
    /// the lower of two equal ones.
    /// </summary>
    public static int FitOffset(VocalRange song, VocalRange singer)
    {
        var best = 0;
        var bestOutside = int.MaxValue;
        foreach (var s in Enumerable.Range(-6, 13).OrderBy(Math.Abs).ThenBy(s => s))
        {
            var outside = new[] { -12, 0, 12 }.Min(octave =>
                Math.Max(0, singer.Low - (song.Low + s + octave)) + Math.Max(0, song.High + s + octave - singer.High));
            if (outside < bestOutside)
                (best, bestOutside) = (s, outside);
        }
        return best;
    }

    /// <summary>"For A2–E4: D (−5)", or "For A2–E4: the song's key fits".</summary>
    public static string FitText(VocalRange song, VocalRange singer, Key? songKey)
    {
        var offset = FitOffset(song, singer);
        if (offset == 0)
            return $"For {singer.Text}: the song's key fits";
        var move = offset > 0 ? $"+{offset}" : $"−{-offset}";
        return songKey is { } k ? $"For {singer.Text}: {k.Transpose(offset).ToDisplayString()} ({move})" : $"For {singer.Text}: {move} semitones";
    }
}
