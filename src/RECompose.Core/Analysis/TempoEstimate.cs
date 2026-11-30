// SPDX-License-Identifier: AGPL-3.0-or-later
namespace RECompose.Core.Analysis;

/// <summary>A tempo heard in the audio. <paramref name="AlternativeBpm"/> is half or double, set when it fits almost as well.</summary>
public sealed record TempoResult(double Bpm, int BeatsPerBar, double FirstDownbeatSec, double Confidence, bool NeedsReview, double? AlternativeBpm);

/// <summary>
/// Tempo, beat phase and the first downbeat from the engine's onset envelope (<c>envelope</c>, 100 frames a second):
/// a comb over the envelope's autocorrelation finds the beat period, the beats it predicts are fitted to the onsets
/// near them, and the downbeat is the beat of the bar where the kick and bass hit hardest.
/// </summary>
public static class TempoEstimate
{
    public const double Rate = 100;
    private const double MinBpm = 55, MaxBpm = 190;

    // shortcut: 3 or 4 beats per bar only; 6/8 comes out as 3/4 at the dotted-quarter pulse, or as 4/4. Add compound meters when an MD asks.
    public static TempoResult? Estimate(IReadOnlyList<float> flux, IReadOnlyList<float> low)
    {
        var o = Novelty(flux);
        if (o.Length < Rate * 8 || o.Sum() <= 1e-6)
            return null;

        var maxLag = (int)Math.Ceiling(4 * 60 * Rate / 40.0) + 2;
        var acf = Autocorrelation(Smooth(o), maxLag);
        if (acf[0] <= 0)
            return null;

        double Comb(double bpm)
        {
            var period = 60 * Rate / bpm;
            double sum = 0;
            for (var k = 1; k <= 4; k++)
                sum += Interp(acf, k * period);
            return sum / 4 / acf[0];
        }

        double best = 0, bestScore = double.MinValue;
        for (var bpm = MinBpm; bpm <= MaxBpm; bpm += 0.1)
        {
            var score = Comb(bpm) * Prior(bpm);
            if (score > bestScore)
                (best, bestScore) = (bpm, score);
        }

        var (period, firstBeat, found) = FitBeats(o, 60 * Rate / best);
        var bpmFitted = 60 * Rate / period;

        // Half or double (or a third, for an even pulse), without the prior: the MD hears which.
        double? alternative = new[] { bpmFitted * 2, bpmFitted / 2, bpmFitted * 3, bpmFitted / 3 }
            .Where(alt => alt is >= 50 and <= 200 && Comb(alt) >= 0.8 * Comb(bpmFitted))
            .Select(alt => (double?)Math.Round(alt, 2))
            .FirstOrDefault();

        var meter = Meter(o, low, period, firstBeat);
        var downbeat = FirstDownbeat(o, low, period, firstBeat, meter);
        var confidence = Math.Clamp(Comb(bpmFitted), 0, 1) * found;
        return new TempoResult(Math.Round(bpmFitted, 2), meter, Math.Round(downbeat / Rate, 3), Math.Round(confidence, 3),
            alternative is not null || found < 0.5, alternative);
    }

    /// <summary>A gentle preference for tempos near 100 BPM, so a beat and its eighths don't tie.</summary>
    private static double Prior(double bpm)
    {
        var octaves = Math.Log2(bpm / 100);
        return Math.Exp(-0.5 * octaves * octaves / (1.0 * 1.0));
    }

    /// <summary>
    /// The downbeat moved to the beat of the bar where the chords change most (chroma before against after), since the
    /// kick alone often hits one and three alike.
    /// </summary>
    public static double RefineDownbeat(IReadOnlyList<float[]> chroma, double hopSec, double bpm, int beatsPerBar, double downbeatSec)
    {
        var beat = 60 / bpm;
        var bar = beat * beatsPerBar;
        if (chroma.Count == 0 || hopSec <= 0 || beatsPerBar < 2)
            return downbeatSec;

        double[] Mean(double from, double to)
        {
            var v = new double[12];
            for (var f = Math.Max(0, (int)(from / hopSec)); f < Math.Min(chroma.Count, (int)(to / hopSec)); f++)
                for (var pc = 0; pc < 12; pc++)
                    v[pc] += chroma[f][pc];
            return v;
        }

        static double Cosine(double[] a, double[] b)
        {
            double dot = 0, na = 0, nb = 0;
            for (var i = 0; i < 12; i++)
            {
                dot += a[i] * b[i];
                na += a[i] * a[i];
                nb += b[i] * b[i];
            }
            return na <= 0 || nb <= 0 ? 1 : dot / Math.Sqrt(na * nb);
        }

        var end = chroma.Count * hopSec;
        var best = 0;
        var bestChange = double.MinValue;
        for (var k = 0; k < beatsPerBar; k++)
        {
            double change = 0;
            var n = 0;
            for (var line = downbeatSec + k * beat; line + beat <= end; line += bar)
            {
                if (line - beat < 0)
                    continue;
                change += 1 - Cosine(Mean(line - beat, line), Mean(line, line + beat));
                n++;
            }
            if (n > 0 && change / n > bestChange)
                (best, bestChange) = (k, change / n);
        }

        // The first bar line on the new phase that is not much before the music (the estimate's downbeat came no more
        // than a bar after it).
        var floor = Math.Max(0, downbeatSec - bar + beat / 4) - beat / 4;
        var moved = downbeatSec + best * beat;
        while (moved - bar >= floor)
            moved -= bar;
        return Math.Round(Math.Max(0, moved), 3);
    }

    internal static double[] NoveltyOf(IReadOnlyList<float> flux) => Novelty(flux);

    /// <summary>The envelope above its local mean (1 s window), so steady noise and level changes count for nothing.</summary>
    private static double[] Novelty(IReadOnlyList<float> flux)
    {
        var n = flux.Count;
        var prefix = new double[n + 1];
        for (var i = 0; i < n; i++)
            prefix[i + 1] = prefix[i] + flux[i];
        var o = new double[n];
        const int half = 50;
        for (var i = 0; i < n; i++)
        {
            int a = Math.Max(0, i - half), b = Math.Min(n, i + half + 1);
            o[i] = Math.Max(0, flux[i] - (prefix[b] - prefix[a]) / (b - a));
        }
        return o;
    }

    /// <summary>A 5-frame triangle, so the autocorrelation between frames is not a coin toss for sharp onsets.</summary>
    private static double[] Smooth(double[] o)
    {
        double[] w = [1, 2, 3, 2, 1];
        var s = new double[o.Length];
        for (var i = 0; i < o.Length; i++)
            for (var k = -2; k <= 2; k++)
                if (i + k >= 0 && i + k < o.Length)
                    s[i] += o[i + k] * w[k + 2] / 9;
        return s;
    }

    private static double[] Autocorrelation(double[] o, int maxLag)
    {
        var r = new double[maxLag + 1];
        for (var lag = 0; lag <= maxLag && lag < o.Length; lag++)
        {
            double sum = 0;
            for (var i = 0; i + lag < o.Length; i++)
                sum += o[i] * o[i + lag];
            r[lag] = sum / (o.Length - lag);
        }
        return r;
    }

    private static double Interp(double[] r, double lag)
    {
        var i = (int)Math.Floor(lag);
        if (i < 0 || i + 1 >= r.Length)
            return 0;
        var f = lag - i;
        return r[i] * (1 - f) + r[i + 1] * f;
    }

    /// <summary>
    /// The beat phase for the period, then the period and phase refined by a straight line through the onset nearest each
    /// predicted beat. Returns the period and the first beat in frames, and the share of beats that had an onset.
    /// </summary>
    private static (double Period, double FirstBeat, double Found) FitBeats(double[] o, double period)
    {
        double Pick(int i) => i >= 0 && i < o.Length ? o[i] : 0;

        double bestPhase = 0, bestSum = -1;
        for (var phase = 0.0; phase < period; phase += 1)
        {
            double sum = 0;
            for (var t = phase; t < o.Length; t += period)
            {
                var i = (int)Math.Round(t);
                sum += Math.Max(Pick(i), Math.Max(Pick(i - 1), Pick(i + 1)));
            }
            if (sum > bestSum)
                (bestPhase, bestSum) = (phase, sum);
        }

        var peaks = o.Where(v => v > 0).OrderBy(v => v).ToList();
        var floor = peaks.Count == 0 ? 0 : peaks[(int)(peaks.Count * 0.9)] * 0.3;
        var points = new List<(double N, double T)>();
        var beats = 0;
        for (var n = 0; bestPhase + n * period < o.Length; n++)
        {
            beats++;
            var predicted = bestPhase + n * period;
            var reach = Math.Max(2, (int)(period * 0.08));
            int at = -1;
            double top = floor;
            for (var i = (int)Math.Round(predicted) - reach; i <= (int)Math.Round(predicted) + reach; i++)
            {
                if (Pick(i) > top)
                    (at, top) = (i, Pick(i));
            }
            if (at < 0)
                continue;
            // Parabolic peak between the frames.
            double y0 = Pick(at - 1), y1 = Pick(at), y2 = Pick(at + 1);
            var denominator = y0 - 2 * y1 + y2;
            var offset = Math.Abs(denominator) > 1e-12 ? Math.Clamp(0.5 * (y0 - y2) / denominator, -0.5, 0.5) : 0;
            points.Add((n, at + offset));
        }

        if (points.Count < 8)
            return (period, bestPhase, beats == 0 ? 0 : (double)points.Count / beats);

        double meanN = points.Average(p => p.N), meanT = points.Average(p => p.T);
        double sxy = points.Sum(p => (p.N - meanN) * (p.T - meanT)), sxx = points.Sum(p => (p.N - meanN) * (p.N - meanN));
        var slope = sxy / sxx;
        var intercept = meanT - slope * meanN;
        return (slope, intercept, (double)points.Count / beats);
    }

    /// <summary>
    /// The first downbeat in frames: of the four beat positions in a bar, the one with the most low-band onset (kick and
    /// bass), at or after the first beat where the music sounds.
    /// </summary>
    private static double LowAt(IReadOnlyList<float> low, double t)
    {
        var i = (int)Math.Round(t);
        double v = 0;
        for (var j = i - 2; j <= i + 2; j++)
            if (j >= 0 && j < low.Count)
                v = Math.Max(v, low[j]);
        return v;
    }

    /// <summary>
    /// 3 or 4 beats per bar: how much one beat position stands out in the low band (the kick and bass on one) when the
    /// beats are counted in threes against fours. Four unless three is clearly stronger.
    /// </summary>
    private static int Meter(double[] o, IReadOnlyList<float> low, double period, double firstBeat)
    {
        var accents = new List<double>();
        for (var t = firstBeat; t < o.Length; t += period)
            if (t >= 0)
                accents.Add(LowAt(low, t));
        if (accents.Count < 24 || accents.Max() <= 0)
            return 4;
        var mean = accents.Average();

        double Contrast(int beats)
        {
            var sums = new double[beats];
            var counts = new int[beats];
            for (var n = 0; n < accents.Count; n++)
            {
                sums[n % beats] += accents[n];
                counts[n % beats]++;
            }
            return Enumerable.Range(0, beats).Max(p => sums[p] / Math.Max(1, counts[p])) - mean;
        }

        return Contrast(3) > 1.25 * Contrast(4) ? 3 : 4;
    }

    private static double FirstDownbeat(double[] o, IReadOnlyList<float> low, double period, double firstBeat, int beatsPerBar)
    {
        var sums = new double[beatsPerBar];
        var count = 0;
        for (var t = firstBeat; t < o.Length; t += period, count++)
            sums[count % beatsPerBar] += LowAt(low, t);
        var offset = Array.IndexOf(sums, sums.Max());

        // The music starts at the first frame with a tenth of the loudest onset.
        var loud = o.Max() * 0.1;
        var start = Array.FindIndex(o, v => v >= loud);
        var downbeat = firstBeat + offset * period;
        var bar = beatsPerBar * period;
        while (downbeat - bar >= start - period * 0.25)
            downbeat -= bar;
        while (downbeat < start - period * 0.25)
            downbeat += bar;
        return Math.Max(0, downbeat);
    }
}
