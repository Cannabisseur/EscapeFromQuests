using System.Text.Json;

namespace TarkovApp.App.Tests;

/// <summary>A quest of the logs that the mode's list lacks comes from another mode's. The quest is made up.</summary>
public sealed class BorrowedQuestTests
{
    private const string Lent = "7e57000000000000000000aa";

    private static async Task<TestApp> StartAsync(bool started)
    {
        var app = new TestApp();
        FakeData.ServeSeason(app.Server, Lent, "Festive errand");
        var session = app.Game.Session("2026-06-01 10:00:00");
        session.Mode("10:00:01", "Pve");
        session.Select("10:00:02");
        if (started)
        {
            session.Started("10:01:00", Lent);
        }

        await app.RestartAsync();
        await app.App.SyncAsync(); // the data is there now, so the quest is looked for
        return app;
    }

    private static async Task<JsonElement?> RowAsync(TestApp app, string id) =>
        (await app.CallAsync("quests.list")).EnumerateArray()
            .Select(row => (JsonElement?)row)
            .SingleOrDefault(row => row!.Value.GetProperty("id").GetString() == id);

    private static int Asked(TestApp app) => app.Server.Requests.Count(r => r.Url.Contains("/pvp-season/", StringComparison.Ordinal));

    [Fact]
    public async Task It_is_listed_with_its_guide_and_says_where_it_is_from()
    {
        await using var app = await StartAsync(started: true);

        var row = (await RowAsync(app, Lent))!.Value;
        Assert.Equal("Festive errand", row.GetProperty("name").GetString());
        Assert.Equal("Prapor", row.GetProperty("trader").GetProperty("name").GetString());
        Assert.Equal("active", row.GetProperty("status").GetString());
        Assert.True(row.GetProperty("known").GetBoolean());
        var detail = await app.CallAsync("quests.get", new { id = Lent });
        Assert.Equal("pvp-season", detail.GetProperty("otherMode").GetString());
        var guide = await app.CallAsync("guide.get", new { id = Lent });
        Assert.Equal("pvp-season", guide.GetProperty("otherMode").GetString());
        Assert.Equal("Visit the stall", guide.GetProperty("steps")[0].GetProperty("text").GetString());
        var own = await app.CallAsync("quests.get", new { id = Q.Delivery });
        Assert.Equal(JsonValueKind.Null, own.GetProperty("otherMode").ValueKind);
    }

    [Fact]
    public async Task The_other_list_is_asked_for_once_and_not_again_at_the_next_start()
    {
        await using var app = await StartAsync(started: true);
        Assert.Equal(2, Asked(app));
        app.Server.Requests.Clear();

        await app.RestartAsync();
        await app.App.SyncAsync();

        Assert.Equal(0, Asked(app));
        Assert.Equal("Festive errand", (await RowAsync(app, Lent))!.Value.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Nothing_is_asked_when_the_logs_show_no_missing_quest()
    {
        await using var app = await StartAsync(started: false);

        Assert.Equal(0, Asked(app));
        Assert.Null(await RowAsync(app, Lent));
        Assert.Equal("There is no such quest.", await app.ErrorAsync("quests.get", new { id = Lent }));
    }
}
