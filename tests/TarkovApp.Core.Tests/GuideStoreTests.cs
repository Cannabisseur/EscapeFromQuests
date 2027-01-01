using TarkovApp.Core;

namespace TarkovApp.Core.Tests;

public sealed class GuideStoreTests : IDisposable
{
    private readonly FakeGame _game = new();

    public void Dispose() => _game.Dispose();

    private string Database => Path.Combine(_game.Folder, "data", "app.db");

    [Fact]
    public void What_the_player_keeps_stays_when_the_logs_are_read_again()
    {
        var at = new DateTimeOffset(2026, 6, 1, 12, 10, 0, TimeSpan.Zero);
        var spot = new StoredSpot("s1", "account", "pve", "quest", "objective", "customs", 1.5, -2, 30, at, at.AddMinutes(1));
        var note = new StoredNote("account", "pve", "quest", "", "the north door");
        var picture = new StoredPicture("p1", "account", "pve", "quest", "objective", null, at);
        using (var store = AppStore.Open(Database))
        {
            store.SaveSpot(spot);
            store.SetNote(new StoredNote("", "pve", "quest", "", "before the account was known"));
            store.SetNote(note); // takes its place
            store.AddPicture(picture);
            store.ClearLogData();
        }

        using var again = AppStore.Open(Database);
        Assert.Equal(spot, Assert.Single(again.LoadSpots()));
        Assert.Equal(note, Assert.Single(again.LoadNotes()));
        Assert.Equal(picture, Assert.Single(again.LoadPictures()));
        again.RemoveSpot("s1");
        again.SetNote(note with { Text = "" });
        again.RemovePicture("p1");
        Assert.Empty(again.LoadSpots());
        Assert.Empty(again.LoadNotes());
        Assert.Empty(again.LoadPictures());
    }
}
