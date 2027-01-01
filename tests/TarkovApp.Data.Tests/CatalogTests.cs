namespace TarkovApp.Data.Tests;

public sealed class CatalogTests
{
    private static readonly TarkovData Data = Fixtures.Load();

    private static Quest Quest(string id) => Data.Quests.Find(id)!;

    [Fact]
    public void Quests_have_names_traders_and_a_derived_type()
    {
        var quest = Quest("q1");

        Assert.Equal("Delivery", quest.Name);
        Assert.Equal("side", quest.Group);
        Assert.Equal(new Trader("t1", "Prapor", "https://assets.tarkov.dev/t1.webp"), quest.Trader);
        Assert.Equal("placement", quest.Type);
        Assert.Equal("elimination", Quest("q2").Type);
        Assert.Equal("exploration", Quest("q3").Type); // the optional mark does not count
        Assert.Equal(2, quest.LoyaltyLevel);
        Assert.Equal(5, quest.MinLevel);
        Assert.Null(Quest("q2").MinLevel);
        Assert.Null(quest.Description);
        Assert.Equal("https://assets.tarkov.dev/q1.webp", quest.ImageUrl);
        Assert.Equal("https://escapefromtarkov.fandom.com/wiki/Delivery", quest.WikiUrl);
        Assert.Equal("USEC", Quest("q2").Faction);
    }

    [Fact]
    public void Untrusted_addresses_and_missing_translations_are_not_passed_on()
    {
        Assert.Null(Quest("q2").WikiUrl);
        Assert.Null(Data.Items.Find("i-money")!.IconUrl);
        Assert.Equal("BTR Driver", Quest("q2").Trader.Name);
        Assert.Null(Quest("q2").Trader.ImageUrl); // not https
    }

    [Fact]
    public void Maps_of_a_quest_are_base_maps_with_the_main_map_first()
    {
        Assert.Equal(["customs", "factory"], Quest("q1").Maps.Select(m => m.Map));
        Assert.Equal(["Customs", "Factory"], Quest("q1").Maps.Select(m => m.Name));
        Assert.Equal(["customs", "end-of-the-line"], Quest("q3").Maps.Select(m => m.Map));
        Assert.Equal("customs", Quest("q3").MainMap);
    }

    [Fact]
    public void Objectives_resolve_items_targets_and_positions()
    {
        var find = Quest("q1").Objectives[0];
        Assert.Equal("Find the case", find.Text);
        Assert.Equal(1, find.Target);
        Assert.True(find.InRaid);
        var item = Assert.Single(find.Items);
        Assert.Equal(("qi1", "Secret case", "Case"), (item.Id, item.Name, item.ShortName));
        Assert.Equal("https://assets.tarkov.dev/qi1-icon.webp", item.IconUrl);

        // The same zone listed for both Factory variants counts once.
        var plant = Quest("q1").Objectives[1];
        Assert.Equal(["factory"], plant.Maps);
        var position = Assert.Single(plant.Positions);
        Assert.Equal("factory", position.Map);
        Assert.Equal(3, position.Outline!.Count);

        var findItem = Quest("q3").Objectives[0];
        Assert.True(findItem.FoundInRaid);
        Assert.Equal(4, findItem.Target);
        Assert.Equal(["Roubles", "MS2000 Marker"], findItem.Items.Select(i => i.Name));
        Assert.All(findItem.Items, i => Assert.Equal((4, true), (i.Count, i.FoundInRaid)));
        Assert.False(Quest("q3").Objectives[1].InRaid); // hand-in
        Assert.Empty(Quest("q3").Objectives[4].Items); // a sell list of thousands is not expanded

        // Any one of several items counts; a single item, a marker or a weapon's parts are not a choice.
        Assert.True(findItem.AnyItem);
        Assert.True(Quest("q3").Objectives[1].AnyItem);
        Assert.False(find.AnyItem);
        Assert.False(Quest("q3").Objectives[2].AnyItem);
        Assert.False(Quest("q3").Objectives[4].AnyItem);
    }

    [Fact]
    public void Traders_are_found_by_id()
    {
        Assert.Equal("Prapor", Data.FindTrader("t1")!.Name);
        Assert.Equal("BTR Driver", Data.FindTrader("t2")!.Name);
        Assert.Null(Data.FindTrader("nobody"));
        Assert.Null(Data.FindTrader(null));
    }

    [Fact]
    public void Objective_maps_fall_back_to_the_quest_map_for_in_raid_work()
    {
        Assert.Equal(["customs"], Quest("q3").Objectives[0].Maps); // findItem, no maps
        Assert.Empty(Quest("q3").Objectives[1].Maps); // hand-in
        Assert.Empty(Quest("q2").Objectives[0].Maps); // any map
        Assert.Equal(["factory"], Quest("q2").Objectives[1].Maps); // night-factory
    }

    [Fact]
    public void Conditions_describe_a_kill()
    {
        Assert.Equal(
            "Target: Killa · Hit: head · From at least 40 m · With Marker · With the listed gear · Between 21:00 and 05:00",
            Quest("q2").Objectives[0].Conditions);
        Assert.Equal("Exit: ZB-1011 · Survive the raid", Quest("q2").Objectives[2].Conditions);
        Assert.Equal("ZB-1011", Quest("q2").Objectives[2].ExitName);
    }

    [Fact]
    public void Keys_start_items_and_rewards_become_items()
    {
        var quest = Quest("q1");

        Assert.Equal(["Dorm key"], quest.RequiredKeys.Select(k => k.Name));
        Assert.Equal(("customs", "i-key"), (quest.NeededKeys.Single().Map, quest.NeededKeys.Single().KeyIds.Single()));
        Assert.Equal(("MS2000 Marker", 2), (quest.StartItems.Single().Name, quest.StartItems.Single().Count));

        Assert.Equal(
            [
                "+1,000 XP", "Prapor standing +0.25", "15,000 × Roubles",
                "Unlocks buying MS2000 Marker from Prapor at loyalty level 2",
                "Unlocks crafting MS2000 Marker in Workbench level 1", "Surgery +1", "Unlocks the trader BTR Driver",
                "Achievement: Courier", "Customization: Floor",
            ],
            quest.Rewards.Select(r => r.Text));
        Assert.Equal("item", quest.Rewards[2].Kind);
        Assert.Equal(15000, quest.Rewards[2].Item!.Count);
        Assert.Null(quest.Rewards[0].Item);
    }

    [Fact]
    public void Map_variants_are_folded_into_the_base_map()
    {
        var factory = Data.Maps.Find("night-factory")!;

        Assert.Equal("factory", factory.Map);
        Assert.Equal("Factory", factory.Name);
        Assert.Equal(["night-factory"], factory.Variants);
        Assert.Same(factory, Data.Maps.Find("factory4_night"));
        Assert.Same(factory, Data.Maps.Find("m-night"));
        Assert.Same(Data.Maps.Find("customs"), Data.Maps.Find("bigmap"));
        Assert.Null(Data.Maps.Find("nowhere"));
        Assert.Equal(["Customs", "End of the Line", "Factory", "The Lab"], Data.Maps.All.Select(m => m.Name));

        // Gate 3 is in both, the variant's copy without a faction; Hatch only exists at night.
        Assert.Equal(["Gate 3", "Hatch"], factory.Extracts.Select(e => e.Name));
        Assert.Equal("pmc", factory.Extracts[0].Faction);
        Assert.Null(factory.Extracts[1].Faction);
        var cultists = Assert.Single(factory.Bosses);
        Assert.Equal(("Cultist Priest", "Night Factory"), (cultists.BossName, cultists.OnlyOn));
    }

    [Fact]
    public void Pmc_and_scav_exits_with_one_name_and_spot_are_both_kept()
    {
        var exits = Data.Maps.Find("customs")!.Extracts.Where(e => e.Name == "ZB-1011").ToList();

        Assert.Equal(["pmc", "scav"], exits.Select(e => e.Faction));
        Assert.Equal(["x1", "x1"], exits.Select(e => e.Id)); // the data's ids are not unique
        Assert.Equal(
            ["extract:customs:x1:pmc", "extract:customs:x1:scav"],
            Data.Pins.Detail("customs", [])!.Pins.Where(p => p.Title == "ZB-1011").Select(p => p.Id));
    }

    [Fact]
    public void A_transit_without_a_translation_is_named_after_its_target()
    {
        Assert.Equal("Transit to Customs", Data.Maps.Find("factory")!.Transits.Single().Name);
    }

    [Fact]
    public void Drawings_come_as_svg_tiles_or_none()
    {
        var customs = Data.Maps.Find("customs")!.Projection;
        Assert.Equal("svg", customs.Kind);
        Assert.Equal("https://assets.tarkov.dev/maps/svg/Customs.svg", customs.Url);
        Assert.Equal((180.0, 256, 1, 6), (customs.Rotation, customs.TileSize, customs.MinZoom, customs.MaxZoom));
        Assert.Equal(("Shebuka", "CC BY-NC-SA 4.0"), (customs.Author, customs.Licence));
        Assert.NotNull(customs.SvgBounds);
        Assert.NotNull(customs.Transform);

        var lab = Data.Maps.Find("the-lab")!;
        Assert.Equal("tiles", lab.Projection.Kind);
        Assert.Contains("{z}", lab.Projection.Url, StringComparison.Ordinal);
        Assert.Equal(175, lab.Projection.TileSize);
        Assert.Null(lab.Projection.Licence);

        var end = Data.Maps.Find("end-of-the-line")!;
        Assert.False(end.Drawable);
        Assert.Equal("none", end.Projection.Kind);
        Assert.Empty(end.Floors);
    }

    [Fact]
    public void Place_names_keep_position_turn_size_and_heights()
    {
        var labels = Data.Maps.Find("customs")!.Labels;

        // The two broken entries of the config (blank text, one coordinate) are left out.
        Assert.Equal(
            [
                new MapLabel("Dorms", 20, -15, 0, null, null, null),
                new MapLabel("Main Bridge", -69, 9, 6, 90, null, null), // rotation written as a string
                new MapLabel("Marked Room", 5, 5, -9, 60, 6, 3),
            ],
            labels);
        Assert.Empty(Data.Maps.Find("factory")!.Labels);
    }

    [Fact]
    public void Floors_start_with_the_base_and_keep_svg_and_tile_layers()
    {
        var floors = Data.Maps.Find("customs")!.Floors;

        Assert.Equal(["base", "2nd-floor", "3rd-floor"], floors.Select(f => f.Id));
        Assert.Equal("Ground_Level", floors[0].SvgLayer);
        Assert.Equal([-10.0, 3.0], floors[0].Extents.Single().Height);
        Assert.Null(floors[0].Extents.Single().Bounds);
        Assert.Equal("Second_Floor", floors[1].SvgLayer);
        Assert.Equal("dorms", floors[1].Extents.Single().Bounds!.Single().Name);
        Assert.Null(floors[2].SvgLayer); // a tile-only floor over an SVG base
        Assert.NotNull(floors[2].TileUrl);
        Assert.All(Data.Maps.Find("the-lab")!.Floors, f => Assert.Null(f.SvgLayer));
    }

    [Fact]
    public void Hideout_requirements_carry_counts_and_found_in_raid()
    {
        var station = Assert.Single(Data.Items.Hideout);

        Assert.Equal("Workbench", station.Name);
        var level = Assert.Single(station.Levels);
        Assert.Equal((2, true), (level.Items[0].Count, level.Items[0].FoundInRaid));
        Assert.False(level.Items[1].FoundInRaid);
    }

    [Fact]
    public void Unknown_items_never_show_a_translation_key()
    {
        var unknown = Data.Items.Get("nothing");

        Assert.Equal("Unknown item", unknown.Name);
        Assert.Null(unknown.IconUrl);
    }

    [Fact]
    public async Task Without_the_optional_files_names_and_icons_still_resolve()
    {
        var files = Fixtures.Files with { Items = null, Traders = null, TradersEn = null, Hideout = null, HideoutEn = null };

        var data = await TarkovData.LoadFilesAsync(GameMode.Regular, files);

        Assert.Equal("Dorm key", data.Items.Find("i-key")!.Name);
        Assert.Equal("https://assets.tarkov.dev/i-key-icon.webp", data.Items.Find("i-key")!.IconUrl);
        Assert.Equal("Unknown trader", data.Quests.Find("q1")!.Trader.Name);
        Assert.Empty(data.Items.Hideout);
    }
}
