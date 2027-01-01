using System.Text.Json;

namespace TarkovApp.Data.Tests;

/// <summary>Conditions, builds and ways to fail, on made up quests.</summary>
public sealed class DetailTests
{
    private static readonly TarkovData Data = Load();

    private static IReadOnlyList<string> Checks(string objective) =>
        [.. Data.Quests.Find("q-steps")!.Objectives.Single(o => o.Id == objective).Checks.Select(c => $"{c.Kind}: {c.Text}")];

    [Fact]
    public void A_weapon_list_is_named_by_its_group_unless_the_text_names_every_weapon()
    {
        var check = Assert.Single(Data.Quests.Find("q-steps")!.Objectives[0].Checks);

        Assert.Equal(("weapon", "Weapon: one of 3 bolt-action rifles"), (check.Kind, check.Text));
        Assert.Equal(["Rifle One 7.62x54R", "Rifle Two 7.62x54R", "Rifle Three 7.62x54R"], check.Items.Select(i => i.Name));
        Assert.Empty(Checks("o-named")); // "with the R1" names the only weapon
        Assert.Equal(["weapon: Weapon: Rifle One 7.62x54R"], Checks("o-other")); // "with the R11" does not
    }

    [Fact]
    public void A_condition_the_text_states_is_left_out_and_a_different_number_is_kept()
    {
        Assert.Empty(Checks("o-said"));
        Assert.Equal(
            ["distance: Distance: 350 m or more", "time: Time: 21:00 to 05:00 by the raid's clock", "bodyPart: Hit: head or arms"],
            Checks("o-differs"));
        Assert.Equal(["bodyPart: A hit is enough, it need not kill"], Checks("o-hit"));
        Assert.Equal(["effect: You need the Pain effect", "effect: The enemy needs the Stunned effect"], Checks("o-effect"));
        Assert.Equal(["dogTag: Dog tags of level 20 or higher", "durability: Durability: 60 or more"], Checks("o-tags"));
    }

    [Fact]
    public void Gear_for_one_place_is_a_choice_and_gear_for_two_places_is_both()
    {
        Assert.Equal(
            ["wear: Wear: one of 2 armor vests", "wear: Wear: Cap", "notWear: Do not wear: any of 2 helmets"],
            Checks("o-wear"));
        // every pairing of two hats and two rigs: a choice of each
        Assert.Equal(["wear: Wear: one of 2 hats", "wear: Wear: one of 2 rigs"], Checks("o-outfits"));
    }

    [Fact]
    public void Weapon_parts_come_as_choices_or_as_a_set()
    {
        Assert.Equal(["mods: Weapon part: one of 2 suppressors"], Checks("o-choice"));
        Assert.Equal(["mods: Weapon parts, all of them: Can and Scope"], Checks("o-set"));
    }

    [Fact]
    public void An_exit_is_named_as_the_map_shows_it_with_the_endings_that_count()
    {
        Assert.Equal(["exit: Exit: ZB-1011 (Survived only, not Run Through)"], Checks("o-exit"));
        Assert.Equal(["exit: Exit status: Survived or a transit"], Checks("o-leave"));
        Assert.Empty(Checks("o-transit-said"));
        Assert.Equal("ZB-1011", Data.Quests.Find("q-steps")!.Objectives.Single(o => o.Id == "o-exit").ExitName);
    }

    [Fact]
    public void A_build_lists_the_weapon_its_parts_and_the_numbers_that_say_something()
    {
        var build = Data.Quests.Find("q-steps")!.Objectives.Single(o => o.Id == "o-build").Build!;

        Assert.Equal("Rifle One 7.62x54R", build.Weapon.Name);
        Assert.Equal(["Scope"], build.Needs.Select(i => i.ShortName));
        Assert.Equal(["Suppressor", "Foregrip"], build.NeedsAnyOf);
        Assert.Equal(
            [new BuildSpec("Durability", ">=", 60), new BuildSpec("Total recoil", "<=", 300), new BuildSpec("Weight (kg)", "<=", 4.5)],
            build.Specs);
        Assert.All(Data.Quests.Find("q-steps")!.Objectives.Where(o => o.Type != "buildWeapon"), o => Assert.Null(o.Build));
    }

    [Fact]
    public void Ways_to_fail_are_said_in_words_and_exclusions_are_named()
    {
        var quest = Data.Quests.Find("q-fail")!;

        Assert.Equal(
            [
                "Only one of this quest and \"Other, Side\" can be finished",
                "Finishing \"Late\" fails it",
                "Dying, going missing in action or leaving the raid on Customs",
                "Extracting from Customs through ZB-1011",
                "Killing Killa",
                "Your Prapor standing falling to 0 or lower",
                "Using any medicine or stimulant on Customs",
                "Placing the Marker in the wrong place",
                "Lose 4 matches",
            ],
            quest.Fails);
        Assert.Equal(["q-fail"], Data.Quests.Find("q-other")!.FailsWhenComplete);
        Assert.Equal(["Fail Road"], Data.Quests.Find("q-late")!.Closes);
        Assert.Empty(Data.Quests.Find("q-other")!.Closes); // the two exclude each other, said as such
        Assert.Empty(Data.Quests.Find("q-steps")!.Fails);
    }

    [Fact]
    public void Without_item_groups_the_lists_are_counted_and_nothing_is_claimed_about_the_outfit()
    {
        var data = Load(groups: false);
        var steps = data.Quests.Find("q-steps")!.Objectives;

        Assert.Equal("Weapon: one of 3 weapons", steps[0].Checks[0].Text);
        Assert.Equal("Wear gear from this list, as the step says", steps.Single(o => o.Id == "o-wear").Checks[0].Text);
    }

    private static TarkovData Load(bool groups = true)
    {
        using var folder = new TestFolder();
        string Write(string name, object content)
        {
            var path = System.IO.Path.Combine(folder.Path, name + ".json");
            File.WriteAllText(path, JsonSerializer.Serialize(content));
            return path;
        }

        var items = new Dictionary<string, object>();
        var words = new Dictionary<string, string>
        {
            ["g-bolt"] = "Bolt-action rifles", ["g-armor"] = "Body armor", ["g-head"] = "Headgear", ["g-hat"] = "Headwear",
            ["g-rig"] = "Tactical rigs", ["g-plate"] = "Armored rigs", ["g-can"] = "Suppressors", ["g-sight"] = "Sights",
            ["g-pill"] = "Pills", ["g-med"] = "Medication", ["c-can Name"] = "Silencer", ["c-grip Name"] = "Foregrip",
        };
        void Item(string id, string name, string shortName, params string[] categories)
        {
            items[id] = new { name = id + " Name", shortName = id + " ShortName", handbookCategories = groups ? categories : [] };
            words[id + " Name"] = name;
            words[id + " ShortName"] = shortName;
        }

        Item("r1", "Rifle One 7.62x54R", "R1", "g-bolt");
        Item("r2", "Rifle Two 7.62x54R", "R2", "g-bolt");
        Item("r3", "Rifle Three 7.62x54R", "R3", "g-bolt");
        Item("a1", "Vest One", "V1", "g-armor");
        Item("a2", "Vest Two", "V2", "g-armor");
        Item("h1", "Helmet One", "H1", "g-head");
        Item("h2", "Helmet Two", "H2", "g-head");
        Item("cap", "Cap", "Cap", "g-hat");
        Item("ush", "Ushanka", "Ush", "g-hat");
        Item("scav", "Scav Vest", "SVest", "g-rig");
        Item("pc", "Plate Carrier", "PC", "g-plate");
        Item("can", "Can", "Can", "g-can");
        Item("tube", "Tube", "Tube", "g-can");
        Item("scope", "Scope", "Scope", "g-sight");
        Item("pill", "Pill", "Pill", "g-pill", "g-med");
        Item("marker", "Marker", "Marker");

        object Shoot(string id, string text, object? weapons = null, object? more = null)
        {
            words[id] = text;
            var objective = new Dictionary<string, object?> { ["id"] = id, ["type"] = "shoot", ["description"] = id };
            if (weapons is not null)
            {
                objective["usingWeapon"] = weapons;
            }

            foreach (var property in JsonSerializer.SerializeToElement(more ?? new { }).EnumerateObject())
            {
                objective[property.Name] = property.Value;
            }

            return objective;
        }

        object Step(string id, string type, string text, object more)
        {
            var objective = (Dictionary<string, object?>)Shoot(id, text, null, more);
            objective["type"] = type;
            return objective;
        }

        object Worn(params string[] ids) => ids.Select(id => new { id, name = id }).ToArray();
        object Spec(double value, string compare) => new { value, compareMethod = compare };
        var head = "QuestCondition/Elimination/Kill/BodyPart/Head";
        words[head] = "head";
        words["QuestCondition/Elimination/Kill/BodyPart/LeftArm"] = "left arm";
        words["QuestCondition/Elimination/Kill/BodyPart/RightArm"] = "right arm";
        words["Pain"] = "Pain";
        words["Stun"] = "Stunned";
        words["bossKilla"] = "Killa";

        var steps = new[]
        {
            Shoot("o-rifles", "Eliminate Scavs", new[] { "r1", "r2", "r3" }),
            Shoot("o-named", "Eliminate Scavs with the R1", new[] { "r1" }),
            Shoot("o-other", "Eliminate Scavs with the R11", new[] { "r1" }),
            Shoot("o-said", "Eliminate PMCs with headshots from over 40 meters during 21:00-05:00", null,
                new { distance = Spec(40, ">="), timeFromHour = 21, timeUntilHour = 5, bodyParts = new[] { head } }),
            Shoot("o-differs", "Eliminate Sniper Scavs from over 200 meters away", null, new
            {
                distance = Spec(350, ">="), timeFromHour = 21, timeUntilHour = 5,
                bodyParts = new[] { head, "QuestCondition/Elimination/Kill/BodyPart/LeftArm", "QuestCondition/Elimination/Kill/BodyPart/RightArm" },
            }),
            Shoot("o-hit", "Shoot any target", null, new { shotType = "hit" }),
            Shoot("o-effect", "Eliminate PMCs", null, new
            {
                playerHealthEffect = new { bodyParts = new[] { head }, effects = new[] { "Pain" }, time = Spec(0, ">=") },
                enemyHealthEffect = new { effects = new[] { "Stun" } },
            }),
            Step("o-tags", "giveItem", "Hand over the dog tags (Prestige 1 or higher)",
                new { items = new[] { "marker" }, dogTagLevel = 20, minDurability = "60", maxDurability = 100 }),
            Shoot("o-wear", "Eliminate PMCs in gear", null, new
            {
                wearing = new[] { Worn("a1"), Worn("a2"), Worn("cap") },
                notWearing = new[] { new { id = "h1" }, new { id = "h2" } },
            }),
            Shoot("o-outfits", "Eliminate PMCs in Scav gear", null, new
            {
                wearing = new[] { Worn("cap", "scav"), Worn("cap", "pc"), Worn("ush", "scav"), Worn("ush", "pc") },
            }),
            Shoot("o-choice", "Eliminate PMCs with a suppressed rifle", null,
                new { usingWeaponMods = new[] { new[] { "can" }, new[] { "tube" }, Array.Empty<string>() } }),
            Shoot("o-set", "Eliminate PMCs with the parts", null, new { usingWeaponMods = new[] { new[] { "can", "scope" } } }),
            Step("o-exit", "extract", "Survive and extract through the ZB-1011",
                new { exitName = " ZB ", exitStatus = new[] { "ExpBonusSurvived" }, maps = new[] { "m-customs" } }),
            Step("o-leave", "extract", "Survive and extract", new { exitStatus = new[] { "ExpBonusSurvived", "marathon Name" } }),
            Step("o-transit-said", "extract", "Use the transit to Factory", new { exitStatus = new[] { "marathon Name" } }),
            Step("o-build", "buildWeapon", "Modify the rifle", new
            {
                item = "r1", containsAll = new[] { "scope" }, containsCategory = new[] { "c-can", "c-grip" },
                buildAttributes = new Dictionary<string, object>
                {
                    ["weight"] = Spec(4.5, "<="), ["recoil"] = Spec(300, "<="), ["durability"] = Spec(60, ">="),
                    ["ergonomics"] = Spec(0, ">="),
                },
            }),
        };

        object Task(string id, string name, object[] objectives, params object[] fails)
        {
            words[id + " name"] = name;
            return new { id, name = id + " name", trader = "t1", objectives, failConditions = fails, factionName = "Any" };
        }

        object Done(string task) => new { type = "taskStatus", task, status = new[] { "complete" } };
        words["o-lose"] = "Failure Condition: Lose 4 matches";
        var tasks = new Dictionary<string, object>
        {
            ["q-steps"] = Task("q-steps", "Steps", steps),
            ["q-other"] = Task("q-other", "Other, Side", [], Done("q-fail")),
            ["q-late"] = Task("q-late", "Late", []),
            ["q-fail"] = Task("q-fail", "Fail Road",
                [new { id = "o-lose", type = "visit", description = "o-lose" }],
                Done("q-other"),
                Done("q-late"),
                new { type = "extract", maps = new[] { "m-customs" }, exitStatus = new[] { "ExpBonusKilled", "ExpBonusLeft", "ExpBonusMissingInAction" } },
                new { type = "extract", maps = new[] { "m-customs" }, exitName = "ZB", exitStatus = new[] { "ExpBonusSurvived" } },
                new { type = "shoot", shotType = "kill", targetNames = new[] { "bossKilla" } },
                new { type = "traderStanding", trader = "t1", value = 0, compareMethod = "<=" },
                new { type = "useItem", useAny = new[] { "pill" }, maps = new[] { "m-customs" } },
                new { type = "plantItem", items = new[] { "marker" } },
                new { type = "visit" }),
        };

        var files = new PayloadFiles(
            Write("tasks", new { data = new { tasks } }),
            Write("tasks_en", new { data = words }),
            Write("maps", new
            {
                data = new
                {
                    maps = new Dictionary<string, object>
                    {
                        ["m-customs"] = new
                        {
                            id = "m-customs", name = "m Name", normalizedName = "customs",
                            extracts = new[] { new { id = "x", name = "ZB", faction = "pmc", position = new { x = 1, y = 0, z = 1 } } },
                        },
                    },
                },
            }),
            Write("maps_en", new { data = new Dictionary<string, string> { ["m Name"] = "Customs", ["ZB"] = "ZB-1011" } }),
            Write("mapcfg", Array.Empty<object>()),
            Items: Write("items", new { data = new { items } }),
            ItemsEn: Write("items_en", new { data = words }),
            Traders: Write("traders", new { data = new Dictionary<string, object> { ["t1"] = new { id = "t1", name = "t1 Nickname" } } }),
            TradersEn: Write("traders_en", new { data = new Dictionary<string, string> { ["t1 Nickname"] = "Prapor" } }));
        return TarkovData.LoadFilesAsync(GameMode.Pve, files).GetAwaiter().GetResult();
    }
}
