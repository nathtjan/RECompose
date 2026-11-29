// SPDX-License-Identifier: AGPL-3.0-or-later
using RECompose.Core.Audio;
using RECompose.Core.Timing;

namespace RECompose.Core.Analysis;

/// <summary>Where a song's sound starts and ends; null for a side with too little silence to be worth trimming.</summary>
public sealed record TrimResult(double? StartSec, double? EndSec);

/// <summary>
/// Start and end trim (M12) from the peaks the app already has: the start is the bar line at or before the first
/// sound (a pickup keeps a little air), the end is a second after the last sound. Every track counts, the click and the
/// guide too, so a count-in is never cut.
/// </summary>
public static class Trim
{
    /// <summary>−50 dBFS: quieter than this is silence.</summary>
    public const float Threshold = 0.00316f;

    public const double MinStartSilenceSec = 1.0;
    public const double MinEndSilenceSec = 2.0;
    public const double DecaySec = 1.0;
    private const double Window = 0.01;

    public static TrimResult? Find(IReadOnlyList<PeaksFile> peaks, TempoGrid grid, double durationSec)
    {
        if (peaks.Count == 0 || durationSec <= 0)
            return null;

        bool Sounds(double t) => peaks.Any(p =>
        {
            var (lo, hi) = p.Range(t, t + Window);
            return Math.Max(Math.Abs(lo), Math.Abs(hi)) > Threshold;
        });

        double? first = null, last = null;
        for (var t = 0.0; t < durationSec; t += Window)
            if (Sounds(t))
            {
                first = t;
                break;
            }
        if (first is null)
            return null; // all silence: nothing to trim to
        for (var t = durationSec - Window; t >= first; t -= Window)
            if (Sounds(t))
            {
                last = t + Window;
                break;
            }

        // The bar line at or before the first sound; before the first downbeat (a pickup) a quarter second of air.
        var start = first.Value >= grid.FirstDownbeatSec
            ? grid.FirstDownbeatSec + Math.Floor((first.Value - grid.FirstDownbeatSec) / grid.BarLength + 1e-9) * grid.BarLength
            : first.Value - 0.25;
        start = Math.Max(0, start);
        var end = Math.Min(durationSec, (last ?? durationSec) + DecaySec);

        double? s = start >= MinStartSilenceSec ? Math.Round(start, 3) : null;
        double? e = durationSec - end >= MinEndSilenceSec ? Math.Round(end, 3) : null;
        return s is null && e is null ? null : new TrimResult(s, e);
    }
}
