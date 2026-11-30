// SPDX-License-Identifier: AGPL-3.0-or-later
using RECompose.Core.Library;
using RECompose.Core.Persistence;
using RECompose.Core.Sections;

namespace RECompose.Core.Tests.Persistence;

// What is left when a data file is damaged, and undo's field by field change.
public sealed class RecoveryFromDamageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rec-damage-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) // Windows: a file still open
        {
        }
    }

    private static Song MakeSong(string id) => new()
    {
        Id = id,
        Title = id,
        Source = new SongSource { Path = "x" },
        OriginalKey = "C",
        Sections = [Section.Create("Verse 1", 0, SectionOrigin.Manual)],
        Tracks = [new Track { Id = "t0", Name = "Keys", File = "k.wav" }],
    };

    [Theory]
    [InlineData(null)]
    [InlineData("{ not json")]
    [InlineData("{ \"songs\": null }")]
    public void The_library_is_made_again_from_the_songs_when_its_index_cannot_be_used(string? index)
    {
        var store = new DataStore(_root);
        store.SaveSong(MakeSong("a"));
        store.SaveSong(MakeSong("b"));
        if (index is not null)
            File.WriteAllText(Path.Combine(_root, "library.json"), index);

        Assert.Equal(["a", "b"], store.LoadLibrary().Songs.Select(s => s.Id).Order());
        Assert.Equal(2, store.LoadLibrary().Songs.Count); // and again, once the damaged file has been set aside
    }

    [Fact]
    public void The_pad_library_is_complete_only_when_present_and_never_set_aside_as_damaged()
    {
        var store = new DataStore(_root);
        Assert.False(store.PadLibraryComplete);
        store.SavePads(new PadLibrary());
        Assert.True(store.PadLibraryComplete);

        File.WriteAllText(Path.Combine(_root, "padsets.json"), "{ not json");
        store.LoadPads();
        store.SavePads(new PadLibrary()); // a new library does not name the damaged one's files
        Assert.False(store.PadLibraryComplete);
    }

    [Fact]
    public void A_step_changes_only_its_own_fields_on_the_song_as_it_is_now()
    {
        var before = MakeSong("a");
        var after = before with { Title = "Renamed", OriginalKey = null };
        var now = after with { Notes = "added since" };

        var undone = SongChange.Apply(now, after, before);

        Assert.Equal(("a", "C", "added since"), (undone.Title, undone.OriginalKey, undone.Notes));
        Assert.Equal(before.Tracks, undone.Tracks);
        Assert.Same(before, SongChange.Apply(after, after, before)); // nothing since: exactly the earlier song
    }
}
