using System.Text.Json;
using TarkovApp.Core.Tests;

namespace TarkovApp.App.Tests;

public sealed class StatsRaidTests
{
    private static (string Name, int Pmc, int Scav, int Unknown, int Minutes) Row(JsonElement raid) =>
        (raid.Text("name")!, raid.Number("pmc"), raid.Number("scav"), raid.Number("unknown"), raid.Number("minutes"));

    [Fact]
    public async Task Raids_of_the_mode_are_counted_per_map_and_side_with_the_time_the_logs_show()
    {
        await using var app = await TestApp.StartAsync(game =>
        {
            var earlier = game.Session("2026-05-01 10:00:00");
            earlier.Mode("10:00:01", "Pve");
            earlier.Select("10:00:02");
            earlier.Enter("10:05:00", "10:06:00", "Woods", "OLD1");
            earlier.MatchOver("10:20:00", "Woods", "OLD1"); // before the new character
            earlier.Create("10:40:00");
            earlier.Enter("11:00:00", "11:02:00", "bigmap", "A1");
            earlier.MatchOver("11:22:00", "bigmap", "A1");
            earlier.Enter("11:30:00", "11:31:00", "bigmap", "A2", Ids.Scav);
            earlier.MatchOver("11:41:00", "bigmap", "A2", Ids.Scav);
            earlier.Enter("11:50:00", "11:51:00", "factory4_day", "A3"); // no end: the game was closed

            var pvp = game.Session("2026-05-02 10:00:00");
            pvp.Mode("10:00:01", "Regular");
            pvp.Select("10:00:02", profile: Ids.PvpPmc);
            pvp.Enter("10:05:00", "10:06:00", "Woods", "P1", Ids.PvpPmc);
            pvp.MatchOver("10:20:00", "Woods", "P1", Ids.PvpPmc);
            pvp.Enter("10:30:00", "10:31:00", "some_event", "P2", Ids.PvpPmc); // a map the data does not list
            pvp.MatchOver("10:36:00", "some_event", "P2", Ids.PvpPmc);

            var local = game.Session("2026-05-03 10:00:00");
            local.Mode("10:00:01", "Pve");
            local.Select("10:00:02");
            local.Request("10:04:00", "/client/match/local/start");
            local.Preset("10:04:30", "factory_day");
            local.GameStarted("10:05:00");
            local.Request("10:12:00", "/client/match/local/end");
        });

        var stats = await app.CallAsync("stats.get");

        Assert.Equal(
            [("Customs", 1, 1, 0, 30), ("Factory", 1, 0, 1, 7)],
            stats.List("raids").Select(Row));
        Assert.Equal(["customs", "factory"], stats.List("raids").Select(r => r.Text("map")));
        Assert.Equal(FakeGame.At("2026-05-01 10:40:00"), stats.GetProperty("raidsSince").GetDateTimeOffset());

        await app.CallAsync("settings.set", new { key = "mode", value = "regular" });
        var regular = await app.CallAsync("stats.get");
        Assert.Equal([("Some event", 1, 0, 0, 5), ("Woods", 1, 0, 0, 14)], regular.List("raids").Select(Row));
    }
}
