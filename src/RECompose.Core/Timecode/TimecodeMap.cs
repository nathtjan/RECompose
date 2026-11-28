// SPDX-License-Identifier: AGPL-3.0-or-later
using RECompose.Core.Planning;

namespace RECompose.Core.Timecode;

/// <summary>What timecode counts: a place in the recording (a vamp repeats it, a skip jumps it), or the time heard.</summary>
public enum TimecodeFollows
{
    AsWritten,
    AsHeard,
}

/// <summary>At a changed tempo: timecode runs at the changed speed, or at normal speed and is relocated at each section.</summary>
public enum TimecodeTempoMode
{
    FollowTempo,
    Normal,
}

public enum TimecodeServiceTiming
{
    EachSongFromItsOwnStart,
    Continuous,
}

/// <summary>
/// Frames from <see cref="StartFrame"/> at plan time <see cref="PlanStart"/>, <see cref="FramesPerPlanSec"/> more per plan second
/// until <see cref="PlanEnd"/>. <see cref="Locate"/>: the start is not where the previous piece ended (a jump, a repeat).
/// </summary>
public readonly record struct TimecodePiece(double PlanStart, double PlanEnd, double StartFrame, double FramesPerPlanSec, bool Locate)
{
    public double FrameAt(double planSec) => StartFrame + (planSec - PlanStart) * FramesPerPlanSec;
}

/// <summary>Plan time to timecode (M11). Pure: the engine only renders what this says; drop-frame labelling stays in <see cref="Smpte"/>.</summary>
public static class TimecodeMap
{
    private const double JoinFrames = 0.5;

    /// <summary>The pieces for a plan. <c>songStartFrame</c> is the counter at source time 0 (as written) or plan time 0 (as heard): the song's offset.</summary>
    public static IReadOnlyList<TimecodePiece> Build(SongPlan plan, TimecodeRate rate, TimecodeFollows follows, TimecodeTempoMode tempoMode, long songStartFrame, bool relocateOnJump = true)
    {
        var fps = Smpte.Fps(rate);
        var heard = follows == TimecodeFollows.AsHeard;
        // Plan time is in source-second units: a plan second lasts 1/tf real seconds.
        var perPlanSec = heard || tempoMode == TimecodeTempoMode.Normal ? fps / plan.TempoFactor : fps;

        var items = plan.Items.Where(i => i.Length > 0).ToList();
        var starts = new double?[items.Count];
        for (var i = 0; i < items.Count; i++)
            starts[i] = heard ? songStartFrame + items[i].PlanStart / plan.TempoFactor * fps
                : items[i].HasSource ? songStartFrame + items[i].SrcStart * fps
                : null;
        if (!heard)
        {
            // Count-ins, clicks and pads have no place in the recording: they lead into the next item that has one, else carry on.
            for (var i = items.Count - 1; i >= 0; i--)
                if (starts[i] is null)
                    starts[i] = i + 1 < items.Count && starts[i + 1] is { } next ? next - items[i].Length * perPlanSec : null;
            for (var i = 0; i < items.Count; i++)
                starts[i] ??= i > 0 ? starts[i - 1] + items[i - 1].Length * perPlanSec : songStartFrame;
        }

        var pieces = new List<TimecodePiece>();
        for (var i = 0; i < items.Count; i++)
        {
            var start = starts[i]!.Value;
            var planStart = items[i].PlanStart;
            if (start < 0)
            {
                // A count-in before 00:00:00:00: no timecode until the counter reaches 0, so bar 1 does not jump back.
                planStart -= start / perPlanSec;
                start = 0;
                if (planStart >= items[i].PlanEnd)
                    continue;
            }

            if (!relocateOnJump && pieces.Count > 0)
                start = pieces[^1].FrameAt(planStart); // keep counting from where it was
            var continuous = pieces.Count > 0 && Math.Abs(pieces[^1].FrameAt(planStart) - start) < JoinFrames;
            if (continuous && Math.Abs(pieces[^1].FramesPerPlanSec - perPlanSec) < 1e-9)
                pieces[^1] = pieces[^1] with { PlanEnd = items[i].PlanEnd };
            else
                pieces.Add(new TimecodePiece(planStart, items[i].PlanEnd, start, perPlanSec, Locate: pieces.Count > 0 && !continuous));
        }

        return pieces;
    }

    /// <summary>The counter at a plan time; null past the plan or in an empty one.</summary>
    public static double? FrameAt(IReadOnlyList<TimecodePiece> pieces, double planSec)
    {
        for (var i = pieces.Count - 1; i >= 0; i--)
            if (planSec >= pieces[i].PlanStart - 1e-9)
                return pieces[i].FrameAt(planSec);
        return null;
    }

    /// <summary>The first plan second at or after <paramref name="notBeforePlanSec"/> where the counter reaches <paramref name="frame"/> (a locate from a desk); null when the plan never does.</summary>
    public static double? PlanAt(IReadOnlyList<TimecodePiece> pieces, double frame, double notBeforePlanSec = 0)
    {
        double? first = null;
        foreach (var piece in pieces)
        {
            if (piece.FramesPerPlanSec <= 0)
                continue;
            var plan = piece.PlanStart + (frame - piece.StartFrame) / piece.FramesPerPlanSec;
            if (plan < piece.PlanStart - 1e-9 || plan > piece.PlanEnd + 1e-9)
                continue;
            first ??= plan;
            if (plan >= notBeforePlanSec - 1e-9)
                return plan;
        }

        return first;
    }

    /// <summary>
    /// Where each song of a service starts: its own offset when it has one, else one spacing after the previous song's start
    /// (each from its own start) or right after the previous song's length (continuous).
    /// </summary>
    public static long[] Starts(TimecodeRate rate, TimecodeServiceTiming timing, long serviceStart, long spacing, IReadOnlyList<(long? Offset, double DurationSec)> songs)
    {
        var starts = new long[songs.Count];
        var next = serviceStart;
        for (var i = 0; i < songs.Count; i++)
        {
            starts[i] = songs[i].Offset ?? next;
            next = timing == TimecodeServiceTiming.Continuous
                ? starts[i] + (long)Math.Ceiling(songs[i].DurationSec * Smpte.Fps(rate))
                : serviceStart + (i + 1) * spacing;
        }

        return starts;
    }
}
