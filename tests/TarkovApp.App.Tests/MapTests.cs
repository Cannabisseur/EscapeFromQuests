namespace TarkovApp.App.Tests;

public sealed class MapTests
{
    private static Task<TestApp> WithActiveQuests() => TestApp.StartAsync(game =>
    {
        var session = Scenario.Quests(game);
        session.Started("10:40:00", Q.Hunter);
    });

    [Fact]
    public async Task List_counts_the_active_quests_work_per_map()
    {
        await using var app = await WithActiveQuests();

        var maps = (await app.CallAsync("maps.list")).EnumerateArray().ToDictionary(m => m.Text("map")!);

        Assert.Equal(["customs", "end-of-the-line", "factory"], maps.Keys.Order());
        Assert.Equal(("Customs", true, 1, 1), (maps["customs"].Text("name"), maps["customs"].Flag("drawable"), maps["customs"].Number("activeObjectives"), maps["customs"].Number("pinCount")));
        Assert.Equal((1, 1), (maps["factory"].Number("activeObjectives"), maps["factory"].Number("pinCount")));
        Assert.False(maps["end-of-the-line"].Flag("drawable"));
    }

    [Fact]
    public async Task Get_gives_the_drawing_the_pins_and_what_has_no_position()
    {
        await using var app = await WithActiveQuests();

        var customs = await app.CallAsync("maps.get", new { map = "customs" });

        var projection = customs.GetProperty("projection");
        Assert.Equal(("svg", "https://assets.tarkov.dev/maps/svg/Customs.svg", 180), (projection.Text("kind"), projection.Text("url"), projection.Number("rotation")));
        Assert.Equal("base", customs.List("floors")[0].Text("id"));
        var label = Assert.Single(customs.List("labels"));
        Assert.Equal(("Dorms", 20, -15, 6), (label.Text("text"), label.Number("x"), label.Number("z"), label.Number("rotation")));
        Assert.Contains(customs.List("pins"), p => p.Text("kind") == "extract");
        var boss = Assert.Single(customs.List("pins"), p => p.Text("kind") == "boss");
        Assert.Equal((Q.Hunter, Q.Kill), (boss.Text("questId"), boss.Text("objectiveId")));
        var unplaced = customs.List("unplaced");
        Assert.Equal([Q.Loot, Q.Kill], unplaced.Select(u => u.Text("objectiveId")));
        Assert.Equal([false, true], unplaced.Select(u => u.Flag("anyMap")));
        Assert.StartsWith("Any map", unplaced[1].Text("hint"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_resolves_variants_and_maps_without_a_drawing()
    {
        await using var app = await TestApp.StartAsync(game =>
        {
            var session = Scenario.Menu(game);
            session.Started("12:01:00", Q.Sabotage);
            session.Started("12:02:00", Q.LastStop);
        });

        var night = await app.CallAsync("maps.get", new { map = "night-factory" });
        Assert.Equal("factory", night.Text("map"));
        Assert.Single(night.List("pins"), p => p.Text("kind") == "objective");

        var end = await app.CallAsync("maps.get", new { map = "end-of-the-line" });
        Assert.Equal("none", end.GetProperty("projection").Text("kind"));
        Assert.Empty(end.List("pins"));
        Assert.Equal((Q.Train, "This map has no drawing"), (end.List("unplaced")[0].Text("objectiveId"), end.List("unplaced")[0].Text("hint")));

        Assert.Equal("There is no such map.", await app.ErrorAsync("maps.get", new { map = "nowhere" }));
    }
}
