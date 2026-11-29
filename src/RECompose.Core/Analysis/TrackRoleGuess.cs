// SPDX-License-Identifier: AGPL-3.0-or-later
using RECompose.Core.Audio;
using RECompose.Core.Library;

namespace RECompose.Core.Analysis;

/// <summary>
/// The role of a stem whose name says nothing (M12), from its peaks and click onsets: a click is short blips on a steady
/// grid with silence between, a guide is short bursts of speech spread over a mostly silent track, anything else is
/// music. Only a suggestion for the import review.
/// </summary>
public static class TrackRoleGuess
{
    private const double Window = 0.1;
    private const float Threshold = 0.00316f; // −50 dBFS

    public static TrackRole? Guess(PeaksFile peaks, double durationSec, IReadOnlyList<ClickOnset>? onsets)
    {
        var windows = (int)(durationSec / Window);
        if (windows < 100) // ten seconds or more
            return null;

        var loud = new bool[windows];
        for (var w = 0; w < windows; w++)
        {
            var (lo, hi) = peaks.Range(w * Window, (w + 1) * Window);
            loud[w] = Math.Max(Math.Abs(lo), Math.Abs(hi)) > Threshold;
        }
        var silence = loud.Count(l => !l) / (double)windows;
        if (loud.All(l => !l))
            return null;

        // A click: at least 16 onsets, nearly all on the fitted grid, and silence between them.
        if (onsets is { Count: >= 16 } && silence >= 0.6 && ClickFit.Fit(onsets) is { } grid && grid.OnsetsUsed >= 0.9 * onsets.Count)
            return TrackRole.Click;

        // A guide: stretches of sound (joined across gaps under 0.3 s) that are short, and many of them.
        var runs = new List<double>();
        var start = -1;
        var gap = 0;
        for (var w = 0; w <= windows; w++)
        {
            if (w < windows && loud[w])
            {
                if (start < 0)
                    start = w;
                gap = 0;
            }
            else if (start >= 0 && (++gap > 3 || w == windows))
            {
                runs.Add((w - gap + 1 - start) * Window);
                start = -1;
                gap = 0;
            }
        }
        runs.Sort();
        return silence >= 0.5 && runs.Count >= 6 && runs[runs.Count / 2] <= 2.5 ? TrackRole.Guide : null;
    }

    /// <summary>"Sounds like a click" for the review row.</summary>
    public static string Hint(TrackRole role) => role switch
    {
        TrackRole.Click => "Sounds like a click",
        TrackRole.Guide => "Sounds like a guide (speech)",
        _ => "Sounds like music",
    };
}
