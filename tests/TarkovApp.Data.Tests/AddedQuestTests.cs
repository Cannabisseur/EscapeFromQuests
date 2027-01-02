using System.Text.Json;
using System.Text.Json.Nodes;

namespace TarkovApp.Data.Tests;

public sealed class AddedQuestTests
{
    private const string HonestReview = "6a764077161e4b45b101566e";

    [Fact]
    public void Every_entry_of_the_file_is_complete_and_names_its_sources()
    {
        using var stream = typeof(TarkovData).Assembly.GetManifestResourceStream("TarkovApp.Data.added-quests.json")!;
        using var book = JsonDocument.Parse(stream);
        var sources = book.RootElement.GetProperty("sources").EnumerateObject()
            .ToDictionary(source => source.Name, source => source.Value.GetProperty("url").GetString()!);
        Assert.All(sources.Values, url =>
        {
            Assert.StartsWith("https://", url);
            Assert.DoesNotContain("fandom.com", url);
        });

        var quests = book.RootElement.GetProperty("quests").EnumerateArray().ToList();
        string Id(JsonElement element) => element.GetProperty("id").GetString()!;
        var steps = quests.SelectMany(quest => quest.GetProperty("objectives").EnumerateArray()).Select(Id).ToList();
        Assert.NotEmpty(quests);
        Assert.Equal(quests.Count, quests.Select(Id).Distinct().Count());
        Assert.Equal(steps.Count, steps.Distinct().Count());
        // the game's own step id, or one that says it is the app's
        Assert.All(steps, id => Assert.Matches("^([0-9a-f]{24}|efq-[0-9a-f]{24}-[0-9]+)$", id));
        Assert.All(quests, quest =>
        {
            Assert.Matches("^[0-9a-f]{24}$", Id(quest));
            Assert.False(OldQuests.Known.ContainsKey(Id(quest)), Id(quest));
            var named = quest.GetProperty("sources").EnumerateArray().Select(key => key.GetString()!).ToList();
            Assert.NotEmpty(named);
            Assert.All(named, key => Assert.Contains(key, sources.Keys));
        });
    }

    [Fact]
    public void Every_old_quest_has_a_name_and_a_trader()
    {
        Assert.NotEmpty(OldQuests.Known);
        Assert.All(OldQuests.Known, entry =>
        {
            Assert.Matches("^[0-9a-f]{24}$", entry.Key);
            Assert.False(string.IsNullOrWhiteSpace(entry.Value.Name));
            Assert.Matches("^[0-9a-f]{24}$", entry.Value.Trader);
        });
    }

    [Fact]
    public async Task An_added_quest_gives_way_to_data_that_lists_it()
    {
        var without = await TarkovData.LoadFilesAsync(GameMode.Pve, Fixtures.Files with { AddedQuests = true });
        var added = without.Quests.Find(HonestReview)!;
        Assert.True(added.FromGuides);
        Assert.Equal("Honest Review", added.Name);
        Assert.Equal(5, added.Objectives.Count);
        Assert.StartsWith("https://escapefromtarkov.fandom.com/wiki/", added.WikiUrl);

        var tasks = JsonNode.Parse(Fixtures.Text("tasks.json"))!;
        tasks["data"]!["tasks"]![HonestReview] = new JsonObject
        {
            ["id"] = HonestReview,
            ["name"] = "listed name",
            ["trader"] = "t1",
            ["objectives"] = new JsonArray(),
        };
        var words = JsonNode.Parse(Fixtures.Text("tasks_en.json"))!;
        words["data"]!["listed name"] = "Honest Review, as listed";

        using var folder = new TestFolder();
        string Saved(string name, JsonNode node)
        {
            var path = Path.Combine(folder.Path, name);
            File.WriteAllText(path, node.ToJsonString());
            return path;
        }

        var data = await TarkovData.LoadFilesAsync(GameMode.Pve, Fixtures.Files with
        {
            Tasks = Saved("tasks.json", tasks),
            TasksEn = Saved("tasks_en.json", words),
            AddedQuests = true,
        });

        var listed = data.Quests.Find(HonestReview)!;
        Assert.False(listed.FromGuides);
        Assert.Equal("Honest Review, as listed", listed.Name);
        Assert.Empty(listed.Objectives);
    }

    [FullDataFact]
    public async Task In_the_real_data_they_are_quests_like_any_other()
    {
        static string Full(string name) => Path.Combine(FullDataFactAttribute.Folder, name);
        var data = await TarkovData.LoadFilesAsync(GameMode.Pve, new PayloadFiles(
            Full("tasks_pve.json"), Full("tasks_en_pve.json"), Full("maps.json"), Full("maps_en.json"), Full("mapcfg.json"),
            ItemsEn: Full("items_en.json"), Traders: Full("traders.json")) { AddedQuests = true });

        var added = data.Quests.All.Where(q => q.FromGuides).ToList();
        Assert.Equal(41, added.Count);
        Assert.All(added, quest =>
        {
            Assert.NotEqual("Unknown trader", quest.Trader.Name);
            Assert.NotEmpty(quest.Objectives);
            Assert.All(quest.Objectives, objective =>
            {
                Assert.NotEqual(objective.Id, objective.Text);
                Assert.All(objective.Maps, map => Assert.NotNull(data.Maps.Find(map)));
            });
            Assert.All(quest.Rules.Where(r => r.QuestId is not null), r => Assert.NotNull(data.Quests.Find(r.QuestId!)));
        });

        var needed = NeededBuilder.Build(
            data.Quests.All, [], new NeededInput { Quest = _ => QuestProgress.NotStarted }, NeededScope.All);
        bool From(IReadOnlyList<NeededRow> rows, string item, string quest, int count, bool foundInRaid) =>
            rows.Where(row => row.Item.Id == item).SelectMany(row => row.Sources)
                .Any(source => source.Name == quest && source.Count == count && source.FoundInRaid == foundInRaid);

        // a hand-in counts, found in raid; what is to be stashed is to be brought in; a quest item is neither
        Assert.True(From(needed.Items, "6b107659bb418733390b35a5", "Suspicious Med History", 6, foundInRaid: true));
        Assert.True(From(needed.IntoRaid, "590c595c86f7747884343ad7", "Strategic Reserve - Expedition", 4, foundInRaid: false));
        Assert.DoesNotContain(needed.Items.Concat(needed.IntoRaid), row => row.Item.Id == "6b1034229f76a381cf0c9670");

        var unsure = data.Quests.Find("6a7637fed31fb1191903fc07")!; // Fog of War, of an event without a known end
        Assert.True(unsure is { EventOver: false, EventEndUnknown: true, SetAside: true });
        var over = data.Quests.Find("6ac3bc49f3f4480654003d7a")!; // Hidden Route, of a past event
        Assert.True(over is { EventOver: true, SetAside: true, Removed: false });
        Assert.False(data.Quests.Find(HonestReview)!.SetAside);
    }
}
