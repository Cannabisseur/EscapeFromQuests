using System.Text.Json;
using TarkovApp.TaskScreens;

namespace TarkovApp.App.Tests;

public sealed class ScreenStepTests
{
    private static ObjectiveLine Line(string text, bool done) => new(text, TextMatch.Unknown, null, done, 0.9);

    // The opened row of a quest no data knows, as the reader gives it.
    private static Func<TaskScreenResult> Screen(params ObjectiveLine[] lines) => () => new TaskScreenResult(
        true,
        [new TaskRow("Honest Review", TextMatch.Unknown, null, null, [], "Customs", "active!", null, 0.9, true, lines)],
        []);

    private static async Task<JsonElement> ReadAsync(TestApp app, string at, Func<TaskScreenResult> screen)
    {
        app.ClearEvents();
        app.TaskShot(at, screen);
        await app.App.SyncAsync();
        return Assert.Single(app.Events("taskscreen.read"));
    }

    private static async Task<JsonElement> GuideAsync(TestApp app) => await app.CallAsync("guide.get", new { id = Q.Unknown });

    [Fact]
    public async Task A_quest_the_data_does_not_know_gets_its_steps_from_its_Tasks_screenshots()
    {
        await using var app = await TestApp.StartAsync(game => Scenario.Quests(game));
        var before = await GuideAsync(app);
        Assert.Empty(before.List("steps"));
        Assert.Contains("Tasks screen", before.Text("missing"));

        var read = await ReadAsync(
            app, "2026-06-01 11:00:00", Screen(Line("Find the ledger in the office", false), Line("Mark spot 1 at the gate", true)));
        await app.CallAsync("taskscreen.apply", new { id = read.Text("id") });
        await app.CallAsync("quests.name", new { id = Q.Unknown, name = "Honest Review" });

        var guide = await GuideAsync(app);
        var steps = guide.List("steps");
        Assert.Equal(["Find the ledger in the office", "Mark spot 1 at the gate"], steps.Select(s => s.Text("text")));
        Assert.Equal([false, true], steps.Select(s => s.Flag("done")));
        Assert.All(steps, s => Assert.Equal("screenshot", s.Text("source")));
        Assert.Contains("read from your Tasks screenshot", guide.Text("missing"));
        var ledger = steps[0].Text("objectiveId")!;

        // what the player adds and ticks is kept on the step
        await app.CallAsync("guide.setNote", new { questId = Q.Unknown, objectiveId = ledger, text = "second floor" });
        await app.CallAsync("objectives.set", new { questId = Q.Unknown, objectiveId = ledger, done = true });
        Assert.True((await GuideAsync(app)).List("steps")[0].Flag("done"));
        await app.CallAsync("objectives.set", new { questId = Q.Unknown, objectiveId = ledger, done = false });
        Assert.Equal(
            "The quest has no such objective.",
            await app.ErrorAsync("objectives.set", new { questId = Q.Unknown, objectiveId = "screen:0", done = true }));

        // a later screenshot reads one line a little differently, shows a new one and leaves one out
        await ReadAsync(
            app, "2026-06-01 11:05:00", Screen(Line("Find the 1edger in the office", false), Line("Mark spot 2 at the gate", false)));
        await app.RestartAsync();

        var again = (await GuideAsync(app)).List("steps");
        Assert.Equal(
            ["Find the 1edger in the office", "Mark spot 1 at the gate", "Mark spot 2 at the gate"],
            again.Select(s => s.Text("text")).Order(StringComparer.Ordinal).ToList());
        var same = again.Single(s => s.Text("objectiveId") == ledger);
        Assert.Equal("second floor", same.Text("note"));
        Assert.Equal(3, again.Select(s => s.Text("objectiveId")).Distinct().Count());
    }

    [Fact]
    public async Task A_spot_can_be_saved_on_a_step_read_from_a_screenshot()
    {
        // a raid on Customs from 12:06 to 12:20, over now, so Tasks screenshots are read
        await using var app = await TestApp.StartAsync(game =>
        {
            var session = Scenario.Quests(game);
            session.Enter("12:05:00", "12:06:00", "bigmap", "SHORT1");
            session.MatchOver("12:20:00", "bigmap", "SHORT1");
        });
        var read = await ReadAsync(app, "2026-06-01 11:00:00", Screen(Line("Find the ledger in the office", false)));
        await app.CallAsync("taskscreen.apply", new { id = read.Text("id") });
        await app.CallAsync("quests.name", new { id = Q.Unknown, name = "Honest Review" });
        var step = Assert.Single((await GuideAsync(app)).List("steps")).Text("objectiveId")!;
        app.Screenshot("2026-06-01 12:10:00", 100.5, -200.25);
        await app.App.SyncAsync();

        var shots = await app.CallAsync("guide.screenshots", new { questId = Q.Unknown, objectiveId = step });
        var shot = Assert.Single(shots.EnumerateArray());
        Assert.Equal("customs", shot.Text("map"));
        var guide = await app.CallAsync(
            "spot.save", new { questId = Q.Unknown, objectiveId = step, screenshot = shot.Text("id") });

        var spot = Assert.Single(Assert.Single(guide.List("steps")).List("spots"));
        Assert.True(spot.Flag("mine"));
        var pin = Assert.Single((await app.CallAsync("maps.get", new { map = "customs" })).List("pins"), p => p.Flag("mine"));
        Assert.Equal("spot:" + spot.Text("id"), pin.Text("id"));
        Assert.Equal(Q.Unknown, pin.Text("questId"));
        Assert.Equal("Honest Review", pin.Text("title"));

        var without = await app.CallAsync("spot.remove", new { id = spot.Text("id") });
        Assert.Empty(Assert.Single(without.List("steps")).List("spots"));
        Assert.DoesNotContain((await app.CallAsync("maps.get", new { map = "customs" })).List("pins"), p => p.Flag("mine"));
    }
}
