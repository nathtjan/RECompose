// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using System.Text.Json.Nodes;
using RECompose.Core.Persistence;

namespace RECompose.Core.Library;

/// <summary>One step's change to a song, applied to the song as it is now (undo and redo).</summary>
public static class SongChange
{
    /// <summary>
    /// <paramref name="current"/> with every field that differs between <paramref name="from"/> and <paramref name="to"/>
    /// taken from <paramref name="to"/>. Fields the step did not touch keep what they have now.
    /// </summary>
    public static Song Apply(Song current, Song from, Song to)
    {
        if (ReferenceEquals(current, from))
            return to; // nothing was saved since

        var result = Fields(current);
        var before = Fields(from);
        var after = Fields(to);
        foreach (var name in before.Select(f => f.Key).Union(after.Select(f => f.Key)))
        {
            if (!JsonNode.DeepEquals(before[name], after[name]))
                result[name] = after[name]?.DeepClone();
        }

        return result.Deserialize(RecomposeJsonContext.Default.Song)!.Normalized() with { UpdatedAt = DateTimeOffset.UtcNow };
    }

    private static JsonObject Fields(Song song) => JsonSerializer.SerializeToNode(song, RecomposeJsonContext.Default.Song)!.AsObject();
}
