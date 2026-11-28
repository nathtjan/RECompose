// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;

namespace RECompose.Core.Timecode;

public enum TimecodeRate
{
    Fps24,
    Fps25,
    Fps2997Drop,
    Fps2997,
    Fps30,
}

/// <summary>
/// Frame counts and their HH:MM:SS:FF labels. A "frame" here is the counter that goes up one per frame; drop-frame only
/// changes the label (SMPTE 12M), so the engine counts frames and Core does the labelling.
/// </summary>
public static class Smpte
{
    public static int Nominal(TimecodeRate rate) => rate switch
    {
        TimecodeRate.Fps24 => 24,
        TimecodeRate.Fps25 => 25,
        _ => 30,
    };

    /// <summary>Frames per real second.</summary>
    public static double Fps(TimecodeRate rate) => rate switch
    {
        TimecodeRate.Fps24 => 24,
        TimecodeRate.Fps25 => 25,
        TimecodeRate.Fps2997Drop or TimecodeRate.Fps2997 => 30000.0 / 1001,
        _ => 30,
    };

    public static bool IsDrop(TimecodeRate rate) => rate == TimecodeRate.Fps2997Drop;

    public static string DisplayName(TimecodeRate rate) => rate switch
    {
        TimecodeRate.Fps24 => "24",
        TimecodeRate.Fps25 => "25",
        TimecodeRate.Fps2997Drop => "29.97 drop-frame",
        TimecodeRate.Fps2997 => "29.97",
        _ => "30",
    };

    public static string Format(long frames, TimecodeRate rate)
    {
        frames = Math.Max(0, frames);
        var nominal = Nominal(rate);
        if (IsDrop(rate))
        {
            // 2 labels are skipped at every minute except each tenth: 17982 frames per 10 minutes, 1798 in a dropping minute.
            var tenMinutes = frames / 17982;
            var rest = frames % 17982;
            frames += 18 * tenMinutes + (rest < 2 ? 0 : 2 * ((rest - 2) / 1798));
        }

        var f = (int)(frames % nominal);
        var totalSeconds = frames / nominal;
        var s = (int)(totalSeconds % 60);
        var m = (int)(totalSeconds / 60 % 60);
        var h = (int)(totalSeconds / 3600);
        return string.Create(CultureInfo.InvariantCulture, $"{h:00}:{m:00}:{s:00}{(IsDrop(rate) ? ';' : ':')}{f:00}");
    }

    /// <summary>"01:00:00:00" (or ";" before the frames, or "." as well) to a frame count; null when it is not a valid label at that rate.</summary>
    public static long? Parse(string? text, TimecodeRate rate)
    {
        if (text is null)
            return null;
        var parts = text.Trim().Split(':', ';', '.');
        if (parts.Length != 4 || !parts.All(p => p.Length is > 0 and <= 2 && p.All(char.IsAsciiDigit)))
            return null;
        var v = parts.Select(p => int.Parse(p, CultureInfo.InvariantCulture)).ToArray();
        var nominal = Nominal(rate);
        if (v[1] > 59 || v[2] > 59 || v[3] >= nominal)
            return null;
        if (IsDrop(rate) && v[2] == 0 && v[3] < 2 && v[1] % 10 != 0)
            return null; // that label does not exist
        var minutes = v[0] * 60L + v[1];
        var frames = ((minutes * 60) + v[2]) * nominal + v[3];
        if (IsDrop(rate))
            frames -= 2 * (minutes - minutes / 10);
        return frames;
    }

    /// <summary>A frame count at another rate's label (the same wall-clock time label), for keeping a start when the rate changes.</summary>
    public static long Convert(long frames, TimecodeRate from, TimecodeRate to) =>
        Parse(Format(frames, from), to) ?? Parse(Format(frames, from)[..^2] + "00", to) ?? 0;
}
