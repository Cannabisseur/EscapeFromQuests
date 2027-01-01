using TarkovApp.Core;

namespace TarkovApp.Core.Tests;

public sealed class StashTests : IDisposable
{
    private readonly FakeGame _game = new();

    public void Dispose() => _game.Dispose();

    private string Database => Path.Combine(_game.Folder, "data", "app.db");

    private static readonly DateTimeOffset Now = FakeGame.At("2026-03-01 20:00:00");

    [Fact]
    public void Counts_and_levels_survive_deleting_the_log_data()
    {
        using (var store = AppStore.Open(Database))
        {
            store.SetOwnedItem("acc", GameModes.Pve, "item", 2, 1, Now);
            store.SetHideoutLevel("acc", GameModes.Pve, "bench", 3, Now);
            store.ClearLogData();
        }

        using (var store = AppStore.Open(Database))
        {
            var stash = Stash.For(store.LoadOwned(), GameModes.Pve, "acc", null);
            Assert.Equal(new Owned(2, 1), stash.Items["item"]);
            Assert.Equal(3, stash.Hideout["bench"]);

            // Nothing may look lost while the logs are being read again and no account is known.
            Assert.Single(Stash.For(store.LoadOwned(), GameModes.Pve, null, null).Items);
        }
    }

    [Fact]
    public void Each_mode_keeps_its_own_and_a_new_value_replaces_the_old_one()
    {
        using var store = AppStore.Open(Database);
        store.SetOwnedItem(null, GameModes.Pve, "item", 5, 0, Now);
        store.SetOwnedItem(null, GameModes.Pve, "item", 0, 4, Now.AddMinutes(1));
        store.SetOwnedItem(null, GameModes.Regular, "item", 7, 7, Now);
        store.SetHideoutLevel(null, GameModes.Regular, "bench", 2, Now);

        var pve = Stash.For(store.LoadOwned(), GameModes.Pve, null, null);
        var regular = Stash.For(store.LoadOwned(), GameModes.Regular, null, null);

        Assert.Equal(new Owned(0, 4), pve.Items["item"]);
        Assert.Empty(pve.Hideout);
        Assert.Equal(new Owned(7, 7), regular.Items["item"]);
        Assert.Equal(2, regular.Hideout["bench"]);
    }

    [Fact]
    public void Another_accounts_entries_and_those_from_before_a_wipe_do_not_count()
    {
        using var store = AppStore.Open(Database);
        store.SetOwnedItem("other", GameModes.Pve, "theirs", 1, 0, Now);
        store.SetOwnedItem("", GameModes.Pve, "early", 1, 0, Now);
        store.SetOwnedItem("acc", GameModes.Pve, "item", 1, 0, Now);
        store.SetHideoutLevel("acc", GameModes.Pve, "bench", 1, Now);

        var mine = Stash.For(store.LoadOwned(), GameModes.Pve, "acc", null);
        Assert.Equal(["early", "item"], mine.Items.Keys.Order());

        var wiped = Stash.For(store.LoadOwned(), GameModes.Pve, "acc", Now.AddDays(1));
        Assert.Empty(wiped.Items);
        Assert.Empty(wiped.Hideout);
    }
}
