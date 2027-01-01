using System.Text.Json;
using System.Text.Json.Nodes;
using TarkovApp.Core.Tests;

namespace TarkovApp.App.Tests;

/// <summary>Invented profile files in the shape of tarkov.dev's "Save profile". Nothing comes from a real one.</summary>
internal sealed class FakeProfile
{
    public const string Nickname = "InventedNickname";

    public long Aid { get; set; } = long.Parse(Ids.Account);

    public long Experience { get; set; } = 5000;

    public DateTimeOffset Updated { get; set; } = FakeGame.At("2026-06-01 09:00:00");

    public string Side { get; set; } = "Bear";

    public int Prestige { get; set; }

    public long Seconds { get; set; } = 7200;

    /// <summary>Counters without "Pmc" in the key; one that is 0 is left out of the file, as tarkov.dev does.</summary>
    public Dictionary<string, long> Pmc { get; set; } = new()
    {
        ["Sessions"] = 20,
        ["ExitStatus/Survived"] = 9,
        ["ExitStatus/Killed"] = 7,
        ["ExitStatus/Transit"] = 3,
        ["ExitStatus/MissingInAction"] = 1,
        ["Kills"] = 42,
        ["Deaths"] = 7,
        ["KilledPmc"] = 5,
        ["LongestWinStreak"] = 4,
    };

    public Dictionary<string, long> Scav { get; set; } = new()
    {
        ["Sessions"] = 6,
        ["ExitStatus/Survived"] = 4,
        ["ExitStatus/Runner"] = 1,
        ["ExitStatus/Left"] = 1,
        ["Kills"] = 8,
    };

    public List<(string Id, double Progress)> Skills { get; set; } =
        [("Strength", 537.5), ("MagDrills", 1200), ("BotReload", 900), ("Endurance", 0)];

    public Dictionary<string, long> Achievements { get; set; } = new()
    {
        ["aaaaaaaaaaaaaaaaaaaaaa01"] = 1_780_000_000,
        ["aaaaaaaaaaaaaaaaaaaaaa02"] = 1_781_000_000,
        ["ffffffffffffffffffffff99"] = 1_779_000_000,
    };

    public JsonObject Build()
    {
        JsonObject Counters(Dictionary<string, long> values, string side) => new()
        {
            ["totalInGameTime"] = Seconds,
            ["overAllCounters"] = new JsonObject
            {
                ["Items"] = new JsonArray([.. values.Where(v => v.Value != 0).Select(v => new JsonObject
                {
                    ["Key"] = new JsonArray([
                        .. v.Key.Split('/').Select(part => JsonValue.Create(part)),
                        .. v.Key is "Kills" or "Deaths" or "KilledPmc" ? Array.Empty<JsonNode>() : [JsonValue.Create(side)],
                    ]),
                    ["Value"] = v.Value,
                })]),
            },
        };

        var achievements = new JsonObject();
        foreach (var (id, at) in Achievements)
        {
            achievements[id] = at;
        }

        return new JsonObject
        {
            ["aid"] = Aid,
            ["info"] = new JsonObject
            {
                ["nickname"] = Nickname,
                ["side"] = Side,
                ["experience"] = Experience,
                ["prestigeLevel"] = Prestige,
                ["prestigeGameMode"] = "regular",
            },
            ["skills"] = new JsonObject
            {
                ["Common"] = new JsonArray([.. Skills.Select(s => new JsonObject { ["Id"] = s.Id, ["Progress"] = s.Progress })]),
                ["Mastering"] = new JsonArray(),
            },
            ["equipment"] = new JsonObject { ["Id"] = "x", ["Items"] = new JsonArray() },
            ["achievements"] = achievements,
            ["pmcStats"] = new JsonObject { ["eft"] = Counters(Pmc, "Pmc") },
            ["scavStats"] = new JsonObject { ["eft"] = Counters(Scav, "Scav") },
            ["hideout"] = null,
            ["items"] = null,
            ["updated"] = Updated.ToUnixTimeMilliseconds(),
        };
    }

    public string Json() => Build().ToJsonString(new JsonSerializerOptions { WriteIndented = true });
}
