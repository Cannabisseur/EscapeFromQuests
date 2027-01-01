using System.Text.Json;
using TarkovApp.Core.Tests;

namespace TarkovApp.App.Tests;

public sealed class RaidTests
{
    [Fact]
    public async Task A_running_raid_is_shown_with_the_contracts_map_name()
    {
        await using var app = await TestApp.StartAsync(game => Scenario.InRaid(game));

        var raid = await app.EventAsync("raid.changed", r => r.ValueKind != JsonValueKind.Null && r.Text("map") == "customs");

        Assert.Equal(("pmc", true), (raid.Text("side"), raid.Flag("online")));
        Assert.Equal(FakeGame.At("2026-06-01 12:06:00"), raid.GetProperty("startedAt").GetDateTimeOffset());
        var state = await app.CallAsync("app.state");
        Assert.Equal("customs", state.GetProperty("raid").Text("map"));
    }

    [Fact]
    public async Task The_raid_ends_with_the_match_or_by_the_clock()
    {
        var session = (FakeSession?)null;
        await using var app = await TestApp.StartAsync(game => session = Scenario.InRaid(game));

        app.Clock.Now = FakeGame.At("2026-06-01 13:30:00"); // longer than any raid
        Assert.True((await app.CallAsync("app.state")).IsNull("raid"));
        app.Clock.Now = FakeGame.At("2026-06-01 12:30:00");
        app.ClearEvents();

        session!.MatchOver("12:20:00", "bigmap", "SHORT1");
        await app.App.SyncAsync();

        Assert.Equal(JsonValueKind.Null, app.Events("raid.changed")[^1].ValueKind);
        Assert.True((await app.CallAsync("app.state")).IsNull("raid"));
    }

    [Fact]
    public async Task A_scav_raid_on_a_variant_map_is_shown_on_its_base_map()
    {
        await using var app = await TestApp.StartAsync(game =>
        {
            var session = Scenario.Menu(game);
            session.Enter("12:05:00", "12:06:00", "factory4_night", "SHORT2", Ids.Scav);
        });

        var raid = (await app.CallAsync("app.state")).GetProperty("raid");

        Assert.Equal(("factory", "scav"), (raid.Text("map"), raid.Text("side")));
    }

    [Fact]
    public async Task A_screenshot_taken_in_the_raid_gives_the_position()
    {
        await using var app = await TestApp.StartAsync(game => Scenario.InRaid(game));
        app.ClearEvents();

        app.Screenshot("2026-06-01 12:10:00", x: 100.5, z: -200.25);
        await app.App.SyncAsync();

        var position = Assert.Single(app.Events("position.changed"));
        Assert.Equal("customs", position.Text("map"));
        Assert.Equal((100.5, 1.5, -200.25), (position.GetProperty("x").GetDouble(), position.GetProperty("y").GetDouble(), position.GetProperty("z").GetDouble()));
        Assert.Equal(90, position.GetProperty("yaw").GetDouble(), 3);
        Assert.Equal(FakeGame.At("2026-06-01 12:10:00"), position.GetProperty("takenAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task Screenshots_outside_a_raid_give_no_position()
    {
        var session = (FakeSession?)null;
        await using var app = await TestApp.StartAsync(game => session = Scenario.InRaid(game));
        app.ClearEvents();

        app.Screenshot("2026-06-01 12:00:30"); // in the menu before the raid
        await app.App.SyncAsync();
        session!.MatchOver("12:20:00", "bigmap", "SHORT1");
        await app.App.SyncAsync();
        app.Screenshot("2026-06-01 12:25:00");
        await app.App.SyncAsync();

        Assert.Empty(app.Events("position.changed"));
    }

    [Fact]
    public async Task The_screenshot_switch_stops_and_starts_the_reader()
    {
        await using var app = await TestApp.StartAsync(game => Scenario.InRaid(game));
        app.ClearEvents();

        await app.CallAsync("settings.set", new { key = "readScreenshots", value = false });
        app.Screenshot("2026-06-01 12:10:00");
        await app.App.SyncAsync();
        Assert.Empty(app.Events("position.changed"));

        await app.CallAsync("settings.set", new { key = "readScreenshots", value = true });
        await app.App.SyncAsync();
        Assert.Empty(app.Events("position.changed")); // what was written while it was off is not read
        app.Screenshot("2026-06-01 12:11:00");
        await app.App.SyncAsync();
        Assert.Single(app.Events("position.changed"));
    }

    [Fact]
    public async Task The_log_switch_stops_log_reading_raids_and_positions()
    {
        var session = (FakeSession?)null;
        await using var app = await TestApp.StartAsync(game => session = Scenario.InRaid(game));
        app.ClearEvents();

        var state = await app.CallAsync("settings.set", new { key = "readLogs", value = false });
        Assert.True(state.IsNull("raid"));
        Assert.Equal(JsonValueKind.Null, app.Events("raid.changed")[^1].ValueKind);

        session!.Started("12:10:00", Q.Supplies);
        app.Screenshot("2026-06-01 12:11:00");
        await app.App.SyncAsync();
        Assert.Equal("available", (await app.QuestAsync(Q.Supplies)).Text("status"));
        Assert.Empty(app.Events("position.changed"));

        // also after a restart the switch stays off
        await app.RestartAsync();
        Assert.Equal("available", (await app.QuestAsync(Q.Supplies)).Text("status"));

        await app.CallAsync("settings.set", new { key = "readLogs", value = true });
        await app.App.SyncAsync();
        Assert.Equal("active", (await app.QuestAsync(Q.Supplies)).Text("status"));
    }

    [Fact]
    public async Task The_readers_poll_by_themselves()
    {
        var session = (FakeSession?)null;
        await using var app = await TestApp.StartAsync(
            game => session = Scenario.Menu(game),
            o => o with { LogPollInterval = TimeSpan.FromMilliseconds(100), ScreenshotPollInterval = TimeSpan.FromMilliseconds(100) });
        app.ClearEvents();

        session!.Enter("12:05:00", "12:06:00", "bigmap", "SHORT1");
        await app.EventAsync("raid.changed", r => r.ValueKind != JsonValueKind.Null);
        app.Screenshot("2026-06-01 12:10:00");

        Assert.Equal("customs", (await app.EventAsync("position.changed")).Text("map"));
    }
}
