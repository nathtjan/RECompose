// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;

namespace RECompose.Core.Timing;

/// <summary>
/// A constant-tempo grid (SEC-1). It sits behind <see cref="ITempoGrid"/> so tempo maps
/// can replace it later (SEC-7).
/// </summary>
public interface ITempoGrid
{
    double TimeToBeat(double seconds);
    double BeatToTime(double beat);
    int BeatsPerBar { get; }
}

public readonly record struct TempoGrid(double Bpm, int BeatsPerBar, double FirstDownbeatSec) : ITempoGrid
{
    /// <summary>
    /// A tempo map (SEC-7, M12): the time of every bar line, ascending, the one at <see cref="FirstDownbeatSec"/> among
    /// them. Null is one tempo, <see cref="Bpm"/>, throughout. Beats split a bar evenly; before the first bar line and after
    /// the last the first and last bar lengths carry on.
    /// </summary>
    public IReadOnlyList<double>? Bars { get; init; }

    /// <summary>The nominal beat and bar: the song's tempo, or with a map the tempo the song starts at.</summary>
    public double BeatLength => 60.0 / (Bpm > 0 ? Bpm : 120);
    public double BarLength => BeatLength * Math.Max(1, BeatsPerBar);

    public bool IsMapped => Bars is { Count: >= 2 };

    private int Bpb => Math.Max(1, BeatsPerBar);

    /// <summary>The bar line index (fractional) at a time in the map.</summary>
    private double MapPosition(double seconds)
    {
        var bars = Bars!;
        if (seconds <= bars[0])
            return (seconds - bars[0]) / (bars[1] - bars[0]);
        if (seconds >= bars[^1])
            return bars.Count - 1 + (seconds - bars[^1]) / (bars[^1] - bars[^2]);
        int lo = 0, hi = bars.Count - 1;
        while (hi - lo > 1)
        {
            var mid = (lo + hi) / 2;
            if (bars[mid] <= seconds)
                lo = mid;
            else
                hi = mid;
        }
        return lo + (seconds - bars[lo]) / (bars[lo + 1] - bars[lo]);
    }

    /// <summary>The time at a fractional bar line index in the map.</summary>
    private double MapTime(double position)
    {
        var bars = Bars!;
        if (position <= 0)
            return bars[0] + position * (bars[1] - bars[0]);
        if (position >= bars.Count - 1)
            return bars[^1] + (position - (bars.Count - 1)) * (bars[^1] - bars[^2]);
        var i = (int)Math.Floor(position);
        return bars[i] + (position - i) * (bars[i + 1] - bars[i]);
    }

    /// <summary>Bars since the first downbeat, fractional (negative before it).</summary>
    public double TimeToBar(double seconds) =>
        IsMapped ? MapPosition(seconds) - MapPosition(FirstDownbeatSec) : (seconds - FirstDownbeatSec) / BarLength;

    /// <summary>The time a fractional bar count from the first downbeat falls at.</summary>
    public double BarCountToTime(double bars) =>
        IsMapped ? MapTime(bars + MapPosition(FirstDownbeatSec)) : FirstDownbeatSec + bars * BarLength;

    /// <summary>Beats since the first downbeat (negative before it).</summary>
    public double TimeToBeat(double seconds) => TimeToBar(seconds) * Bpb;

    public double BeatToTime(double beat) => BarCountToTime(beat / Bpb);

    public double BarToTime(int bar) => BarCountToTime(bar - 1);

    /// <summary>The length of the bar that holds <paramref name="seconds"/>.</summary>
    public double BarLengthAt(double seconds)
    {
        if (!IsMapped)
            return BarLength;
        var bar = Math.Floor(TimeToBar(seconds) + 1e-9);
        return BarCountToTime(bar + 1) - BarCountToTime(bar);
    }

    public double BeatLengthAt(double seconds) => BarLengthAt(seconds) / Bpb;

    /// <summary>The tempo at <paramref name="seconds"/>.</summary>
    public double BpmAt(double seconds) => 60.0 / BeatLengthAt(seconds);

    /// <summary>The bar line nearest to <paramref name="seconds"/>, never before 0 (sections start on bar lines, DM-20).</summary>
    public double NearestBarTime(double seconds)
    {
        var index = Math.Round(TimeToBar(seconds));
        var time = BarCountToTime(index);
        while (time < -1e-9)
            time = BarCountToTime(++index);
        return Math.Max(0, time);
    }

    /// <summary>The beat nearest to <paramref name="seconds"/>, never before 0 (Alt-drag for pickups, SEC-50).</summary>
    public double NearestBeatTime(double seconds)
    {
        var index = Math.Round(TimeToBeat(seconds));
        var time = BeatToTime(index);
        while (time < -1e-9)
            time = BeatToTime(++index);
        return Math.Max(0, time);
    }

    /// <summary>The first bar line after <paramref name="seconds"/>, allowing <paramref name="spillBeats"/> of overrun past a bar line.</summary>
    public double BarLineAfter(double seconds, double spillBeats = 0)
    {
        var position = TimeToBar(seconds) - spillBeats / Bpb;
        var index = Math.Ceiling(position - 1e-9);
        var time = BarCountToTime(index);
        while (time < -1e-9)
            time = BarCountToTime(++index);
        return time;
    }

    /// <summary>The same grid with bar 1 at <paramref name="origin"/> (song bars count from the first section, PB-32).</summary>
    public TempoGrid WithOrigin(double origin) => this with { FirstDownbeatSec = origin };

    public bool Equals(TempoGrid other) =>
        Bpm.Equals(other.Bpm) && BeatsPerBar == other.BeatsPerBar && FirstDownbeatSec.Equals(other.FirstDownbeatSec)
        && (ReferenceEquals(Bars, other.Bars) || (Bars is not null && other.Bars is not null && Bars.SequenceEqual(other.Bars)));

    public override int GetHashCode() => HashCode.Combine(Bpm, BeatsPerBar, FirstDownbeatSec, Bars?.Count ?? 0);
}

/// <summary>Number formatting shared by the readouts and the UI.</summary>
public static class Format
{
    /// <summary>A typed number, such as "72.5". "NaN" and "Infinity" are refused: they cannot be saved.</summary>
    public static bool TryNumber(string? text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    /// <summary>"72" when within 0.05 of an integer (SEC-1), else "72.5".</summary>
    public static string Bpm(double bpm) =>
        Math.Abs(bpm - Math.Round(bpm)) < 0.05
            ? Math.Round(bpm).ToString("0", CultureInfo.InvariantCulture)
            : bpm.ToString("0.0", CultureInfo.InvariantCulture);

    /// <summary>"M:SS", truncating to whole seconds.</summary>
    public static string Clock(double seconds)
    {
        if (double.IsNaN(seconds) || seconds < 0)
            seconds = 0;
        var whole = (long)Math.Floor(seconds + 1e-6);
        return $"{whole / 60}:{whole % 60:00}";
    }
}
