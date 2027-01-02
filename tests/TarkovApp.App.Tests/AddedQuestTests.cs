using System.Text.Json;
using TarkovApp.Core.Tests;
using TarkovApp.Data;
using TarkovApp.Data.Tests;
using TarkovApp.TaskScreens;

namespace TarkovApp.App.Tests;

/// <summary>The quests of added-quests.json, and the names of old-quests.json.</summary>
public sealed class AddedQuestTests
{
    private const string HonestReview = "6a764077161e4b45b101566e"; // added
    private const string FogOfWar = "6a7637fed31fb1191903fc07"; // added, of an event without a known end
    private const string HiddenRoute = "6ac3bc49f3f4480654003d7a"; // of an event with a known end
    private const string LoseTheTail = "6a76422ae432ba0a190a7fe4";
    private const string Halloween = "6aba40a15ef26da1360746b8"; // a name only, of a past event
    private const string Stylish = "5dc53acb86f77469c740c893"; // a name only, gone from the game

    // the app with the added quests switched on, over logs that started these quests
    private static async Task<TestApp> StartAsync(params string[] started)
    {
        var app = new TestApp
        {
            Configure = o => o with { DataOptions = new TarkovDataOptions { MinimumCounts = FakeServer.Options.MinimumCounts } },
        };
        var session = Scenario.Quests(app.Game);
        for (var i = 0; i < started.Length; i++)
        {
            session.Started($"10:4{i}:00", started[i]);
        }

        await app.RestartAsync();
        return app;
    }

    private static async Task<(string?, string?, bool)> State(TestApp app, string id)
    {
        var row = await app.QuestAsync(id);
        return (row.Text("status"), row.Text("source"), row.Flag("eventOver"));
    }

    [Fact]
    public async Task An_added_quest_is_a_quest_like_any_other()
    {
        await using var app = await StartAsync(HonestReview);

        var row = await app.QuestAsync(HonestReview);
        Assert.Equal(("Honest Review", "active"), (row.Text("name"), row.Text("status")));
        Assert.Equal((true, true, false), (row.Flag("known"), row.Flag("fromGuides"), row.Flag("eventOver")));

        var guide = await app.CallAsync("guide.get", new { id = HonestReview });
        Assert.Equal(5, guide.List("steps").Count);
        Assert.All(guide.List("steps"), step => Assert.Equal(("guides", true), (step.Text("source"), step.Flag("confirmed"))));
        Assert.Contains("tarkov.dev does not list this quest", guide.Text("missing"));

        var first = guide.List("steps")[0].Text("objectiveId");
        await app.CallAsync("objectives.set", new { questId = HonestReview, objectiveId = first, done = true });
        Assert.True((await app.CallAsync("guide.get", new { id = HonestReview })).List("steps")[0].Flag("done"));

        Assert.Equal("The app already has this quest's name.",
            await app.ErrorAsync("quests.name", new { id = HonestReview, name = "Something else" }));
        Assert.Equal("The app already has this quest's name.",
            await app.ErrorAsync("quests.name", new { id = Halloween, name = "Something else" }));
    }

    [Fact]
    public async Task A_quest_of_a_past_event_is_not_active_by_an_old_message()
    {
        await using var app = await StartAsync(HiddenRoute, Halloween);

        Assert.Equal(("locked", "log", true), await State(app, HiddenRoute));
        Assert.Equal(("locked", "log", true), await State(app, Halloween));
        var named = await app.QuestAsync(Halloween);
        Assert.Equal(("Halloween: Rumors", false, true), (named.Text("name"), named.Flag("known"), named.Flag("oldName")));
        Assert.Equal(
            "Its event is over. tarkov.dev does not list this quest, so there are no steps for it.",
            (await app.CallAsync("guide.get", new { id = Halloween })).Text("missing"));
        Assert.StartsWith("Its event is over.", (await app.CallAsync("guide.get", new { id = HiddenRoute })).Text("missing"));

        // set by hand it is active again, and still says that the event is over
        var row = await app.CallAsync("quests.override", new { id = Halloween, status = "active" });
        Assert.Equal(("active", "manual"), (row.Text("status"), row.Text("source")));
        Assert.True(row.Flag("eventOver"));
    }

    [Fact]
    public async Task A_quest_of_an_event_without_a_known_end_stays_active()
    {
        await using var app = await StartAsync(FogOfWar);

        Assert.Equal(("active", "log", false), await State(app, FogOfWar));
        Assert.True((await app.QuestAsync(FogOfWar)).Flag("eventEndUnknown"));
        Assert.StartsWith("This is an event quest, and the event may be over.",
            (await app.CallAsync("guide.get", new { id = FogOfWar })).Text("missing"));

        // one the logs do not speak of is not offered
        Assert.Equal(("locked", "none", false), await State(app, LoseTheTail));
    }

    [Fact]
    public async Task A_screenshot_since_the_event_ended_shows_it_open_after_all()
    {
        await using var app = await StartAsync(Halloween);
        app.Clock.Now = FakeGame.At("2027-01-05 12:00:00");

        app.ClearEvents();
        app.TaskShot("2027-01-05 11:00:00", () => new TaskScreenResult(
            true,
            [new TaskRow("Halloween: Rumors", TextMatch.Matched, Halloween, "Halloween: Rumors", [], "Customs", "active!", 40, 0.99, false, [])],
            []));
        await app.App.SyncAsync();
        var read = Assert.Single(app.Events("taskscreen.read"));
        Assert.Contains(app.KnownQuests, q => q.Id == Halloween);
        await app.CallAsync("taskscreen.apply", new { id = read.Text("id") });

        Assert.Equal(("active", "log", false), await State(app, Halloween));
    }

    [Fact]
    public async Task A_screenshot_read_before_the_quest_was_known_still_says_how_far_it_is()
    {
        await using var app = await StartAsync(HonestReview);
        app.Clock.Now = FakeGame.At("2027-01-05 12:00:00");

        app.ClearEvents();
        app.TaskShot("2027-01-05 11:00:00", () => new TaskScreenResult(
            true, [new TaskRow("Honest Review", TextMatch.Unknown, null, null, [], "Lighthouse", "active!", 80, 0.99, false, [])], []));
        await app.App.SyncAsync();
        await app.CallAsync("taskscreen.apply", new { id = Assert.Single(app.Events("taskscreen.read")).Text("id") });

        Assert.Equal(80, (await app.QuestAsync(HonestReview)).GetProperty("gameProgress").GetProperty("percent").GetInt32());
    }

    [Fact]
    public async Task A_quest_gone_from_the_game_has_its_name_and_counts_while_active()
    {
        await using var app = await StartAsync(Stylish);

        var row = await app.QuestAsync(Stylish);
        Assert.Equal(("The Stylish One", "active"), (row.Text("name"), row.Text("status")));
        Assert.Equal((false, true, true, false), (row.Flag("known"), row.Flag("oldName"), row.Flag("removed"), row.Flag("eventOver")));
        var unknown = await app.QuestAsync(Q.Unknown);
        Assert.Equal(("Unknown quest", false), (unknown.Text("name"), unknown.Flag("oldName")));
    }

    [SavedDataFact]
    public async Task Their_items_are_needed_except_those_of_past_events()
    {
        await using var app = new TestApp
        {
            Server = SavedData.Server(),
            Configure = o => o with { DataOptions = new TarkovDataOptions { MinimumCounts = FakeServer.Options.MinimumCounts } },
        };
        await app.RestartAsync();

        var lists = await app.CallAsync("items.needed", new { scope = "all" });
        var sources = lists.List("items").Concat(lists.List("intoRaid"))
            .SelectMany(row => row.List("sources"))
            .Select(source => source.Text("name"))
            .ToHashSet();
        Assert.Contains("Suspicious Med History", sources); // a hand-in
        Assert.Contains("Strategic Reserve - Expedition", sources); // things to bring into a raid
        Assert.DoesNotContain("Number Temporarily Unavailable", sources); // of an event that is over
    }
}
