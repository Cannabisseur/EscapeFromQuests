using TarkovApp.Core;

namespace TarkovApp.Core.Tests;

public sealed class StatsStoreTests : IDisposable
{
    private readonly FakeGame _game = new();
    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "stores", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        _game.Dispose();
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, true);
        }
    }

    private AppStore Open() => AppStore.Open(Path.Combine(_folder, "app.db"));

    [Fact]
    public void Imported_profiles_stay_when_the_logs_are_read_again_and_after_a_restart()
    {
        var at = new DateTimeOffset(2026, 5, 1, 10, 0, 0, TimeSpan.FromHours(2));
        using (var store = Open())
        {
            store.SaveProfile(new StoredProfile("a", "account", "pve", at, at.AddHours(1), "{}"));
            store.SaveProfile(new StoredProfile("b", "account", "regular", at, at, "{}"));
            store.ClearLogData();
            store.RemoveProfile("b");
        }

        using var again = Open();
        Assert.Equal(new StoredProfile("a", "account", "pve", at, at.AddHours(1), "{}"), Assert.Single(again.LoadProfiles()));
    }

    [Fact]
    public void A_profile_file_account_is_hashed_as_the_logs_one()
    {
        var session = _game.Session("2026-03-01 18:00:00");
        session.Mode("18:00:01", "Pve");
        session.Select("18:00:02");
        using var store = Open();
        store.Import(store.CreateLogReader(FakeGame.Zone), _game.Folder);

        var selected = Assert.Single(store.LoadEvents().OfType<AccountSelected>());

        Assert.Equal(selected.Account, store.AccountHash(Ids.Account));
        Assert.NotEqual(selected.Account, store.AccountHash(Ids.OtherAccount));
    }

    [Theory]
    [InlineData("1.4.0.0.1")] // "PrepareSelectedProfileLocally"
    [InlineData("0.16.1.0.1")] // "SelectProfile", and other file names
    public void The_account_number_is_the_latest_one_asked_for(string version)
    {
        var old = _game.Session("2026-01-01 10:00:00", version);
        old.Select("10:00:01", Ids.OtherAccount);
        var latest = _game.Session("2026-03-01 18:00:00", version);
        latest.Select("18:00:01", Ids.Account);
        latest.Select("18:30:00", Ids.Account);

        Assert.Equal(Ids.Account, AccountNumber.Find(_game.Folder, _ => true));
        Assert.Equal(Ids.OtherAccount, AccountNumber.Find(_game.Folder, number => number == Ids.OtherAccount));
        Assert.Null(AccountNumber.Find(_game.Folder, _ => false));
        Assert.Null(AccountNumber.Find(Path.Combine(_game.Folder, "nothing"), _ => true));
    }
}
