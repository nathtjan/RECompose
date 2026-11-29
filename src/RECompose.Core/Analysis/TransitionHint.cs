// SPDX-License-Identifier: AGPL-3.0-or-later
using RECompose.Core.Library;
using RECompose.Core.Music;
using RECompose.Core.Sections;
using RECompose.Core.Services;
using RECompose.Core.Timing;

namespace RECompose.Core.Analysis;

/// <summary>A transition that fits the keys and tempos either side, and why. Only ever a suggestion (M12).</summary>
public sealed record TransitionHint(Transition Transition, string Reason, double NextBpm)
{
    /// <summary>"Segue: same key and tempo (G, 72 BPM)", "Pad in A · click 72: …".</summary>
    public string Text => $"{ServiceText.Chip(Transition, null, NextBpm)}: {Reason}";
}

public static class TransitionHints
{
    /// <summary>Tempos this close (2 %) count as the same.</summary>
    public const double SameTempo = 0.02;

    /// <summary>The key heard at the end of an entry: its last section's key (or the song's), moved by the entry's key.</summary>
    public static Key? EndKey(Song song, ServiceEntry entry) => KeyAt(song, entry, last: true);

    /// <summary>The key heard at the start of an entry.</summary>
    public static Key? StartKey(Song song, ServiceEntry entry) => KeyAt(song, entry, last: false);

    private static Key? KeyAt(Song song, ServiceEntry entry, bool last)
    {
        var songKey = Key.TryParse(song.OriginalKey, out var k) ? k : (Key?)null;
        var sorted = SectionList.Sorted(song.Sections);
        var section = last ? sorted.LastOrDefault() : sorted.FirstOrDefault();
        var key = section is null ? songKey : SectionList.KeyOf(section, songKey);
        return key?.Transpose(entry.KeyOffset);
    }

    /// <summary>
    /// What fits between two entries: a segue for the same key and tempo, a pad for the same key at another tempo, a
    /// crossfade between close keys (a fifth apart, or relative major and minor), and a pad in the next key otherwise.
    /// Null when either key is unknown.
    /// </summary>
    public static TransitionHint? Suggest(Song song, ServiceEntry entry, Song next, ServiceEntry nextEntry)
    {
        if (EndKey(song, entry) is not { } from || StartKey(next, nextEntry) is not { } to)
            return null;

        var bpmFrom = song.Bpm * entry.TempoFactor;
        var bpmTo = next.Bpm * nextEntry.TempoFactor;
        var sameTempo = Math.Abs(bpmFrom - bpmTo) <= SameTempo * Math.Max(bpmFrom, bpmTo);
        var tempos = sameTempo ? $"{Format.Bpm(bpmTo)} BPM" : $"{Format.Bpm(bpmFrom)} to {Format.Bpm(bpmTo)} BPM";
        var pad = new Transition { Type = TransitionType.Pad, PadKey = to.Mode == KeyMode.Major ? to.ToString() : new Key(to.PitchClass).ToString() };

        if (from == to)
        {
            return sameTempo
                ? new TransitionHint(new Transition { Type = TransitionType.Segue }, $"same key and tempo ({to.ToDisplayString()}, {tempos})", bpmTo)
                : new TransitionHint(pad, $"same key, tempo {tempos}", bpmTo);
        }

        var up = ((to.PitchClass - from.PitchClass) % 12 + 12) % 12;
        var relative = from.Mode != to.Mode && Signature(from) == Signature(to);
        if (relative || (from.Mode == to.Mode && up is 5 or 7))
            return new TransitionHint(new Transition { Type = TransitionType.Crossfade, CrossfadeSec = 6 },
                $"close keys ({from.ToDisplayString()} to {to.ToDisplayString()}), {tempos}", bpmTo);

        var step = Math.Min(up, 12 - up);
        return new TransitionHint(pad, step <= 2
            ? $"{from.ToDisplayString()} to {to.ToDisplayString()} is {(step == 1 ? "a half step" : "a whole step")}; a pad in the new key carries the change"
            : $"{from.ToDisplayString()} to {to.ToDisplayString()}; a pad in the new key covers the change", bpmTo);
    }

    /// <summary>The major key with the same key signature (A minor → C).</summary>
    private static int Signature(Key key) => key.Mode == KeyMode.Minor ? (key.PitchClass + 3) % 12 : key.PitchClass;
}
