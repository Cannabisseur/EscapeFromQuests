using System.Text.Json;
using TarkovApp.Core.Tests;
using TarkovApp.Data.Tests;
using TarkovApp.TaskScreens;

namespace TarkovApp.App.Tests;

public sealed class ItemTests
{
    private const string Gather = "bbbbbbbbbbbbbbbbbbbbbbb1";
    private const string Later = "bbbbbbbbbbbbbbbbbbbbbbb2";
    private const string BearKit = "bbbbbbbbbbbbbbbbbbbbbbb3";
    private const string UsecKit = "bbbbbbbbbbbbbbbbbbbbbbb4";
    private const string Hand = "ee0000000000000000000a01";
    private const string Lock = "ee0000000000000000000a02";
    private const string Key = "key-1";
    private const string Bolt = "bolt";

    /// <summary>The usual fake server with hand-ins and hideout requirements of its own, the same in both modes.</summary>
    private static FakeServer Server()
    {
        var server = FakeData.Server();
        object Quest(string id, string faction, params object[] objectives) => new
        {
            id,
            name = id + " name",
            normalizedName = id,
            trader = Ids.Trader,
            factionName = faction,
            objectives,
        };
        object Give(string id, string item, int count, bool fir = false) =>
            new { id, type = "giveItem", description = id, count, items = new[] { item }, foundInRaid = fir };

        var tasks = JsonSerializer.Serialize(new
        {
            data = new
            {
                tasks = new Dictionary<string, object>
                {
                    [Gather] = Quest(
                        Gather, "Any",
                        Give(Hand, Bolt, 5, fir: true),
                        new { id = Lock, type = "visit", description = Lock, requiredKeys = new[] { new[] { Key } } },
                        Give("ee0000000000000000000a03", Q.Money, 7000),
                        new { id = "ee0000000000000000000a04", type = "mark", description = "m", count = 2, markerItem = Q.Marker }),
                    [Later] = Quest(Later, "Any", Give("ee0000000000000000000a05", Bolt, 1)),
                    [BearKit] = Quest(BearKit, "BEAR", Give("ee0000000000000000000a06", Bolt, 2)),
                    [UsecKit] = Quest(UsecKit, "USEC", Give("ee0000000000000000000a07", Bolt, 3)),
                },
            },
        });
        var words = JsonSerializer.Serialize(new
        {
            data = new Dictionary<string, string>
            {
                [Gather + " name"] = "Gather",
                [Later + " name"] = "Later",
                [BearKit + " name"] = "Kit",
                [UsecKit + " name"] = "Kit",
            },
        });
        object Level(int level, params object[] items) => new { level, itemRequirements = items };
        object Needs(string item, int count, bool fir = false) =>
            new { item, count, attributes = new { foundInRaid = fir } };
        var hideout = JsonSerializer.Serialize(new
        {
            data = new Dictionary<string, object>
            {
                ["h1"] = new
                {
                    id = "h1",
                    name = "h1 Name",
                    normalizedName = "workbench",
                    imageLink = "https://assets.tarkov.dev/station-workbench.png",
                    levels = new[] { Level(1, Needs(Bolt, 10)), Level(2, Needs(Bolt, 20, fir: true), Needs(Q.Money, 100)) },
                },
            },
        });
        var names = JsonSerializer.Serialize(new
        {
            data = new Dictionary<string, string> { ["bolt Name"] = "Bolts", ["key-1 Name"] = "Dorm key" },
        });

        foreach (var mode in new[] { "pve", "regular" })
        {
            server.Serve($"https://json.tarkov.dev/{mode}/tasks", tasks, "W/\"items-tasks\"");
            server.Serve($"https://json.tarkov.dev/{mode}/tasks_en", words, "W/\"items-words\"");
            server.Serve($"https://json.tarkov.dev/{mode}/hideout", hideout, "W/\"items-hideout\"");
            server.Serve($"https://json.tarkov.dev/{mode}/items_en", names, "W/\"items-names\"");
        }

        return server;
    }

    private static async Task<TestApp> StartAsync(Action<FakeSession>? more = null)
    {
        var app = new TestApp { Server = Server() };
        var session = app.Game.Session("2026-06-01 10:00:00");
        session.Mode("10:00:01", "Pve");
        session.Select("10:00:02");
        session.Started("10:01:00", Gather);
        more?.Invoke(session);
        await app.RestartAsync();
        return app;
    }

    private static Task<JsonElement> NeededAsync(TestApp app, string scope = "active") =>
        app.CallAsync("items.needed", new { scope });

    private static JsonElement Row(JsonElement lists, string list, string id) =>
        lists.List(list).Single(row => row.GetProperty("item").Text("id") == id);

    private static (int Need, int NeedFir, int Have, int HaveFir) Counts(JsonElement row) =>
        (row.Number("need"), row.Number("needFir"), row.Number("have"), row.Number("haveFir"));

    [Fact]
    public async Task An_objective_a_Tasks_screenshot_shows_as_done_is_not_needed_any_more()
    {
        await using var app = await StartAsync();
        var bolts = Row(await NeededAsync(app), "items", Bolt);
        Assert.Equal((15, 5), (bolts.Number("need"), bolts.Number("needFir")));

        app.ClearEvents();
        app.TaskShot("2026-06-01 11:00:00", () => new TaskScreenResult(
            true,
            [
                new TaskRow(
                    "Gather", TextMatch.Matched, Gather, "Gather", [], "Customs", "active!", 25, 0.99, true,
                    [new ObjectiveLine(Hand, TextMatch.Matched, Hand, true, 0.99)]),
            ],
            []));
        await app.App.SyncAsync();
        await app.CallAsync("taskscreen.apply", new { id = Assert.Single(app.Events("taskscreen.read")).Text("id") });

        Assert.NotEmpty(app.Events("items.changed"));
        bolts = Row(await NeededAsync(app), "items", Bolt);
        Assert.Equal((10, 0), (bolts.Number("need"), bolts.Number("needFir")));
    }

    [Fact]
    public async Task What_to_bring_follows_the_open_steps_of_a_map_and_what_is_owned()
    {
        await using var app = await StartAsync();
        Task<JsonElement> BringAsync() => app.CallAsync("maps.bring", new { map = "customs" });

        var bring = await BringAsync();
        var line = Assert.Single(bring.List("lines"));
        Assert.Equal((Gather, "Gather", "mark", 2), (line.Text("questId"), line.Text("questName"), line.Text("type"), line.Number("count")));
        Assert.Equal(Q.Marker, Assert.Single(line.List("items")).Text("id"));
        Assert.False(bring.GetProperty("owned").TryGetProperty(Q.Marker, out _));

        await app.CallAsync("items.setHave", new { id = Q.Marker, have = 1, haveFir = 0 });
        Assert.Equal(1, (await BringAsync()).GetProperty("owned").GetProperty(Q.Marker).Number("have"));

        await app.CallAsync("objectives.set", new { questId = Gather, objectiveId = "ee0000000000000000000a04", done = true });
        Assert.Empty((await BringAsync()).List("lines"));
        Assert.Equal("There is no such map.", await app.ErrorAsync("maps.bring", new { map = "nowhere" }));
    }

    [Fact]
    public async Task Open_quests_and_next_levels_or_everything_that_is_left()
    {
        await using var app = await StartAsync();

        var active = await NeededAsync(app);
        var bolts = Row(active, "items", Bolt);
        Assert.Equal((15, 5, 0, 0), Counts(bolts));
        Assert.Equal("Bolts", bolts.GetProperty("item").Text("name"));
        Assert.Equal(
            [("quest", Gather, "Gather", 5, true), ("hideout", "h1", "Workbench level 1", 10, false)],
            bolts.List("sources").Select(s => (s.Text("kind")!, s.Text("id")!, s.Text("name")!, s.Number("count"), s.Flag("foundInRaid"))));
        Assert.Equal(7000, Row(active, "currency", Q.Money).Number("need"));
        Assert.Equal(2, Row(active, "intoRaid", Q.Marker).Number("need"));
        Assert.Equal(1, Row(active, "keys", Key).Number("need"));
        Assert.Empty(active.List("choices"));

        var all = await NeededAsync(app, "all");
        // Gather 5, Later 1, the larger of the two factions' kits 3, both levels 30
        Assert.Equal((39, 25, 0, 0), Counts(Row(all, "items", Bolt)));
        Assert.Contains("Kit (BEAR)", Row(all, "items", Bolt).List("sources").Select(s => s.Text("name")));
        Assert.True(all.IsNull("faction"));
        Assert.Equal(7100, Row(all, "currency", Q.Money).Number("need"));
    }

    [Fact]
    public async Task The_factions_the_logs_show_decide_which_quests_count()
    {
        await using var app = await StartAsync(session => session.Started("10:02:00", UsecKit));

        var all = await NeededAsync(app, "all");

        Assert.Equal("USEC", all.Text("faction"));
        Assert.Equal(39, Row(all, "items", Bolt).Number("need"));
        Assert.DoesNotContain("Kit (BEAR)", Row(all, "items", Bolt).List("sources").Select(s => s.Text("name")));
        Assert.Contains("Kit", Row(all, "items", Bolt).List("sources").Select(s => s.Text("name")));
    }

    [Fact]
    public async Task Ticks_and_built_levels_lower_the_need_and_finished_quests_drop_out()
    {
        await using var app = await StartAsync();

        await app.CallAsync("objectives.set", new { questId = Gather, objectiveId = Hand, done = false, count = 2 });
        await app.CallAsync("objectives.set", new { questId = Gather, objectiveId = Lock, done = true, count = (int?)null });
        var ticked = await NeededAsync(app);
        Assert.Equal((13, 3, 0, 0), Counts(Row(ticked, "items", Bolt)));
        Assert.Empty(ticked.List("keys"));

        var stations = await app.CallAsync("hideout.set", new { id = "h1", level = 1 });
        var bench = Assert.Single(stations.EnumerateArray());
        Assert.Equal(
            ("Workbench", 1, 0, 2),
            (bench.Text("name"), bench.Number("level"), bench.Number("minLevel"), bench.Number("maxLevel")));
        Assert.Equal("https://assets.tarkov.dev/station-workbench.png", bench.Text("imageUrl"));
        Assert.Equal((23, 23, 0, 0), Counts(Row(await NeededAsync(app), "items", Bolt)));

        await app.CallAsync("quests.override", new { id = Gather, status = "complete" });
        Assert.Equal((20, 20, 0, 0), Counts(Row(await NeededAsync(app), "items", Bolt)));
    }

    [Fact]
    public async Task Owned_counts_stay_through_a_restart_and_each_mode_has_its_own()
    {
        await using var app = await StartAsync();

        var row = await app.CallAsync("items.setHave", new { id = Bolt, have = 4, haveFir = 2 });
        Assert.Equal((4, 2), (row.Number("have"), row.Number("haveFir")));
        await app.CallAsync("hideout.set", new { id = "h1", level = 2 });

        await app.RestartAsync();
        Assert.Equal((5, 5, 4, 2), Counts(Row(await NeededAsync(app), "items", Bolt)));
        Assert.Equal(2, (await app.CallAsync("hideout.list")).EnumerateArray().Single().Number("level"));

        await app.CallAsync("settings.set", new { key = "mode", value = "regular" });
        var regular = await NeededAsync(app, "all");
        Assert.Equal((0, 0), (Row(regular, "items", Bolt).Number("have"), Row(regular, "items", Bolt).Number("haveFir")));
        Assert.Equal(0, (await app.CallAsync("hideout.list")).EnumerateArray().Single().Number("level"));
        await app.CallAsync("items.setHave", new { id = Bolt, have = 9, haveFir = 0 });

        await app.CallAsync("settings.set", new { key = "mode", value = "pve" });
        Assert.Equal(4, Row(await NeededAsync(app), "items", Bolt).Number("have"));
    }

    [Fact]
    public async Task Changes_are_announced()
    {
        await using var app = await StartAsync();

        app.ClearEvents();
        await app.CallAsync("items.setHave", new { id = Bolt, have = 1, haveFir = 0 });
        Assert.Single(app.Events("items.changed"));

        app.ClearEvents();
        await app.CallAsync("hideout.set", new { id = "h1", level = 1 });
        Assert.Single(app.Events("items.changed"));

        app.ClearEvents();
        await app.CallAsync("objectives.set", new { questId = Gather, objectiveId = Hand, done = true, count = (int?)null });
        Assert.Single(app.Events("items.changed"));
    }

    [Fact]
    public async Task Bad_requests_are_refused_with_a_reason()
    {
        await using var app = await StartAsync();

        Assert.Equal("There is no such scope.", await app.ErrorAsync("items.needed", new { scope = "some" }));
        Assert.Equal("There is no such item.", await app.ErrorAsync("items.setHave", new { id = "nothing", have = 1, haveFir = 0 }));
        Assert.StartsWith("\"have\" must be", await app.ErrorAsync("items.setHave", new { id = Bolt, have = -1, haveFir = 0 }));
        Assert.StartsWith("\"haveFir\" must be", await app.ErrorAsync("items.setHave", new { id = Bolt, have = 1 }));
        Assert.Equal("There is no such station.", await app.ErrorAsync("hideout.set", new { id = "h9", level = 1 }));
        Assert.Equal("That station has no such level.", await app.ErrorAsync("hideout.set", new { id = "h1", level = 3 }));
    }
}
