using System.Text.Json;
using TarkovApp.Core.Tests;
using TarkovApp.Data.Tests;

namespace TarkovApp.App.Tests;

/// <summary>Invented quests with real-looking ids, on maps with the game's own location names.</summary>
internal static class Q
{
    public const string Delivery = Ids.QuestA; // pickup, Customs; level 1
    public const string Hunter = Ids.QuestB; // needs Delivery; level 10; an any-map kill and an any-of find
    public const string Sabotage = Ids.QuestC; // needs Hunter; level 5; plant on Factory
    public const string Checkup = "aaaaaaaaaaaaaaaaaaaaaaa4"; // needs Delivery active and loyalty 2
    public const string Supplies = "aaaaaaaaaaaaaaaaaaaaaaa5"; // no requirements
    public const string Bear = "aaaaaaaaaaaaaaaaaaaaaaa6";
    public const string Usec = "aaaaaaaaaaaaaaaaaaaaaaa7";
    public const string LastStop = "aaaaaaaaaaaaaaaaaaaaaaa8"; // needs Sabotage; a map without a drawing
    public const string PvpOnly = "aaaaaaaaaaaaaaaaaaaaaaa9"; // only in the regular data
    public const string Unknown = "999999999999999999999999"; // in no data

    public const string Therapist = "7aade47aade47aade47aade5";

    public const string FindCase = "ff0000000000000000000a01";
    public const string HandCase = "ff0000000000000000000a02";
    public const string Scout = "ff0000000000000000000a03";
    public const string Kill = "ff0000000000000000000b01";
    public const string Loot = "ff0000000000000000000b02";
    public const string Plant = "ff0000000000000000000c01";
    public const string Train = "ff0000000000000000000d01";

    public const string Money = "5449016a4bdc2d6f028b456f";
    public const string Marker = "5991b51486f77447b112d44f";
}

/// <summary>A quest added to the fake data by <see cref="FakeData.ServeMore"/>.</summary>
internal sealed record MoreQuest(string Id, string Name, object[] Requirements, object[] Objectives)
{
    public string Trader { get; init; } = Ids.Trader;
}

/// <summary>Payloads in the shape of json.tarkov.dev, served by the stand-in server.</summary>
internal static class FakeData
{
    public const string Updated = "2026-12-31T10:00:00+00:00"; // what FakeServer gives as Last-Modified

    public static FakeServer Server()
    {
        var server = new FakeServer();
        foreach (var mode in new[] { "pve", "regular" })
        {
            foreach (var (name, body) in Files(mode))
            {
                server.Serve($"https://json.tarkov.dev/{mode}/{name}", body, $"W/\"{mode}-{name}\"");
            }
        }

        server.Serve(
            "https://raw.githubusercontent.com/the-hideout/tarkov-dev/main/src/data/maps.json", MapConfig(), "W/\"cfg\"");
        return server;
    }

    /// <summary>The seasonal list that quests the mode's own lacks are borrowed from, with one quest.</summary>
    public static void ServeSeason(FakeServer server, string id, string name)
    {
        server.Serve("https://json.tarkov.dev/pvp-season/tasks", Data(new
        {
            tasks = new Dictionary<string, object>
            {
                [id] = Task(id, Ids.Trader, "m-customs", 0, "Any", [], [Visit(id + "-step", "m-customs")]),
            },
            questItems = new Dictionary<string, object>(),
            achievements = new Dictionary<string, object>(),
        }), "W/\"season\"");
        server.Serve("https://json.tarkov.dev/pvp-season/tasks_en", Data(new Dictionary<string, string>
        {
            [id + " name"] = name,
            [id + "-step"] = "Visit the stall",
        }), "W/\"season-words\"");
    }

    /// <summary>
    /// The mode's list with quests added, each with no map, for any faction and level: such as ones the app takes
    /// to be gone from the game, which it knows by their real ids.
    /// </summary>
    public static void ServeMore(FakeServer server, params MoreQuest[] more)
    {
        foreach (var (name, body) in Files("pve", more).Where(file => file.Name is "tasks" or "tasks_en"))
        {
            server.Serve($"https://json.tarkov.dev/pve/{name}", body, $"W/\"more-{name}\"");
        }
    }

    private static string Json(object value) => JsonSerializer.Serialize(value);

    private static string Data(object value) => Json(new { data = value });

    private static IEnumerable<(string Name, string Body)> Files(string mode, MoreQuest[]? more = null)
    {
        var tasks = Tasks();
        foreach (var quest in more ?? [])
        {
            tasks[quest.Id] = Task(quest.Id, quest.Trader, null, 0, "Any", quest.Requirements, quest.Objectives);
        }

        if (mode == "regular")
        {
            tasks = new Dictionary<string, object>
            {
                [Q.PvpOnly] = Task(Q.PvpOnly, Ids.Trader, "m-customs", 0, "Any", [], [Visit(Q.Scout, "m-customs")]),
            };
        }

        yield return ("tasks", Data(new
        {
            tasks,
            questItems = new Dictionary<string, object>
            {
                ["qi1"] = new { id = "qi1", name = "qi1 name", shortName = "qi1 short", iconLink = "https://assets.tarkov.dev/qi1.webp" },
            },
            achievements = new Dictionary<string, object>(),
        }));
        yield return ("tasks_en", Data(new Dictionary<string, string>((more ?? []).Select(q => KeyValuePair.Create(q.Id + " name", q.Name)))
        {
            [Q.Delivery + " name"] = "Delivery",
            [Q.Hunter + " name"] = "Hunter",
            [Q.Sabotage + " name"] = "Sabotage",
            [Q.Checkup + " name"] = "Checkup",
            [Q.Supplies + " name"] = "Supplies",
            [Q.Bear + " name"] = "Bear business",
            [Q.Usec + " name"] = "Usec business",
            [Q.LastStop + " name"] = "Last stop",
            [Q.PvpOnly + " name"] = "Arena warmup",
            [Q.FindCase] = "Find the case",
            [Q.HandCase] = "Hand over the case",
            [Q.Scout] = "Scout the checkpoint",
            [Q.Kill] = "Eliminate Killa",
            [Q.Loot] = "Find markers or money",
            [Q.Plant] = "Plant the marker",
            [Q.Train] = "Reach the train",
            ["qi1 name"] = "Secret case",
            ["qi1 short"] = "Case",
        }));
        yield return ("maps", Data(Maps()));
        yield return ("maps_en", Data(new Dictionary<string, string>
        {
            ["m-customs Name"] = "Customs",
            ["m-factory Name"] = "Factory",
            ["m-night Name"] = "Night Factory",
            ["m-end Name"] = "End of the Line",
            ["ZB"] = "ZB-1011",
            ["ZoneDorms"] = "Dorms",
            ["bossKilla"] = "Killa",
        }));
        yield return ("items", Data(new
        {
            items = new Dictionary<string, object>
            {
                [Q.Money] = new { name = Q.Money + " Name", shortName = Q.Money + " ShortName", normalizedName = "roubles", iconLink = "https://assets.tarkov.dev/money.webp" },
                [Q.Marker] = new { name = Q.Marker + " Name", shortName = Q.Marker + " ShortName", normalizedName = "ms2000-marker", iconLink = "https://assets.tarkov.dev/marker.webp" },
            },
        }));
        yield return ("items_en", Data(new Dictionary<string, string>
        {
            [Q.Money + " Name"] = "Roubles",
            [Q.Money + " ShortName"] = "RUB",
            [Q.Marker + " Name"] = "MS2000 Marker",
            [Q.Marker + " ShortName"] = "Marker",
        }));
        yield return ("traders", Data(new Dictionary<string, object>
        {
            [Ids.Trader] = new { id = Ids.Trader, name = "t1 Nickname", normalizedName = "prapor", imageLink = "https://assets.tarkov.dev/prapor.webp" },
            [Q.Therapist] = new { id = Q.Therapist, name = "t2 Nickname", normalizedName = "therapist", imageLink = "https://assets.tarkov.dev/therapist.webp" },
        }));
        yield return ("traders_en", Data(new Dictionary<string, string> { ["t1 Nickname"] = "Prapor", ["t2 Nickname"] = "Therapist" }));
        yield return ("hideout", Data(new Dictionary<string, object>
        {
            ["h1"] = new { id = "h1", name = "h1 Name", normalizedName = "workbench", levels = new[] { new { level = 1, itemRequirements = Array.Empty<object>() } } },
        }));
        yield return ("hideout_en", Data(new Dictionary<string, string> { ["h1 Name"] = "Workbench" }));
    }

    public static object HandIn(string id, string item, int count) =>
        new { id, type = "giveItem", description = id, count, items = new[] { item } };

    public static object Visit(string id, string map) => new
    {
        id,
        type = "visit",
        description = id,
        maps = new[] { map },
        zones = new[] { new { id = "z-" + id, map, position = new { x = 30, y = 0, z = 30 } } },
    };

    private static object Task(
        string id, string trader, string? map, int level, string faction, object[] requirements, object[] objectives,
        object[]? loyalty = null, object? rewards = null) => new
        {
            id,
            name = id + " name",
            normalizedName = id,
            trader,
            map,
            wikiLink = "https://escapefromtarkov.fandom.com/wiki/Quest",
            taskImageLink = "https://assets.tarkov.dev/quest.webp",
            minPlayerLevel = level,
            factionName = faction,
            experience = 1000,
            taskRequirements = requirements,
            traderRequirements = loyalty ?? [],
            objectives,
            startRewards = new { },
            finishRewards = rewards ?? new { },
        };

    public static object Needs(string task, string status) => new { task, status = new[] { status } };

    private static Dictionary<string, object> Tasks() => new()
    {
        [Q.Delivery] = Task(Q.Delivery, Ids.Trader, "m-customs", 1, "Any", [],
        [
            new
            {
                id = Q.FindCase, type = "findQuestItem", description = Q.FindCase, count = 1, maps = new[] { "m-customs" }, questItem = "qi1",
                possibleLocations = new[] { new { map = "m-customs", positions = new[] { new { x = 10, y = 1, z = 20 } } } },
            },
            new { id = Q.HandCase, type = "giveQuestItem", description = Q.HandCase, count = 1, questItem = "qi1" },
            new
            {
                id = Q.Scout, type = "visit", description = Q.Scout, optional = true, maps = new[] { "m-customs" },
                zones = new[] { new { id = "z-scout", map = "m-customs", position = new { x = 30, y = 0, z = 30 } } },
            },
        ],
        rewards: new
        {
            traderStanding = new[] { new { standing = 0.02, trader = Ids.Trader } },
            items = new[] { new { item = Q.Money, count = 15000 } },
            offerUnlock = new[] { new { level = 2, item = Q.Marker, count = 1, trader = Ids.Trader } },
            craftUnlock = new[] { new { level = 1, station = "h1", item = Q.Marker, count = 1 } },
        }),
        [Q.Hunter] = Task(Q.Hunter, Q.Therapist, null, 10, "Any", [Needs(Q.Delivery, "complete")],
        [
            new { id = Q.Kill, type = "shoot", description = Q.Kill, count = 3, maps = Array.Empty<string>(), targetNames = new[] { "bossKilla" } },
            new { id = Q.Loot, type = "findItem", description = Q.Loot, count = 4, maps = new[] { "m-customs" }, items = new[] { Q.Money, Q.Marker }, foundInRaid = true },
        ]),
        [Q.Sabotage] = Task(Q.Sabotage, Ids.Trader, "m-factory", 5, "Any", [Needs(Q.Hunter, "complete")],
        [
            new
            {
                id = Q.Plant, type = "plantItem", description = Q.Plant, count = 1, maps = new[] { "m-factory", "m-night" }, items = new[] { Q.Marker },
                zones = new[] { new { id = "z-plant", map = "m-factory", position = new { x = 5, y = 0, z = 5 } } },
            },
        ]),
        [Q.Checkup] = Task(Q.Checkup, Q.Therapist, null, 2, "Any", [Needs(Q.Delivery, "active")], [Visit(Q.Scout, "m-customs")],
            loyalty: [new { requirementType = "level", compareMethod = ">=", value = 2, trader = Q.Therapist }]),
        [Q.Supplies] = Task(Q.Supplies, Ids.Trader, "m-customs", 0, "Any", [], [Visit(Q.Scout, "m-customs")]),
        [Q.Bear] = Task(Q.Bear, Ids.Trader, null, 0, "BEAR", [], [Visit(Q.Scout, "m-customs")]),
        [Q.Usec] = Task(Q.Usec, Ids.Trader, null, 0, "USEC", [], [Visit(Q.Scout, "m-customs")]),
        [Q.LastStop] = Task(Q.LastStop, Ids.Trader, "m-end", 0, "Any", [Needs(Q.Sabotage, "complete")],
        [
            new
            {
                id = Q.Train, type = "visit", description = Q.Train, maps = new[] { "m-end" },
                zones = new[] { new { id = "z-train", map = "m-end", position = new { x = 1, y = 0, z = 1 } } },
            },
        ]),
    };

    private static object Maps() => new
    {
        maps = new Dictionary<string, object>
        {
            ["m-customs"] = new
            {
                id = "m-customs", name = "m-customs Name", normalizedName = "customs", nameId = "bigmap",
                extracts = new[] { new { id = "x1", name = "ZB", faction = "pmc", position = new { x = 50, y = 1, z = 50 } } },
                transits = Array.Empty<object>(),
                locks = Array.Empty<object>(),
                bosses = new[]
                {
                    new
                    {
                        mob = "bossKilla", spawnChance = 0.4,
                        spawnLocations = new[]
                        {
                            new
                            {
                                name = "ZoneDorms",
                                positions = new[] { new { x = 0, y = 0, z = 0 }, new { x = 10, y = 0, z = 0 }, new { x = 10, y = 0, z = 10 } },
                            },
                        },
                    },
                },
            },
            ["m-factory"] = new
            {
                id = "m-factory", name = "m-factory Name", normalizedName = "factory", nameId = "factory4_day",
                extracts = new[] { new { id = "f1", name = "gate", faction = "pmc", position = new { x = 20, y = 0, z = 20 } } },
            },
            ["m-night"] = new
            {
                id = "m-night", name = "m-night Name", normalizedName = "night-factory", nameId = "factory4_night",
                extracts = Array.Empty<object>(),
            },
            ["m-end"] = new
            {
                id = "m-end", name = "m-end Name", normalizedName = "end-of-the-line", nameId = "End_of_line",
                extracts = new[] { new { id = "e1", name = "gate", faction = "pmc", position = new { x = 0, y = 0, z = 0 } } },
            },
        },
        mobs = new Dictionary<string, object> { ["bossKilla"] = new { name = "bossKilla", normalizedName = "killa" } },
    };

    private static string MapConfig()
    {
        static object Group(string name, string svg, string[]? variants = null) => new
        {
            normalizedName = name,
            maps = new[]
            {
                new
                {
                    key = name, projection = "interactive", altMaps = variants ?? [], transform = new[] { 1, 128, 1, 128 },
                    coordinateRotation = 180, bounds = new[] { new[] { 100, -100 }, new[] { -100, 100 } },
                    svgPath = svg, svgLayer = "Ground",
                    labels = name == "customs"
                        ? new[] { new { position = new[] { 20, -15 }, text = "Dorms", rotation = "6" } }
                        : null,
                },
            },
        };

        return Json(new[]
        {
            Group("customs", "https://assets.tarkov.dev/maps/svg/Customs.svg"),
            Group("factory", "https://assets.tarkov.dev/maps/svg/Factory.svg", ["night-factory"]),
        });
    }
}
