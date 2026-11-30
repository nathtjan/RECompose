// SPDX-License-Identifier: AGPL-3.0-or-later
using RECompose.Core.Music;

namespace RECompose.Core.Analysis;

/// <summary>A key heard in the audio, with how sure the detector is.</summary>
public sealed record KeyResult(Key Key, double Confidence, bool NeedsReview, Key RunnerUp);

/// <summary>
/// The key of a stretch of music from its chroma (the engine's <c>chroma</c> tool, 0.1 s frames): the summed pitch-class
/// profile against the Krumhansl and Temperley key profiles in all 24 keys.
/// </summary>
public static class KeyDetect
{
    public const double HopSec = 0.1;

    private static readonly double[] KrumhanslMajor = [6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88];
    private static readonly double[] KrumhanslMinor = [6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17];
    private static readonly double[] TemperleyMajor = [0.748, 0.060, 0.488, 0.082, 0.670, 0.460, 0.096, 0.715, 0.104, 0.366, 0.057, 0.400];
    private static readonly double[] TemperleyMinor = [0.712, 0.084, 0.474, 0.618, 0.049, 0.460, 0.105, 0.747, 0.404, 0.067, 0.133, 0.330];

    /// <summary>The key of frames [from, to); null when they are silent.</summary>
    public static KeyResult? Detect(IReadOnlyList<float[]> chroma, int from = 0, int to = int.MaxValue)
    {
        if (Scores(chroma, from, to) is not { } scores)
            return null;
        var (best, score) = scores[0];
        var margin = score - scores[1].Score;
        var confidence = Math.Clamp(score, 0, 1) * Math.Clamp(margin * 10, 0, 1);
        return new KeyResult(best, Math.Round(confidence, 3), score < 0.6 || margin < 0.04, scores[1].Key);
    }

    /// <summary>All 24 keys scored against frames [from, to), best first; null when they are silent.</summary>
    private static List<(Key Key, double Score)>? Scores(IReadOnlyList<float[]> chroma, int from, int to)
    {
        var profile = new double[12];
        var frames = 0;
        for (var f = Math.Max(0, from); f < Math.Min(to, chroma.Count); f++)
        {
            var frame = chroma[f];
            var loudest = frame.Max();
            if (loudest < 1e-3)
                continue;
            // Each frame counts the same, whatever its level.
            for (var pc = 0; pc < 12; pc++)
                profile[pc] += frame[pc] / loudest;
            frames++;
        }
        if (frames == 0)
            return null;

        var scores = new List<(Key Key, double Score)>(24);
        for (var tonic = 0; tonic < 12; tonic++)
        {
            scores.Add((new Key(tonic, KeyMode.Major), (Correlate(profile, KrumhanslMajor, tonic) + Correlate(profile, TemperleyMajor, tonic)) / 2));
            scores.Add((new Key(tonic, KeyMode.Minor), (Correlate(profile, KrumhanslMinor, tonic) + Correlate(profile, TemperleyMinor, tonic)) / 2));
        }
        scores.Sort((a, b) => b.Score.CompareTo(a.Score));
        return scores;
    }

    /// <summary>
    /// The sections, given as source-time spans, that are clearly in another key than <paramref name="songKey"/>: a key
    /// change. Sections shorter than 8 seconds or without a confident key are left out.
    /// </summary>
    public static Dictionary<string, Key> SectionKeys(IReadOnlyList<float[]> chroma, IEnumerable<(string Id, double StartSec, double EndSec)> sections, Key songKey)
    {
        var keys = new Dictionary<string, Key>();
        foreach (var (id, start, end) in sections)
        {
            if (end - start < 8 || Scores(chroma, (int)(start / HopSec), (int)(end / HopSec)) is not { } scores)
                continue;
            var (best, score) = scores[0];
            if (best == songKey || score < 0.6)
                continue;
            // A few bars on the IV, V, ii or vi chord sound like their own key; a real key change wins clearly over the
            // song's key, and by much more when its chord is one of the song's own.
            var margin = score - scores.First(s => s.Key == songKey).Score;
            if (margin >= (Diatonic(best, songKey) ? 0.3 : 0.1))
                keys[id] = best;
        }
        return keys;
    }

    /// <summary>True when the tonic chord of <paramref name="key"/> is built from the notes of <paramref name="song"/>'s scale.</summary>
    private static bool Diatonic(Key key, Key song)
    {
        int[] scale = song.Mode == KeyMode.Major ? [0, 2, 4, 5, 7, 9, 11] : [0, 2, 3, 5, 7, 8, 10];
        int[] chord = [0, key.Mode == KeyMode.Major ? 4 : 3, 7];
        return chord.All(n => scale.Contains(((key.PitchClass + n - song.PitchClass) % 12 + 12) % 12));
    }

    /// <summary>Pearson correlation of the profile with the key profile rotated to <paramref name="tonic"/>.</summary>
    private static double Correlate(double[] profile, double[] template, int tonic)
    {
        double meanP = profile.Average(), meanT = template.Average();
        double num = 0, dp = 0, dt = 0;
        for (var pc = 0; pc < 12; pc++)
        {
            var p = profile[(pc + tonic) % 12] - meanP;
            var t = template[pc] - meanT;
            num += p * t;
            dp += p * p;
            dt += t * t;
        }
        return dp <= 0 || dt <= 0 ? 0 : num / Math.Sqrt(dp * dt);
    }
}
