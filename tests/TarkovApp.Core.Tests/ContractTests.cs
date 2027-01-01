using System.Text.Json;
using TarkovApp.Core;

namespace TarkovApp.Core.Tests;

public sealed class ContractTests
{
    private static string Json<T>(T value) => JsonSerializer.Serialize(value, JsonSerializerOptions.Web);

    [Fact]
    public void What_goes_to_the_interface_has_the_names_and_values_of_the_contract()
    {
        var time = new DateTimeOffset(2026, 3, 1, 18, 3, 0, TimeSpan.FromHours(2));

        Assert.Equal(
            """{"map":"bigmap","side":"pmc","startedAt":"2026-03-01T18:03:00+02:00","online":true}""",
            Json(new Raid("bigmap", RaidSide.Pmc, time, true)));
        Assert.Equal(
            """{"map":null,"side":null,"startedAt":"2026-03-01T18:03:00+02:00","online":false}""",
            Json(new Raid(null, null, time, false)));
        Assert.Equal(
            """{"map":"Woods","x":1.5,"y":2,"z":-3,"yaw":90,"takenAt":"2026-03-01T18:03:00+02:00"}""",
            Json(new PlayerPosition("Woods", 1.5, 2, -3, 90, time)));
        Assert.Equal("""["pmc","scav"]""", Json(Enum.GetValues<RaidSide>()));
        Assert.Equal("""["active","complete","failed","available","locked","notSeen"]""", Json(Enum.GetValues<QuestStatus>()));
        Assert.Equal("""["none","log","manual"]""", Json(Enum.GetValues<QuestSource>()));
    }
}
