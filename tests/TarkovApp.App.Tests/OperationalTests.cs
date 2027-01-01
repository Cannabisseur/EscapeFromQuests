using System.Globalization;
using System.Text.Json;
using TarkovApp.Core.Tests;

namespace TarkovApp.App.Tests;

public sealed class OperationalTests
{
    // the test clock says 1 June 2026, 12:30
    private static void TwoDailies(FakeGame game)
    {
        var old = game.Session("2026-05-20 10:00:00");
        old.Mode("10:00:01", "Pve");
        old.Select("10:00:02");
        old.Quest("10:05:00", Ids.Daily, 12, repeatable: true);
        old.Finished("10:06:00", Ids.QuestA); // an ordinary quest is not counted

        var recent = game.Session("2026-05-31 18:00:00");
        recent.Mode("18:00:01", "Regular");
        recent.Select("18:00:02", profile: Ids.PvpPmc);
        recent.Quest("18:05:00", Ids.Daily, 12, repeatable: true); // the other mode's
        recent.Mode("19:00:00", "Pve");
        recent.Select("19:00:02");
        recent.Quest("19:05:00", Ids.Daily, 12, repeatable: true);
    }

    private static DateTimeOffset Time(JsonElement element, string name) =>
        DateTimeOffset.Parse(element.Text(name)!, CultureInfo.InvariantCulture);

    [Fact]
    public async Task Completions_are_counted_per_trader_and_listed_newest_first()
    {
        await using var app = await TestApp.StartAsync(TwoDailies);

        var result = await app.CallAsync("operational.get");

        Assert.Equal(2, result.Number("total"));
        Assert.Equal(JsonValueKind.Null, result.GetProperty("resetAt").ValueKind);
        var trader = Assert.Single(result.List("traders"));
        Assert.Equal(Ids.Trader, trader.GetProperty("trader").Text("id"));
        Assert.Equal(2, trader.Number("total"));
        Assert.Equal(1, trader.Number("lastWeek"));
        Assert.Equal(FakeGame.At("2026-05-31 19:05:00"), Time(trader, "lastAt"));
        Assert.Equal(
            [FakeGame.At("2026-05-31 19:05:00"), FakeGame.At("2026-05-20 10:05:00")],
            result.List("recent").Select(completion => Time(completion, "at")));
    }

    [Fact]
    public async Task A_completion_is_news_and_a_new_character_starts_again()
    {
        await using var app = await TestApp.StartAsync(TwoDailies);
        app.ClearEvents();

        var next = app.Game.Session("2026-06-01 11:00:00");
        next.Mode("11:00:01", "Pve");
        next.Select("11:00:02");
        next.Quest("11:05:00", Ids.Daily, 12, repeatable: true);
        await app.App.SyncAsync();

        await app.EventAsync("quests.changed");
        Assert.Equal(3, (await app.CallAsync("operational.get")).Number("total"));

        var wiped = app.Game.Session("2026-06-01 12:00:00");
        wiped.Mode("12:00:01", "Pve");
        wiped.Create("12:00:02");
        wiped.Select("12:00:05");
        await app.App.SyncAsync();

        var after = await app.CallAsync("operational.get");
        Assert.Equal(0, after.Number("total"));
        Assert.Empty(after.List("recent"));
        Assert.Equal(FakeGame.At("2026-06-01 12:00:02"), Time(after, "resetAt"));
    }
}
