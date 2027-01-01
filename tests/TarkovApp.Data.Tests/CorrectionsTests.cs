using System.Text.Json;
using System.Text.RegularExpressions;
using TarkovApp.Data.Catalog;
using TarkovApp.Data.Download;
using TarkovApp.Data.Payloads;

namespace TarkovApp.Data.Tests;

public sealed class CorrectionsTests
{
    private const string Quest = "aaaaaaaaaaaaaaaaaaaaaaaa";
    private const string Step = "bbbbbbbbbbbbbbbbbbbbbbbb";

    private static JsonElement Json(string text) => JsonSerializer.Deserialize<JsonElement>(text);

    private static Correction Entry(string field, string expected, string value, params string[] modes) => new(
        Quest, Step, field, Json(expected), Json(value), "why", ["https://example.org/a"], "2027-01-01",
        modes.Length == 0 ? null : modes);

    private static (RawData Raw, ObjectiveDto Step) Payload(Action<ObjectiveDto>? change = null)
    {
        var step = new ObjectiveDto { Id = Step, Description = Step, Type = "visit" };
        change?.Invoke(step);
        var raw = new RawData(
            new TasksData { Tasks = new() { [Quest] = new TaskDto { Id = Quest, Objectives = [step] } } },
            new() { [Step] = "Find 3 things" },
            new MapsData
            {
                Maps = new()
                {
                    ["1"] = new MapDto { Id = "1", NormalizedName = "customs" },
                    ["2"] = new MapDto { Id = "2", NormalizedName = "woods" },
                },
            },
            new(), [], null, null, null, null, null, null);
        return (raw, step);
    }

    private static int Apply(RawData raw, Correction correction) =>
        Corrections.Apply([correction], GameMode.Pve, raw).Count;

    [Fact]
    public void Wrong_keys_are_put_right_only_while_the_data_still_has_them()
    {
        var (raw, step) = Payload(s => s.RequiredKeys = [["old"]]);
        var correction = Entry("keys", "[[\"old\"]]", "[[\"new\"]]");
        Assert.Equal(1, Apply(raw, correction));
        Assert.Equal(["new"], Assert.Single(step.RequiredKeys!));
        Assert.Equal(0, Apply(raw, correction));

        var (none, free) = Payload();
        Assert.Equal(0, Apply(none, correction));
        Assert.Equal(1, Apply(none, Entry("keys", "[]", "[[\"new\"]]")));
        Assert.Single(free.RequiredKeys!);
    }

    [Fact]
    public void Every_entry_of_the_file_is_complete()
    {
        Assert.NotEmpty(Corrections.Known);
        Assert.All(Corrections.Known, c =>
        {
            Assert.Matches("^[0-9a-f]{24}$", c.Quest);
            Assert.Contains(c.Field, new[] { "text", "exit", "maps", "places", "keys", "unlock" });
            if (c.Field == "unlock")
            {
                Assert.Null(c.Objective); // it is about the whole quest
                Assert.False(string.IsNullOrWhiteSpace(c.Value.GetString()));
            }
            else
            {
                Assert.Matches("^[0-9a-f]{24}$", c.Objective);
            }

            Assert.NotEqual(c.Expected.GetRawText(), c.Value.GetRawText());
            Assert.False(string.IsNullOrWhiteSpace(c.Reason));
            Assert.NotEmpty(c.Sources);
            Assert.All(c.Sources, source => Assert.StartsWith("https://", source));
            Assert.Matches(new Regex(@"^20\d\d-\d\d-\d\d$"), c.Date);
        });
        Assert.Equal(
            Corrections.Known.Count,
            Corrections.Known.Select(c => (c.Quest, c.Objective, c.Field)).Distinct().Count());
        // A place added by hand says how far off it may be.
        Assert.All(Corrections.Known.Where(c => c.Field == "places"), c =>
            Assert.All(c.Value.EnumerateArray(), place => Assert.InRange(place.GetProperty("radius").GetDouble(), 1, 50)));
    }

    [Fact]
    public void An_unlock_adds_a_requirement_to_the_quest_once()
    {
        var (raw, _) = Payload();
        var correction = new Correction(
            Quest, null, "unlock", Json("null"), Json("\"Only for owners\""), "why", ["https://example.org/a"], "2027-01-01");

        Assert.Equal(1, Apply(raw, correction));
        Assert.Equal(0, Apply(raw, correction));
        Assert.Equal(["Only for owners"], raw.Tasks.Tasks![Quest].AddedRequirements);
    }

    [FullDataFact]
    public async Task The_edition_quest_says_who_may_have_it()
    {
        static string Full(string name) => Path.Combine(FullDataFactAttribute.Folder, name);
        var data = await TarkovData.LoadFilesAsync(GameMode.Pve, new PayloadFiles(
            Full("tasks_pve.json"), Full("tasks_en_pve.json"), Full("maps.json"), Full("maps_en.json"), Full("mapcfg.json")));
        var quest = data.Quests.Find("666314b4d7f171c4c20226c3")!;

        var added = Assert.Single(Requirements.Evaluate(quest), r => r.Kind == "other");

        Assert.Contains("Edge of Darkness", added.Text);
        Assert.Null(added.Met); // the app does not know the edition
    }

    [Fact]
    public void A_text_is_changed_only_while_it_reads_as_expected()
    {
        var (raw, _) = Payload();
        var correction = Entry("text", "\"Find 3 things\"", "\"Find 2 things\"");

        Assert.Equal(1, Apply(raw, correction));
        Assert.Equal("Find 2 things", raw.TasksEn[Step]);

        // The data says something else now (put right upstream, or changed): hands off.
        Assert.Equal(0, Apply(raw, correction));
        Assert.Equal("Find 2 things", raw.TasksEn[Step]);
    }

    [Fact]
    public void A_missing_exit_is_filled_in_and_an_exit_of_the_data_is_left_alone()
    {
        var (raw, step) = Payload();
        Assert.Equal(1, Apply(raw, Entry("exit", "null", "\"EXFIL_Bunker_D2\"")));
        Assert.Equal("EXFIL_Bunker_D2", step.ExitName);

        var (other, named) = Payload(o => o.ExitName = "Gate_o");
        Assert.Equal(0, Apply(other, Entry("exit", "null", "\"EXFIL_Bunker_D2\"")));
        Assert.Equal("Gate_o", named.ExitName);
    }

    [Fact]
    public void Wrong_maps_are_dropped_with_their_places()
    {
        var (raw, step) = Payload(o =>
        {
            o.Maps = ["1", "2"];
            o.Zones = [new ZoneDto { Map = "1" }, new ZoneDto { Map = "2" }];
        });

        Assert.Equal(1, Apply(raw, Entry("maps", "[\"woods\",\"customs\"]", "[\"customs\"]")));
        Assert.Equal(["1"], step.Maps!);
        Assert.Equal("1", Assert.Single(step.Zones!).Map);
        Assert.Equal(0, Apply(raw, Entry("maps", "[\"woods\",\"customs\"]", "[\"customs\"]")));
    }

    [Fact]
    public void A_place_by_hand_goes_only_to_a_step_without_one()
    {
        var correction = Entry("places", "[]", "[{\"map\":\"woods\",\"x\":1,\"y\":2,\"z\":3,\"radius\":10}]");
        var (raw, step) = Payload();

        Assert.Equal(1, Apply(raw, correction));
        var zone = Assert.Single(step.Zones!);
        Assert.Equal(("2", 10d, 3d), (zone.Map, zone.HandRadius!.Value, zone.Position!.Z));
        Assert.Equal(0, Apply(raw, correction));
    }

    [Fact]
    public void Another_game_mode_is_left_alone()
    {
        var (raw, _) = Payload();

        Assert.Equal(0, Apply(raw, Entry("text", "\"Find 3 things\"", "\"Find 2 things\"", "regular")));
        Assert.Equal("Find 3 things", raw.TasksEn[Step]);
    }

    /// <summary>Every correction still finds the mistake it was written for, and the app shows the result.</summary>
    [FullDataFact]
    public async Task The_full_data_still_holds_every_mistake()
    {
        var folder = FullDataFactAttribute.Folder;
        async Task<T> Read<T>(string name, Func<Stream, CancellationToken, Task<T?>> parse)
            where T : class
        {
            await using var stream = File.OpenRead(Path.Combine(folder, name));
            return (await parse(stream, CancellationToken.None))!;
        }

        var raw = new RawData(
            await Read("tasks_pve.json", PayloadParsers.Envelope<TasksData>),
            await Read("tasks_en_pve.json", PayloadParsers.Translations),
            await Read("maps.json", PayloadParsers.Envelope<MapsData>),
            new(), [], null, null, null, null, null, null);
        var expected = Corrections.Known.Where(c => c.Modes is null || c.Modes.Contains("pve")).ToList();

        var applied = Corrections.Apply(Corrections.Known, GameMode.Pve, raw);

        Assert.Empty(expected.Except(applied).Select(c => $"{c.Name} {c.Objective} {c.Field}"));

        var data = await TarkovData.LoadFilesAsync(GameMode.Pve, new PayloadFiles(
            Path.Combine(folder, "tasks_pve.json"), Path.Combine(folder, "tasks_en_pve.json"),
            Path.Combine(folder, "maps.json"), Path.Combine(folder, "maps_en.json"), Path.Combine(folder, "mapcfg.json")));
        Objective Of(string quest, string step) => data.Quests.Find(quest)!.Objectives.Single(o => o.Id == step);

        // Beneath The Streets: the passage gets a pin placed by hand, the transit its pin and a readable name.
        var passage = Of("66aba85403e0ee3101042877", "66aba85403e0ee3101042878");
        Assert.Equal(["streets-of-tarkov"], passage.Maps);
        Assert.Equal(10, Assert.Single(passage.Positions).Radius);
        Assert.Equal("Transit to The Lab", Of("66aba85403e0ee3101042877", "66aba85403e0ee310104287a").ExitName);
        var pins = data.Pins.Detail("streets-of-tarkov", ["66aba85403e0ee3101042877"])!.Pins;
        Assert.Contains(pins, p => p.ObjectiveId == "66aba85403e0ee3101042878" && p.Subtitle!.EndsWith("Placed by hand, within about 10 m", StringComparison.Ordinal));
        Assert.Contains(data.Pins.ObjectivePinIds("66aba85403e0ee3101042877")["66aba85403e0ee310104287a"], id => id.StartsWith("transit:streets-of-tarkov:", StringComparison.Ordinal));

        Assert.Equal(["customs"], Of("675c1cf4a757ddd00404f0a3", "675c1cf4a757ddd00404f0a6").Maps);
        Assert.Contains("10 PMCs", Of("64f5deac39e45b527a7c4232", "64f5deac39e45b527a7c4235").Text);
    }
}
