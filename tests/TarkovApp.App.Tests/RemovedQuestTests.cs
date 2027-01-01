using System.Text.Json;
using TarkovApp.Core.Tests;
using TarkovApp.TaskScreens;

namespace TarkovApp.App.Tests;

/// <summary>Quests the data still holds and the app takes to be gone from the game.</summary>
public sealed class RemovedQuestTests
{
    // two ids of removed-quests.json
    private const string Athlete = "5c0d0d5086f774363760aef2";
    private const string MallCop = "64e7b99017ab941a6f7bf9d7";
    private const string Afterwards = "aaaaaaaaaaaaaaaaaaaaaaab"; // invented: needs Athlete finished
    private const string HandIn = "ff0000000000000000000e01";

    private static async Task<TestApp> StartAsync(Action<FakeSession>? more = null)
    {
        var app = new TestApp();
        FakeData.ServeMore(
            app.Server,
            new(Athlete, "Athlete", [FakeData.Needs(Q.Delivery, "complete")], [FakeData.HandIn(HandIn, Q.Marker, 2)]),
            new(MallCop, "Mall Cop", [], [FakeData.Visit("ff0000000000000000000e02", "m-customs")]),
            new(Afterwards, "Afterwards", [FakeData.Needs(Athlete, "complete")], [FakeData.Visit("ff0000000000000000000e03", "m-customs")]));
        var session = Scenario.Quests(app.Game); // Delivery is finished
        more?.Invoke(session);
        await app.RestartAsync();
        return app;
    }

    private static TaskRow Shown(string name, string id, string status, int? percent) =>
        new(name, TextMatch.Matched, id, name, [], "Customs", status, percent, 0.99, false, []);

    private static async Task<bool> Unlocks(TestApp app, string quest, string other) =>
        (await app.CallAsync("quests.get", new { id = quest })).List("unlocks").Any(q => q.Text("id") == other);

    private static async Task<bool> Needed(TestApp app, string scope, string quest) =>
        (await app.CallAsync("items.needed", new { scope })).List("items")
            .SelectMany(row => row.List("sources"))
            .Any(source => source.Text("id") == quest);

    private static async Task<(string?, bool)> State(TestApp app, string id)
    {
        var row = await app.QuestAsync(id);
        return (row.Text("status"), row.Flag("removed"));
    }

    [Fact]
    public async Task It_is_marked_and_never_offered()
    {
        await using var app = await StartAsync();

        Assert.Equal(("locked", true), await State(app, MallCop)); // nothing is required of it, and still
        Assert.Equal(("locked", true), await State(app, Athlete)); // its one requirement is met
        Assert.Equal(("available", false), await State(app, Q.Supplies));
        Assert.False(await Unlocks(app, Q.Delivery, Athlete));
        Assert.True((await app.CallAsync("guide.get", new { id = Athlete })).Flag("removed"));
        Assert.False((await app.CallAsync("guide.get", new { id = Q.Supplies })).Flag("removed"));

        var set = await app.CallAsync("quests.override", new { id = MallCop, status = "available" });
        Assert.Equal("locked", set.Text("status"));
    }

    [Fact]
    public async Task It_is_neither_needed_nor_suggested()
    {
        await using var app = await StartAsync(session => session.Started("10:40:00", Afterwards));

        var suggested = (await app.CallAsync("quests.suggestions")).EnumerateArray().Select(s => s.Text("id"));
        Assert.DoesNotContain(Athlete, suggested);
        Assert.False(await Needed(app, "all", Athlete));
        Assert.False(await Needed(app, "active", Athlete));
    }

    [Fact]
    public async Task Active_in_the_logs_it_counts_like_any_other()
    {
        await using var app = await StartAsync(session => session.Started("10:40:00", Athlete));

        var row = await app.QuestAsync(Athlete);
        Assert.Equal(("active", true, "log"), (row.Text("status"), row.Flag("removed"), row.Text("source")));
        Assert.True(await Needed(app, "active", Athlete));
        Assert.True(await Unlocks(app, Q.Delivery, Athlete));
    }

    [Fact]
    public async Task The_player_can_call_it_active_or_finished()
    {
        await using var app = await StartAsync();

        await app.CallAsync("quests.override", new { id = Athlete, status = "active" });
        Assert.Equal(("active", true), await State(app, Athlete));
        Assert.True(await Needed(app, "active", Athlete));

        await app.CallAsync("quests.override", new { id = Athlete, status = "complete" });
        Assert.Equal(("complete", true), await State(app, Athlete));
        Assert.False(await Needed(app, "all", Athlete));
    }

    [Fact]
    public async Task A_screenshot_showing_it_open_makes_it_active_until_the_reading_is_discarded()
    {
        await using var app = await StartAsync();
        app.ClearEvents();
        app.TaskShot("2026-06-01 11:00:00", () => new TaskScreenResult(
            true, [Shown("Mall Cop", MallCop, "active!", 40), Shown("Athlete", Athlete, "completed", null)], []));
        await app.App.SyncAsync();
        var read = Assert.Single(app.Events("taskscreen.read"));
        Assert.Equal("pending", read.Text("state"));
        Assert.Equal(("locked", true), await State(app, MallCop));

        await app.CallAsync("taskscreen.apply", new { id = read.Text("id") });

        var row = await app.QuestAsync(MallCop);
        Assert.Equal(("active", "none"), (row.Text("status"), row.Text("source")));
        Assert.Equal(40, row.GetProperty("gameProgress").GetProperty("percent").GetDouble());
        Assert.Equal(("locked", true), await State(app, Athlete)); // not shown as open

        await app.CallAsync("taskscreen.discard", new { id = read.Text("id") });
        Assert.Equal(("locked", true), await State(app, MallCop));
    }
}
