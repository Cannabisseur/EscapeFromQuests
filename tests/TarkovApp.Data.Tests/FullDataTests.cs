using System.Text.Json;
using System.Text.RegularExpressions;

namespace TarkovApp.Data.Tests;

/// <summary>Skipped when the full payload copies are not on this PC.</summary>
internal sealed class FullDataFactAttribute : FactAttribute
{
    private static readonly string[] Names =
    [
        "tasks_pve.json", "tasks_en_pve.json", "maps.json", "maps_en.json", "items_en.json", "traders.json",
        "hideout.json", "mapcfg.json",
    ];

    public FullDataFactAttribute()
    {
        var missing = Names.Where(name => !File.Exists(Path.Combine(Folder, name))).ToList();
        if (missing.Count > 0)
        {
            Skip = $"TARKOV_FULL_DATA names no folder with the data of 2026-12-31 (missing {string.Join(", ", missing)}).";
        }
    }

    public static string Folder =>
        Environment.GetEnvironmentVariable("TARKOV_FULL_DATA") ?? "";
}

/// <summary>Checks against full copies of the real data: PvE tasks, regular-mode maps, items, traders and hideout.</summary>
public sealed partial class FullDataTests
{
    /// <summary>viewBox sizes of the SVG maps on assets.tarkov.dev, 2026-12-31.</summary>
    private static readonly Dictionary<string, (double Width, double Height)> ViewBoxes = new()
    {
        ["streets-of-tarkov"] = (605.32395, 831.57753),
        ["ground-zero"] = (348.92543, 488.44792),
        ["customs"] = (1062.4827, 535.17401),
        ["factory"] = (130.81831, 141.23242),
        ["interchange"] = (1127.6852, 947.02582),
        ["lighthouse"] = (1059.3752, 1722.9499),
        ["reserve"] = (827.28742, 761.16437),
        ["shoreline"] = (1559.5717, 1032.4935),
        ["terminal"] = (887.70096, 1043.9554),
        ["woods"] = (1472.7926, 1420.5995),
    };

    /// <summary>Pins that are drawn although they fall outside their map's image.</summary>
    private static readonly string[] OutsideTheImage =
    [
        // Outside the map's bounds by a few units.
        "customs extract Railroad Passage (Flare)",
        "woods extract RUAF Gate",
        "ground-zero extract Pinewood Basement (Co-Op)",
        // Inside bounds, but these SVGs are stretched over a tighter rectangle (svgBounds).
        "factory extract Courtyard Gate",
        "interchange extract Path to River (Flare)",
        "interchange transit Transit to Customs",
        "interchange transit Transit to Streets of Tarkov",
    ];

    private static readonly Lazy<TarkovData> Loaded = new(() => TarkovData.LoadFilesAsync(GameMode.Pve, new PayloadFiles(
        Full("tasks_pve.json"), Full("tasks_en_pve.json"), Full("maps.json"), Full("maps_en.json"), Full("mapcfg.json"),
        Items: File.Exists(Full("items.json")) ? Full("items.json") : null,
        ItemsEn: Full("items_en.json"), Traders: Full("traders.json"), Hideout: Full("hideout.json"))).GetAwaiter().GetResult());

    private static TarkovData Data => Loaded.Value;

    private static string Full(string name) => Path.Combine(FullDataFactAttribute.Folder, name);

    private static string[] AllQuests => [.. Data.Quests.All.Select(q => q.Id)];

    [FullDataFact]
    public void Place_names_come_through_for_every_map_that_has_them()
    {
        var counts = Data.Maps.All.ToDictionary(map => map.Map, map => map.Labels.Count);

        Assert.Equal((24, 77, 27), (counts["customs"], counts["interchange"], counts["factory"]));
        Assert.Equal((0, 0, 0), (counts["icebreaker"], counts["the-labyrinth"], counts["terminal"]));
        Assert.Equal(303, counts.Values.Sum());
    }

    [FullDataFact]
    public void PvE_counts_match_the_research()
    {
        var objectives = Data.Quests.All.SelectMany(q => q.Objectives).ToList();

        Assert.Equal(523, Data.Quests.All.Count);
        Assert.Equal(1450, objectives.Count);
        Assert.Equal(1450, objectives.Select(o => o.Id).Distinct().Count()); // PinBuilder takes a flat set of done ids
        Assert.Equal(564 + 2, objectives.Count(o => o.Positions.Count > 0)); // two placed by hand (corrections.json)
        Assert.Equal(247, Data.Quests.All.Count(q => q.Objectives.Any(o => o.Positions.Count > 0)));
    }

    [FullDataFact]
    public void Maps_are_the_base_maps_with_two_that_have_no_drawing()
    {
        Assert.Equal(
            ["end-of-the-line", "ground-zero-tutorial"],
            Data.Maps.All.Where(m => !m.Drawable).Select(m => m.Map).Order(StringComparer.Ordinal));
        Assert.Equal(13, Data.Maps.All.Count(m => m.Drawable));
        Assert.Equal(["icebreaker", "the-lab", "the-labyrinth"],
            Data.Maps.All.Where(m => m.Projection.Kind == "tiles").Select(m => m.Map).Order(StringComparer.Ordinal));
        Assert.Equal("factory", Data.Maps.Find("night-factory")!.Map);
        Assert.Equal("ground-zero", Data.Maps.Find("ground-zero-21")!.Map);
        Assert.Equal("the-lab", Data.Maps.Find("the-lab-dark")!.Map);

        // The location names the game writes to its logs.
        foreach (var nameId in new[]
        {
            "bigmap", "factory4_day", "factory4_night", "Woods", "Shoreline", "Interchange", "RezervBase", "laboratory",
            "Lighthouse", "TarkovStreets", "Sandbox", "Sandbox_high", "Sandbox_start",
        })
        {
            Assert.NotNull(Data.Maps.Find(nameId));
        }
    }

    [FullDataFact]
    public void Every_exit_of_a_base_map_is_kept_with_its_faction()
    {
        using var maps = JsonDocument.Parse(File.ReadAllText(Full("maps.json")));
        using var words = JsonDocument.Parse(File.ReadAllText(Full("maps_en.json")));
        var english = words.RootElement.GetProperty("data");
        var lost = new List<string>();
        var listed = 0;
        foreach (var map in maps.RootElement.GetProperty("data").GetProperty("maps").EnumerateObject().Select(p => p.Value))
        {
            var info = Data.Maps.Find(map.GetProperty("id").GetString())!;
            if (info.Map != map.GetProperty("normalizedName").GetString())
            {
                continue; // a variant; it repeats the base map's exits
            }

            foreach (var extract in map.GetProperty("extracts").EnumerateArray())
            {
                var key = extract.GetProperty("name").GetString()!;
                var name = english.TryGetProperty(key, out var text) ? text.GetString()!.Trim() : key.Trim();
                var faction = extract.GetProperty("faction").GetString();
                listed++;
                if (!info.Extracts.Any(e => e.Name == name && e.Faction == faction))
                {
                    lost.Add($"{info.Map}: {name} ({faction})");
                }
            }
        }

        Assert.True(listed > 150, $"only {listed} exits");
        Assert.Empty(lost);
    }

    [FullDataFact]
    public void Every_extract_and_pin_projects_inside_its_image()
    {
        var outside = new List<string>();
        var drawn = 0;
        var quests = AllQuests;
        foreach (var map in Data.Maps.All.Where(m => m.Drawable))
        {
            foreach (var pin in Data.Pins.Detail(map.Map, quests)!.Pins)
            {
                double x, y, width, height;
                if (map.Projection.Kind == "svg")
                {
                    Assert.True(ViewBoxes.TryGetValue(map.Map, out var box), $"No viewBox recorded for {map.Map}.");
                    (width, height) = box;
                    (x, y) = MapProjection.ToSvg(map.Projection, width, height, pin.X, pin.Z);
                }
                else
                {
                    width = height = map.Projection.TileSize!.Value;
                    (x, y) = MapProjection.ToTilePixel(map.Projection, pin.X, pin.Z, 0);
                }

                drawn++;
                if (x < 0 || y < 0 || x > width || y > height)
                {
                    outside.Add($"{map.Map} {pin.Kind} {pin.Title}");
                }

                Assert.True(MapProjection.OutsideBounds(map.Projection, pin.X, pin.Z) <= PinBuilder.FarOutsideBounds);
            }
        }

        Assert.True(drawn > 900, $"only {drawn} pins");
        Assert.Equal(OutsideTheImage.Order(), outside.Distinct().Order());
    }

    [FullDataFact]
    public void Ground_Zero_points_far_off_the_map_are_dropped()
    {
        var names = Data.Pins.Detail("ground-zero", [])!.Pins.Select(p => p.Title).ToList();

        Assert.DoesNotContain("UN Roadblock South", names);
        Assert.DoesNotContain("Scav Bunker", names);
        Assert.Contains("Pinewood Basement (Co-Op)", names);
        Assert.Equal(2, Data.Maps.Find("ground-zero")!.Extracts.Count(e =>
            MapProjection.OutsideBounds(Data.Maps.Find("ground-zero")!.Projection, e.Position.X, e.Position.Z) > 0));
    }

    [FullDataFact]
    public void Every_positioned_objective_is_pinned_or_listed()
    {
        var quests = AllQuests;
        var details = Data.Maps.All.ToDictionary(m => m.Map, m => Data.Pins.Detail(m.Map, quests)!);
        var pinned = details.Values.SelectMany(d => d.Pins).Where(p => p.Kind == "objective")
            .Select(p => p.ObjectiveId!).ToHashSet();

        foreach (var objective in Data.Quests.All.SelectMany(q => q.Objectives).Where(o => o.Positions.Count > 0))
        {
            foreach (var position in objective.Positions)
            {
                var detail = details[position.Map];
                if (detail.Projection.Kind == "none")
                {
                    Assert.Contains(detail.Unplaced, u => u.ObjectiveId == objective.Id);
                }
                else
                {
                    Assert.Contains(detail.Pins, p => p.Kind == "objective" && p.ObjectiveId == objective.Id);
                }
            }
        }

        // The one with a spot on End of the Line has others on drawable maps, so all 566 get a pin somewhere.
        Assert.Equal(566, pinned.Count);
    }

    [FullDataFact]
    public void Every_named_exit_is_linked_to_its_extract_or_transit()
    {
        var exits = Data.Quests.All.SelectMany(q => q.Objectives.Where(o => o.ExitKey is not null).Select(o => (Quest: q, Objective: o)))
            .ToList();

        var unlinked = exits
            .Where(e => !Data.Pins.ObjectivePinIds(e.Quest.Id).ContainsKey(e.Objective.Id))
            .Select(e => $"{e.Quest.Name}: {e.Objective.ExitName}")
            .ToList();

        Assert.Equal(23 + 16, exits.Count); // the data's own and those corrections.json fills in
        Assert.Empty(unlinked);
    }

    [FullDataFact]
    public void Pin_ids_are_unique_and_every_objective_reference_resolves()
    {
        var quests = AllQuests;
        var ids = new HashSet<string>();
        foreach (var map in Data.Maps.All)
        {
            var detail = Data.Pins.Detail(map.Map, quests)!;
            Assert.All(detail.Pins, p => Assert.True(ids.Add(p.Id), "twice: " + p.Id));
            Assert.All(detail.Unplaced, u => Assert.False(string.IsNullOrWhiteSpace(u.Hint)));
            Assert.All(detail.Unplaced, u => Assert.True(Data.Quests.Find(u.QuestId)!.Objectives.Single(o => o.Id == u.ObjectiveId).InRaid));
        }

        foreach (var quest in quests)
        {
            foreach (var pins in Data.Pins.ObjectivePinIds(quest).Values)
            {
                Assert.Equal(pins.Count, pins.Distinct().Count());
                Assert.All(pins, id => Assert.Contains(id, ids));
            }
        }
    }

    [FullDataFact]
    public void Names_resolve_and_no_translation_keys_are_shown()
    {
        var items = Data.Quests.All.SelectMany(q => q.RequiredKeys.Concat(q.StartItems)
            .Concat(q.Objectives.SelectMany(o => o.Items))
            .Concat(q.Rewards.Select(r => r.Item).OfType<Item>())).ToList();
        Assert.DoesNotContain(items, i => i.Name == "Unknown item");
        Assert.DoesNotContain(Data.Items.Hideout.SelectMany(s => s.Levels).SelectMany(l => l.Items), i => i.Name == "Unknown item");
        Assert.DoesNotContain(Data.Quests.All, q => q.Trader.Name == "Unknown trader");

        var shown = items.Select(i => i.Name)
            .Concat(Data.Quests.All.Select(q => q.Name))
            .Concat(Data.Quests.All.Select(q => q.Trader.Name))
            .Concat(Data.Quests.All.SelectMany(q => q.Objectives).Select(o => o.Text))
            .Concat(Data.Quests.All.SelectMany(q => q.Objectives).Select(o => o.Conditions ?? ""))
            .Concat(Data.Quests.All.SelectMany(q => q.Rewards).Select(r => r.Text))
            .Concat(Data.Quests.All.SelectMany(q => q.Rules).Select(r => r.Text))
            .Concat(Data.Maps.All.SelectMany(m => m.Extracts).Select(e => e.Name))
            .Concat(Data.Maps.All.SelectMany(m => m.Transits).Select(e => e.Name))
            .Concat(Data.Maps.All.SelectMany(m => m.Bosses).Select(b => $"{b.BossName}; {b.ZoneName}"));
        var keys = shown.Where(text => TranslationKey().IsMatch(text) || text.Contains('\n') || text == "(no description)")
            .Distinct()
            .ToList();
        Assert.Empty(keys);
    }

    [FullDataFact]
    public void The_BTR_has_named_stops_on_three_maps()
    {
        var stops = Data.Maps.All.Where(map => map.BtrStops.Count > 0).ToDictionary(map => map.Map, map => map.BtrStops);

        Assert.Equal(["lighthouse", "streets-of-tarkov", "woods"], stops.Keys.Order());
        Assert.Equal((8, 6, 5), (stops["lighthouse"].Count, stops["streets-of-tarkov"].Count, stops["woods"].Count));
        Assert.Contains("Scav Bunker", stops["woods"].Select(stop => stop.Name));
        Assert.DoesNotContain("BTR stop", stops.Values.SelectMany(list => list).Select(stop => stop.Name));
        Assert.All(stops, map => Assert.Equal(
            map.Value.Count, Data.Pins.Detail(map.Key, [])!.Pins.Count(pin => pin is { Kind: "btr", QuestId: null })));
    }

    [FullDataFact]
    public async Task The_real_payloads_pass_the_built_in_checks_and_are_stored_trimmed()
    {
        using var folder = new TestFolder();
        var server = new FakeServer();
        foreach (var (endpoint, file) in new[]
        {
            ("tasks", "tasks_pve.json"), ("tasks_en", "tasks_en_pve.json"), ("maps", "maps.json"), ("maps_en", "maps_en.json"),
            ("items_en", "items_en.json"), ("traders", "traders.json"), ("hideout", "hideout.json"),
        })
        {
            server.Serve("https://json.tarkov.dev/pve/" + endpoint, File.ReadAllText(Full(file)), $"W/\"{endpoint}\"");
        }

        server.Serve(
            "https://raw.githubusercontent.com/the-hideout/tarkov-dev/main/src/data/maps.json",
            File.ReadAllText(Full("mapcfg.json")), "W/\"mapcfg\"");
        var client = server.Client(folder.Path, new TarkovDataOptions { AddedQuests = false });

        var report = await client.RefreshAsync(GameMode.Pve);

        Assert.Equal(
            ["hideout", "items_en", "mapcfg", "maps", "maps_en", "tasks", "tasks_en", "traders"],
            report.Endpoints.Where(e => e.Status == EndpointStatus.Updated).Select(e => e.Name).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(report.Endpoints, e => e.Status == EndpointStatus.Rejected);
        var data = client.TryLoad(GameMode.Pve)!;
        Assert.Equal(523, data.Quests.All.Count);
        Assert.Equal(566, data.Quests.All.SelectMany(q => q.Objectives).Count(o => o.Positions.Count > 0));

        // What a start of the app reads, against what was downloaded.
        long stored = Directory.GetFiles(folder.Path, "*.json", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        long downloaded = new[] { "tasks_pve.json", "tasks_en_pve.json", "maps.json", "maps_en.json", "items_en.json", "traders.json", "hideout.json", "mapcfg.json" }
            .Sum(name => new FileInfo(Full(name)).Length);
        Assert.True(stored < downloaded / 3, $"stored {stored:N0} of {downloaded:N0} bytes");
    }

    [GeneratedRegex(@"[0-9a-f]{24}|\b(Name|Nickname|ShortName|Description)$|^(tr|ex)_[a-z]")]
    private static partial Regex TranslationKey();
}
