// SPDX-License-Identifier: AGPL-3.0-or-later
namespace RECompose.Core.Analysis;

/// <summary>
/// Tempo maps (SEC-7, M12): the bar lines of a song whose tempo moves, from its beats. The beats come from the click
/// (its onsets) or, without one, from following the onset envelope beat by beat with a period that may drift. A map is
/// only offered when some bar is more than 3 % off the song's usual bar.
/// </summary>
public static class TempoMapFit
{
    public const double Drift = 0.03;

    /// <summary>
    /// The bar lines through the beats: every <paramref name="beatsPerBar"/>th beat from the one nearest the first
    /// downbeat, both ways. Null when the tempo holds (no bar more than 3 % off the median), or with fewer than four bars.
    /// </summary>
    public static List<double>? FromBeats(IReadOnlyList<double> beats, int beatsPerBar, double firstDownbeatSec)
    {
        if (beats.Count < 4 * beatsPerBar)
            return null;
        var d = 0;
        for (var i = 1; i < beats.Count; i++)
            if (Math.Abs(beats[i] - firstDownbeatSec) < Math.Abs(beats[d] - firstDownbeatSec))
                d = i;
        var start = d % beatsPerBar;
        var bars = new List<double>();
        for (var i = start; i < beats.Count; i += beatsPerBar)
            bars.Add(Math.Round(beats[i], 4));
        if (bars.Count < 4)
            return null;

        var lengths = bars.Zip(bars.Skip(1), (a, b) => b - a).OrderBy(l => l).ToList();
        var median = lengths[lengths.Count / 2];
        return lengths[0] < median * (1 - Drift) || lengths[^1] > median * (1 + Drift) ? bars : null;
    }

    /// <summary>
    /// The beats of the onset envelope (100 frames a second), followed from <paramref name="firstBeatSec"/> at
    /// <paramref name="bpm"/>: each beat is the strongest onset near where the last period says, and the period follows
    /// what it finds, within half and one and a half times the start.
    /// </summary>
    public static List<double> TrackBeats(IReadOnlyList<float> flux, double bpm, double firstBeatSec)
    {
        var o = TempoEstimate.NoveltyOf(flux);
        var beats = new List<double>();
        var start = 60 * TempoEstimate.Rate / bpm;
        var period = start;
        var t = firstBeatSec * TempoEstimate.Rate;
        var peaks = o.Where(v => v > 0).OrderBy(v => v).ToList();
        var floor = peaks.Count == 0 ? 0 : peaks[(int)(peaks.Count * 0.9)] * 0.3;

        while (t < o.Length)
        {
            beats.Add(t / TempoEstimate.Rate);
            var predicted = t + period;
            var reach = period * 0.15;
            int at = -1;
            double best = 0;
            for (var i = (int)Math.Ceiling(predicted - reach); i <= (int)Math.Floor(predicted + reach); i++)
            {
                if (i < 1 || i + 1 >= o.Length || o[i] <= floor)
                    continue;
                // The strongest onset, a little in favour of the predicted place.
                var score = o[i] * Math.Exp(-0.5 * Math.Pow((i - predicted) / (reach / 2), 2));
                if (score > best)
                    (at, best) = (i, score);
            }

            var next = predicted;
            if (at >= 0)
            {
                double y0 = o[at - 1], y1 = o[at], y2 = o[at + 1];
                var denominator = y0 - 2 * y1 + y2;
                next = at + (Math.Abs(denominator) > 1e-12 ? Math.Clamp(0.5 * (y0 - y2) / denominator, -0.5, 0.5) : 0);
                period = Math.Clamp(0.6 * period + 0.4 * (next - t), start * 0.5, start * 1.5);
            }
            t = next;
        }
        return beats;
    }

    /// <summary>"80 to 61 BPM": the fastest and slowest bar of a map.</summary>
    public static string RangeText(IReadOnlyList<double> bars, int beatsPerBar)
    {
        var tempos = bars.Zip(bars.Skip(1), (a, b) => 60.0 * beatsPerBar / (b - a)).ToList();
        return $"{Timing.Format.Bpm(Math.Round(tempos.Max()))} to {Timing.Format.Bpm(Math.Round(tempos.Min()))} BPM";
    }
}
