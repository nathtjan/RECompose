// SPDX-License-Identifier: AGPL-3.0-or-later
using RECompose.Core.Sections;
using RECompose.Core.Timing;

namespace RECompose.Core.Analysis;

/// <summary>
/// Sections from the audio for a song without a guide (M12), by repetition. The chroma is averaged per bar; each
/// four-bar phrase from the first downbeat gets a letter, the same letter for a phrase that is played again (bar
/// against bar, the same chords). Runs of one letter, and two phrases that always come together, make a section; a
/// part heard again and again is the verse (the first to come back) or the chorus (the next), a part heard once is the
/// intro, the bridge or the outro by where it sits. Every section needs review; this only ever suggests.
/// </summary>
public static class StructureDetect
{
    public const int PhraseBars = 4;

    /// <summary>Bar against bar, this alike is the same phrase played again.</summary>
    private const double Alike = 0.9;

    public static List<Section> Detect(IReadOnlyList<float[]> chroma, double hopSec, TempoGrid grid, double durationSec)
    {
        var barLen = grid.BarLength;
        var first = grid.FirstDownbeatSec;
        while (first - barLen >= -1e-9)
            first -= barLen; // whole bars before the first downbeat count too
        var bars = (int)Math.Floor((durationSec - first) / barLen + 1e-9);
        if (bars < 2 * PhraseBars || hopSec <= 0)
            return [];

        var (vectors, energy) = BarChroma(chroma, hopSec, first, barLen, bars);
        var sounding = energy.Where(e => e > 0).OrderBy(e => e).ToList();
        if (sounding.Count < PhraseBars)
            return [];
        var quiet = sounding[sounding.Count / 2] * 0.02;

        // Phrases and their letters (-1 = silence).
        var phrases = new List<(int Start, int End)>();
        for (var b = 0; b < bars; b += PhraseBars)
            phrases.Add((b, Math.Min(bars, b + PhraseBars)));
        var letters = new int[phrases.Count];
        var heads = new List<int>();
        for (var p = 0; p < phrases.Count; p++)
        {
            var (start, end) = phrases[p];
            if (Enumerable.Range(start, end - start).All(b => energy[b] <= quiet))
            {
                letters[p] = -1;
                continue;
            }
            // The same phrase, or the same phrase up to three semitones up or down (a last chorus after a key change).
            var match = heads.FindIndex(h => Similarity(vectors, phrases[h], phrases[p], 0) >= Alike);
            if (match < 0)
                match = heads.FindIndex(h => Shifts.Any(s => Similarity(vectors, phrases[h], phrases[p], s) >= Alike));
            if (match < 0)
            {
                heads.Add(p);
                match = heads.Count - 1;
            }
            letters[p] = match;
        }

        var tokens = Tokens(letters);
        var names = Name(tokens);

        var result = new List<Section>();
        for (var t = 0; t < tokens.Count; t++)
        {
            if (names[t] is not { } name)
                continue;
            var start = Math.Round(first + phrases[tokens[t].First].Start * barLen, 4);
            result.Add(Section.Create(name, start, SectionOrigin.Audio) with { NeedsReview = true, Confidence = 0.5 });
        }
        return result;
    }

    private static (double[][] Vectors, double[] Energy) BarChroma(IReadOnlyList<float[]> chroma, double hopSec, double first, double barLen, int bars)
    {
        var vectors = new double[bars][];
        var energy = new double[bars];
        for (var b = 0; b < bars; b++)
        {
            var v = new double[12];
            var from = (int)Math.Ceiling((first + b * barLen) / hopSec - 1e-9);
            var to = (int)Math.Floor((first + (b + 1) * barLen) / hopSec + 1e-9);
            for (var f = Math.Max(0, from); f < Math.Min(chroma.Count, to); f++)
                for (var pc = 0; pc < 12; pc++)
                    v[pc] += chroma[f][pc];
            energy[b] = v.Sum();
            var norm = Math.Sqrt(v.Sum(x => x * x));
            vectors[b] = norm > 0 ? v.Select(x => x / norm).ToArray() : v;
        }
        return (vectors, energy);
    }

    private static readonly int[] Shifts = [1, -1, 2, -2, 3, -3];

    /// <summary>How alike two phrases are, bar against bar, with <paramref name="b"/> moved down <paramref name="shift"/> semitones.</summary>
    private static double Similarity(double[][] v, (int Start, int End) a, (int Start, int End) b, int shift)
    {
        var n = Math.Min(a.End - a.Start, b.End - b.Start);
        double sum = 0;
        for (var k = 0; k < n; k++)
            for (var pc = 0; pc < 12; pc++)
                sum += v[a.Start + k][pc] * v[b.Start + k][((pc + shift) % 12 + 12) % 12];
        return n == 0 ? 0 : sum / n;
    }

    /// <summary>A section candidate: phrases [First, First + Letters.Count) and their letters.</summary>
    private sealed record Token(int First, IReadOnlyList<int> Letters)
    {
        public string Shape => string.Join(",", Letters);
    }

    /// <summary>
    /// Runs of one letter, split to the shortest run of that letter (two choruses back to back are two choruses); then
    /// two phrases that always come together (up to eight bars), and parts heard once that follow each other, merged.
    /// </summary>
    private static List<Token> Tokens(int[] letters)
    {
        var runs = new List<(int First, int Letter, int Count)>();
        for (var p = 0; p < letters.Length; p++)
        {
            if (runs.Count > 0 && runs[^1].Letter == letters[p])
                runs[^1] = (runs[^1].First, runs[^1].Letter, runs[^1].Count + 1);
            else
                runs.Add((p, letters[p], 1));
        }

        var shortest = runs.Where(r => r.Letter >= 0).GroupBy(r => r.Letter).ToDictionary(g => g.Key, g => g.Min(r => r.Count));
        var tokens = new List<Token>();
        foreach (var (start, letter, count) in runs)
        {
            // Whole units, and what is left over as a part of its own (an outro on the chorus's last line).
            var unit = letter < 0 ? count : shortest[letter];
            for (var i = 0; i < count; i += unit)
                tokens.Add(new Token(start + i, Enumerable.Repeat(letter, Math.Min(unit, count - i)).ToList()));
        }

        for (var changed = true; changed;)
        {
            changed = false;
            var counts = tokens.GroupBy(t => t.Shape).ToDictionary(g => g.Key, g => g.Count());
            for (var i = 0; i + 1 < tokens.Count; i++)
            {
                var (a, b) = (tokens[i], tokens[i + 1]);
                if (a.Letters[0] < 0 || b.Letters[0] < 0 || a.Shape == b.Shape)
                    continue;
                var together = Pairs(tokens, a.Shape, b.Shape);
                var bothOnce = counts[a.Shape] == 1 && counts[b.Shape] == 1 && a.Letters.Count + b.Letters.Count <= 4; // up to 16 bars
                var alwaysTogether = together == counts[a.Shape] && together == counts[b.Shape] && a.Letters.Count + b.Letters.Count <= 2;
                if (!bothOnce && !alwaysTogether)
                    continue;
                tokens = Merge(tokens, a.Shape, b.Shape);
                changed = true;
                break;
            }
        }
        return tokens;
    }

    private static int Pairs(List<Token> tokens, string a, string b) =>
        Enumerable.Range(0, tokens.Count - 1).Count(i => tokens[i].Shape == a && tokens[i + 1].Shape == b);

    private static List<Token> Merge(List<Token> tokens, string a, string b)
    {
        var result = new List<Token>();
        for (var i = 0; i < tokens.Count; i++)
        {
            if (i + 1 < tokens.Count && tokens[i].Shape == a && tokens[i + 1].Shape == b)
            {
                result.Add(new Token(tokens[i].First, [.. tokens[i].Letters, .. tokens[i + 1].Letters]));
                i++;
            }
            else
                result.Add(tokens[i]);
        }
        return result;
    }

    /// <summary>Names by repetition and place; null for silence.</summary>
    private static List<string?> Name(List<Token> tokens)
    {
        var counts = tokens.GroupBy(t => t.Shape).ToDictionary(g => g.Key, g => g.Count());
        var repeated = tokens.Where(t => t.Letters[0] >= 0 && counts[t.Shape] >= 2).Select(t => t.Shape).Distinct().ToList();
        string[] repeatedNames = ["Verse", "Chorus", "Pre-Chorus", "Interlude"];
        var names = repeated.Select((shape, i) => (shape, name: i < repeatedNames.Length ? repeatedNames[i] : "Section")).ToDictionary(x => x.shape, x => x.name);

        var lastSounding = tokens.FindLastIndex(t => t.Letters[0] >= 0);
        var result = new List<string?>();
        for (var t = 0; t < tokens.Count; t++)
        {
            if (tokens[t].Letters[0] < 0)
                result.Add(null);
            else if (names.TryGetValue(tokens[t].Shape, out var name))
                result.Add(name);
            else if (result.All(n => n is null))
                result.Add("Intro");
            else if (t == lastSounding)
                result.Add("Outro");
            else
                result.Add("Bridge");
        }
        return result;
    }
}
