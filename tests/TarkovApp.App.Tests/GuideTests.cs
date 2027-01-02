using System.Text.Json;
using System.Text.Json.Nodes;
using TarkovApp.Core.Tests;

namespace TarkovApp.App.Tests;

public sealed class GuideTests
{
    private static Task<TestApp> StartAsync() => TestApp.StartAsync(game => Scenario.Quests(game));

    private static async Task<JsonElement> GuideAsync(TestApp app, string id) =>
        await app.CallAsync("guide.get", new { id });

    // Delivery active, and an online PMC raid on Customs from 12:06 (now is 12:30). Its visit has no place in
    // this data, as many objectives have none.
    private static async Task<TestApp> StartInRaidAsync()
    {
        const string Tasks = "https://json.tarkov.dev/pve/tasks";
        var app = new TestApp();
        using (var http = new HttpClient(app.Server, disposeHandler: false))
        {
            var tasks = JsonNode.Parse(await http.GetStringAsync(Tasks))!;
            tasks["data"]!["tasks"]![Q.Delivery]!["objectives"]![2]!.AsObject().Remove("zones");
            app.Server.Serve(Tasks, tasks.ToJsonString(), "W/\"no-zone\"");
        }

        var session = Scenario.Menu(app.Game);
        session.Started("12:01:00", Q.Delivery);
        session.Enter("12:05:00", "12:06:00", "bigmap", "SHORT1");
        await app.RestartAsync();
        return app;
    }

    private static async Task<JsonElement> ShootAsync(TestApp app, string at, double x, double z)
    {
        app.ClearEvents();
        app.Screenshot(at, x, z);
        await app.App.SyncAsync();
        return app.Events("spot.offer").SingleOrDefault();
    }

    private static async Task<string> NewestShotAsync(TestApp app, string? objective = null)
    {
        var shots = objective is null
            ? await app.CallAsync("guide.screenshots")
            : await app.CallAsync("guide.screenshots", new { questId = Q.Delivery, objectiveId = objective });
        return shots.EnumerateArray().First().Text("id")!;
    }

    private static JsonElement[] MinePins(JsonElement map) => [.. map.List("pins").Where(p => p.Flag("mine"))];

    private static JsonElement Step(JsonElement guide, string objective) =>
        guide.List("steps").Single(s => s.Text("objectiveId") == objective);

    [Fact]
    public async Task A_guide_and_the_quest_details_say_how_the_quest_fails_and_what_a_step_counts()
    {
        const string Tasks = "https://json.tarkov.dev/pve/tasks";
        await using var app = new TestApp();
        using (var http = new HttpClient(app.Server, disposeHandler: false))
        {
            var tasks = JsonNode.Parse(await http.GetStringAsync(Tasks))!;
            var supplies = tasks["data"]!["tasks"]![Q.Supplies]!;
            supplies["restartable"] = true;
            supplies["failConditions"] = JsonNode.Parse($$"""
                [
                    { "type": "taskStatus", "task": "{{Q.Delivery}}", "status": ["complete"] },
                    { "type": "extract", "exitStatus": ["ExpBonusKilled", "ExpBonusLeft", "ExpBonusMissingInAction"] }
                ]
                """);
            supplies["otherRequirements"] = JsonNode.Parse($$"""[ { "type": "dialogue", "traders": ["{{Q.Therapist}}"] } ]""");
            tasks["data"]!["tasks"]![Q.Hunter]!["objectives"]![0]!["distance"] = JsonNode.Parse("""{ "value": 40, "compareMethod": ">=" }""");
            app.Server.Serve(Tasks, tasks.ToJsonString(), "W/\"fails\"");
        }

        await app.RestartAsync();

        var guide = await GuideAsync(app, Q.Supplies);

        Assert.Equal(
            ["Finishing \"Delivery\" fails it", "Dying, going missing in action or leaving the raid"],
            guide.List("fails").Select(line => line.GetString()));
        Assert.Equal(["Talk to Therapist"], guide.List("unlock").Select(line => line.GetString()));
        Assert.True(guide.Flag("restartable"));
        Assert.Equal(["Supplies"], (await GuideAsync(app, Q.Delivery)).List("closes").Select(line => line.GetString()));

        var kill = Step(await GuideAsync(app, Q.Hunter), Q.Kill);
        var condition = Assert.Single(kill.List("conditions"));
        Assert.Equal(("distance", "Distance: 40 m or more"), (condition.Text("kind"), condition.Text("text")));
        Assert.Equal(JsonValueKind.Null, kill.GetProperty("build").ValueKind);

        var detail = await app.CallAsync("quests.get", new { id = Q.Supplies });
        Assert.Equal(guide.GetProperty("fails").GetRawText(), detail.GetProperty("fails").GetRawText());
        Assert.True(detail.Flag("restartable"));
        Assert.Empty(detail.List("closes"));
    }

    [Fact]
    public async Task The_quest_details_list_the_objectives_in_the_order_of_the_guide()
    {
        const string Tasks = "https://json.tarkov.dev/pve/tasks";
        await using var app = new TestApp();
        using (var http = new HttpClient(app.Server, disposeHandler: false))
        {
            // the data lists handing the case over before finding it
            var tasks = JsonNode.Parse(await http.GetStringAsync(Tasks))!;
            var objectives = tasks["data"]!["tasks"]![Q.Delivery]!["objectives"]!.AsArray();
            var find = objectives[0]!.DeepClone();
            objectives.RemoveAt(0);
            objectives.Insert(1, find);
            app.Server.Serve(Tasks, tasks.ToJsonString(), "W/\"hand-first\"");
        }

        await app.RestartAsync();

        var guide = await GuideAsync(app, Q.Delivery);
        var detail = await app.CallAsync("quests.get", new { id = Q.Delivery });

        Assert.Equal([Q.FindCase, Q.HandCase, Q.Scout], guide.List("steps").Select(step => step.Text("objectiveId")));
        Assert.Equal([Q.FindCase, Q.HandCase, Q.Scout], detail.List("objectives").Select(objective => objective.Text("id")));
    }

    [Fact]
    public async Task A_guide_gives_each_step_its_places_and_what_has_been_ticked()
    {
        await using var app = await StartAsync();

        var guide = await GuideAsync(app, Q.Delivery);

        Assert.Equal(Q.Delivery, guide.Text("questId"));
        Assert.Equal([Q.FindCase, Q.HandCase, Q.Scout], guide.List("steps").Select(s => s.Text("objectiveId")));
        var find = Step(guide, Q.FindCase);
        Assert.Equal("data", find.Text("source"));
        Assert.True(find.Flag("done")); // the quest is finished
        Assert.Equal("Secret case", Assert.Single(find.List("items")).Text("name"));
        var spot = Assert.Single(find.List("spots"));
        Assert.Equal("customs", spot.Text("map"));
        Assert.Equal(10, spot.Number("x"));
        Assert.False(spot.Flag("mine"));
        Assert.True(spot.IsNull("id"));
        Assert.Equal("Customs", Assert.Single(find.List("maps")).Text("name"));
        Assert.Empty(guide.List("bring"));
        Assert.True(guide.IsNull("note"));
        Assert.True(guide.IsNull("missing"));

        var tick = await app.CallAsync(
            "objectives.set", new { questId = Q.Delivery, objectiveId = Q.FindCase, done = false });
        Assert.Equal(Q.Delivery, tick.Text("id"));
        Assert.False(Step(await GuideAsync(app, Q.Delivery), Q.FindCase).Flag("done"));
    }

    [Fact]
    public async Task What_to_bring_is_listed_and_a_missing_drawing_is_said()
    {
        await using var app = await StartAsync();

        var sabotage = await GuideAsync(app, Q.Sabotage);
        Assert.Equal("MS2000 Marker", Assert.Single(sabotage.List("bring")).Text("name"));
        Assert.Equal(Q.Marker, Assert.Single(Step(sabotage, Q.Plant).List("bring")).Text("id"));
        Assert.Empty(Step(sabotage, Q.Plant).List("items"));

        Assert.Equal("There is no drawing of End of the Line yet.", (await GuideAsync(app, Q.LastStop)).Text("missing"));
    }

    [Fact]
    public async Task A_quest_no_data_knows_has_a_guide_without_steps_and_an_unknown_id_none()
    {
        await using var app = await StartAsync();

        var unknown = await GuideAsync(app, Q.Unknown);
        Assert.Empty(unknown.List("steps"));

        Assert.Equal("There is no such quest.", await app.ErrorAsync("guide.get", new { id = "000000000000000000000000" }));
        Assert.Equal("The app does not know \"guide.nonsense\".", await app.ErrorAsync("guide.nonsense"));
    }

    [Fact]
    public async Task A_raid_screenshot_offers_the_open_steps_of_its_map_those_without_a_spot_first()
    {
        await using var app = await StartInRaidAsync();

        var offer = await ShootAsync(app, "2026-06-01 12:10:00", 100.5, -200.25);

        Assert.Equal("customs", offer.Text("map"));
        Assert.Equal(100.5, offer.GetProperty("x").GetDouble());
        Assert.Equal(-200.25, offer.GetProperty("z").GetDouble());
        var steps = offer.List("steps");
        Assert.Equal([Q.Scout, Q.FindCase], steps.Select(s => s.Text("objectiveId")));
        Assert.False(steps[0].Flag("hasSpot"));
        Assert.True(steps[1].Flag("hasSpot"));
        Assert.Equal(Q.Delivery, steps[0].Text("questId"));
        Assert.NotEmpty(steps[0].Text("questName")!);
        Assert.Equal(offer.Text("screenshot"), await NewestShotAsync(app));

        // a picture taken in the menu is offered for nothing, and is no spot
        var menu = await ShootAsync(app, "2026-06-01 12:00:30", 1, 1);
        Assert.Equal(JsonValueKind.Undefined, menu.ValueKind);
        var all = await app.CallAsync("guide.screenshots");
        Assert.Equal(["customs", null], all.EnumerateArray().Select(s => s.Text("map")));
        var shown = (await app.CallAsync("maps.shots", new { map = "customs" })).EnumerateArray().Single();
        var listed = all.EnumerateArray().First();
        Assert.Equal((listed.Text("url"), listed.GetProperty("x").GetDouble()), (shown.Text("url"), shown.GetProperty("x").GetDouble()));
        Assert.InRange(shown.GetProperty("yaw").GetDouble(), 0, 360);
        Assert.Empty((await app.CallAsync("maps.shots", new { map = "woods" })).EnumerateArray());
        var forStep = await app.CallAsync("guide.screenshots", new { questId = Q.Delivery, objectiveId = Q.Scout });
        Assert.Single(forStep.EnumerateArray());

        // a ticked step is not offered
        await app.CallAsync("objectives.set", new { questId = Q.Delivery, objectiveId = Q.Scout, done = true });
        var after = await ShootAsync(app, "2026-06-01 12:11:00", 2, 2);
        Assert.Equal([Q.FindCase], after.List("steps").Select(s => s.Text("objectiveId")));
    }

    [Fact]
    public async Task A_saved_spot_is_on_the_step_and_the_map_until_it_is_removed()
    {
        await using var app = await StartInRaidAsync();
        Assert.Contains(
            (await app.CallAsync("maps.get", new { map = "customs" })).List("unplaced"), u => u.Text("objectiveId") == Q.Scout);
        var offer = await ShootAsync(app, "2026-06-01 12:10:00", 100.5, -200.25);
        var shot = offer.Text("screenshot");
        var pinsBefore = (await app.CallAsync("maps.list")).EnumerateArray().Single(m => m.Text("map") == "customs").Number("pinCount");
        app.ClearEvents();

        var guide = await app.CallAsync("spot.save", new { questId = Q.Delivery, objectiveId = Q.Scout, screenshot = shot });

        var spot = Assert.Single(Step(guide, Q.Scout).List("spots"), s => s.Flag("mine"));
        var id = spot.Text("id")!;
        Assert.Equal("customs", spot.Text("map"));
        Assert.Equal(100.5, spot.GetProperty("x").GetDouble());
        Assert.Equal(Q.Delivery, app.Events("guide.changed").Single().Text("questId"));
        Assert.Single(app.Events("quests.changed")); // the maps look again

        var customs = await app.CallAsync("maps.get", new { map = "customs" });
        var pin = Assert.Single(MinePins(customs));
        Assert.Equal("spot:" + id, pin.Text("id"));
        Assert.Equal("objective", pin.Text("kind"));
        Assert.Equal(Q.Scout, pin.Text("objectiveId"));
        Assert.DoesNotContain(customs.List("unplaced"), u => u.Text("objectiveId") == Q.Scout);
        var detail = await app.CallAsync("quests.get", new { id = Q.Delivery });
        Assert.Contains("spot:" + id, detail.List("objectives").Single(o => o.Text("id") == Q.Scout).Texts("pinIds"));
        Assert.Equal(pinsBefore + 1,
            (await app.CallAsync("maps.list")).EnumerateArray().Single(m => m.Text("map") == "customs").Number("pinCount"));

        // the step has a spot now, so it is no longer offered ahead of the others
        var offered = (await ShootAsync(app, "2026-06-01 12:11:00", 3, 3)).List("steps");
        Assert.Equal([Q.FindCase, Q.Scout], offered.Select(s => s.Text("objectiveId")));
        Assert.All(offered, s => Assert.True(s.Flag("hasSpot")));

        // the same picture again is the same spot, and it is still there after a restart
        await app.CallAsync("spot.save", new { questId = Q.Delivery, objectiveId = Q.Scout, screenshot = shot });
        await app.RestartAsync();
        var again = await GuideAsync(app, Q.Delivery);
        Assert.Equal(id, Assert.Single(Step(again, Q.Scout).List("spots"), s => s.Flag("mine")).Text("id"));

        var without = await app.CallAsync("spot.remove", new { id });
        Assert.DoesNotContain(Step(without, Q.Scout).List("spots"), s => s.Flag("mine"));
        Assert.Empty(MinePins(await app.CallAsync("maps.get", new { map = "customs" })));
        Assert.Equal("There is no such spot.", await app.ErrorAsync("spot.remove", new { id }));
    }

    [Fact]
    public async Task A_spot_is_taken_only_from_a_raid_screenshot_of_the_steps_map()
    {
        await using var app = await StartInRaidAsync();
        await ShootAsync(app, "2026-06-01 12:10:00", 100.5, -200.25);
        var raid = await NewestShotAsync(app);
        await ShootAsync(app, "2026-06-01 12:00:30", 1, 1);
        var menu = (await app.CallAsync("guide.screenshots")).EnumerateArray().Last().Text("id");

        Task<string> Save(string quest, string objective, string? shot) =>
            app.ErrorAsync("spot.save", new { questId = quest, objectiveId = objective, screenshot = shot });

        Assert.Equal("That screenshot was not taken in a raid.", await Save(Q.Delivery, Q.Scout, menu));
        Assert.Equal("That screenshot is from another map.", await Save(Q.Sabotage, Q.Plant, raid));
        Assert.Equal("That screenshot is not there any more.", await Save(Q.Delivery, Q.Scout, "0123"));
        Assert.Equal("The quest has no such step.", await Save(Q.Delivery, Q.Plant, raid));

        await app.CallAsync("settings.set", new { key = "readScreenshots", value = false });
        Assert.StartsWith(
            "Positions from screenshots are off.",
            await app.ErrorAsync("guide.screenshots", new { questId = Q.Delivery, objectiveId = Q.Scout }));
    }
}
