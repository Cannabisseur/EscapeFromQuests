using System.Text.Json;

namespace TarkovApp.Data.Tests;

public sealed class StatsCatalogTests : IDisposable
{
    // the table as tarkov.dev gives it: what each level asks for, not the total
    private const string Items = """
        {"data":{"items":{},
         "playerLevels":[{"level":3,"exp":3017,"levelBadgeImageLink":"x"},{"level":1,"exp":0},
                         {"level":2,"exp":1000},{"level":4,"exp":4415}],
         "skills":[{"id":"Strength","name":"Strength"},{"id":"MagDrills","name":"MagDrills","imageLink":"x"},
                   {"id":"Unnamed","name":"Unnamed"}]}}
        """;

    private const string ItemsEn = """
        {"data":{"Strength":"Strength","MagDrills":"Mag Drills","MagDrills Description":"long","a b":"two words"}}
        """;

    private const string Tasks = """
        {"data":{"tasks":{},"achievements":{"a1":{"id":"a1","name":"a1 name","normalizedRarity":"rare"},
                                              "a2":{"id":"a2","name":"a2 name"},
                                              "a3":{"id":"a3","name":"a3 name"}}}}
        """;

    private const string TasksEn = """{"data":{"a1 name":"First One","a2 name":"Second One"}}""";

    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private string Write(string name, string text)
    {
        var path = System.IO.Path.Combine(_folder.Path, name);
        File.WriteAllText(path, text);
        return path;
    }

    private TarkovData Load(string items = Items) => TarkovData.LoadFilesAsync(GameMode.Pve, Fixtures.Files with
    {
        Items = Write("items.json", items),
        ItemsEn = Write("items_en.json", ItemsEn),
        Tasks = Write("tasks.json", Tasks),
        TasksEn = Write("tasks_en.json", TasksEn),
    }).GetAwaiter().GetResult();

    [Theory]
    [InlineData(0, 1, 0.0)]
    [InlineData(999, 1, 0.999)]
    [InlineData(1000, 2, 0.0)]
    [InlineData(4016, 2, 0.99967)]
    [InlineData(4017, 3, 0.0)]
    [InlineData(6224, 3, 0.49989)]
    public void The_level_comes_from_the_summed_table(long experience, int level, double progress)
    {
        var info = Load().Stats.Level(experience)!;

        Assert.Equal(level, info.Level);
        Assert.Equal(progress, info.Progress!.Value, 4);
    }

    [Fact]
    public void At_the_top_level_there_is_no_way_further_and_without_a_table_there_is_no_level()
    {
        var stats = Load().Stats;

        Assert.Equal(new LevelInfo(4, null), stats.Level(8432));
        Assert.Equal(new LevelInfo(4, null), stats.Level(99_000_000));
        Assert.Null(Load("""{"data":{"items":{}}}""").Stats.Level(5000));
    }

    [Fact]
    public void Achievements_and_skills_have_the_names_of_the_dictionaries()
    {
        var stats = Load().Stats;

        Assert.Equal(new AchievementInfo("First One", "rare"), stats.Achievement("a1"));
        Assert.Equal(new AchievementInfo("Second One", null), stats.Achievement("a2"));
        Assert.Null(stats.Achievement("a3")); // no name in the dictionary
        Assert.Null(stats.Achievement("zz"));
        Assert.True(stats.ListsSkills);
        Assert.Equal("Strength", stats.SkillName("Strength"));
        Assert.Equal("Mag Drills", stats.SkillName("MagDrills"));
        Assert.Equal("Unnamed", stats.SkillName("Unnamed"));
        Assert.Null(stats.SkillName("BotReload"));
    }

    [Fact]
    public async Task The_stored_copy_keeps_the_level_table_the_skills_and_their_names_and_little_else()
    {
        var server = FakeServer.WithFixtures();
        server.Serve("https://json.tarkov.dev/pve/items", Items.Replace("\"items\":{}", "\"items\":{\"i\":{\"name\":\"i Name\",\"iconLink\":\"x\"}}"), "W/\"items-2\"");
        server.Serve("https://json.tarkov.dev/pve/items_en", ItemsEn.Replace("{\"data\":{", "{\"data\":{\"i Name\":\"Thing\","), "W/\"en-2\"");
        server.Serve("https://json.tarkov.dev/pve/tasks", Tasks.Replace("\"tasks\":{}", "\"tasks\":{\"q\":{\"id\":\"q\",\"trader\":\"t\",\"objectives\":[]}}"), "W/\"tasks-2\"");
        server.Serve("https://json.tarkov.dev/pve/tasks_en", TasksEn, "W/\"tasks-en-2\"");
        var client = server.Client(_folder.Path);

        await client.RefreshAsync(GameMode.Pve);

        var stored = System.IO.Path.Combine(_folder.Path, "pve", "items.json");
        using var items = JsonDocument.Parse(File.ReadAllText(stored));
        var data = items.RootElement.GetProperty("data");
        Assert.Equal(4, data.GetProperty("playerLevels").GetArrayLength());
        Assert.DoesNotContain("levelBadgeImageLink", data.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("imageLink", data.GetProperty("skills").GetRawText(), StringComparison.Ordinal);
        var names = File.ReadAllText(System.IO.Path.Combine(_folder.Path, "pve", "items_en.json"));
        Assert.Contains("Mag Drills", names, StringComparison.Ordinal);
        Assert.DoesNotContain("two words", names, StringComparison.Ordinal);
        var loaded = client.TryLoad(GameMode.Pve)!.Stats;
        Assert.Equal(3, loaded.Level(4017)!.Level);
        Assert.Equal("Mag Drills", loaded.SkillName("MagDrills"));
        Assert.Equal("rare", loaded.Achievement("a1")!.Rarity);
    }
}
