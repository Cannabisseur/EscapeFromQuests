using System.Text.Json;

namespace TarkovApp.Data.Tests;

/// <summary>The needed-items builder against the full PvE copies, checked by hand beforehand.</summary>
public sealed class NeededRealDataTests
{
    private static readonly Lazy<TarkovData> Loaded = new(() =>
    {
        string Full(string name) => Path.Combine(FullDataFactAttribute.Folder, name);
        return TarkovData.LoadFilesAsync(GameMode.Pve, new PayloadFiles(
            Full("tasks_pve.json"), Full("tasks_en_pve.json"), Full("maps.json"), Full("maps_en.json"),
            Full("mapcfg.json"), ItemsEn: Full("items_en.json"), Traders: Full("traders.json"),
            Hideout: Full("hideout.json"))).GetAwaiter().GetResult();
    });

    private static NeededLists Build(IEnumerable<string> open) =>
        NeededBuilder.Build(
            Loaded.Value.Quests.All.Where(quest => open.Contains(quest.Id)), [],
            new NeededInput { Quest = _ => QuestProgress.Active }, NeededScope.Active);

    private static (string, int, int)[] Counts(IReadOnlyList<NeededRow> rows) =>
        [.. rows.Select(row => (row.Item.Id, row.Need, row.NeedFir)).Order()];

    private static (string, int, int)[] Expected(JsonElement list) =>
        [.. list.EnumerateArray()
            .Select(row => (row.GetProperty("id").GetString()!, row.GetProperty("need").GetInt32(),
                row.GetProperty("needFir").GetInt32()))
            .Order()];

    [FullDataFact]
    public void Five_quests_give_the_counts_worked_out_by_hand()
    {
        using var file = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "needed-hand-count.json")));
        var hand = file.RootElement;
        var ids = hand.GetProperty("quests").EnumerateArray().Select(q => q.GetProperty("id").GetString()!).ToList();

        var lists = Build(ids);

        Assert.Equal(5, Loaded.Value.Quests.All.Count(quest => ids.Contains(quest.Id)));
        Assert.Equal(Expected(hand.GetProperty("items")), Counts(lists.Items));
        Assert.Equal(Expected(hand.GetProperty("intoRaid")), Counts(lists.IntoRaid));
        Assert.Equal(Expected(hand.GetProperty("keys")), Counts(lists.Keys));
        Assert.Equal(Expected(hand.GetProperty("currency")), Counts(lists.Currency));
        Assert.Equal(
            hand.GetProperty("choices").EnumerateArray()
                .Select(c => string.Join(
                    '|', c.GetProperty("list").GetString(), c.GetProperty("quest").GetString(),
                    c.GetProperty("count").GetInt32(), c.GetProperty("foundInRaid").GetBoolean(),
                    string.Join(' ', c.GetProperty("items").EnumerateArray().Select(i => i.GetString()))))
                .Order(),
            lists.Choices
                .Select(c => string.Join(
                    '|', c.List, c.Source.Id, c.Count, c.FoundInRaid, string.Join(' ', c.Items.Select(i => i.Id))))
                .Order());
    }

    [FullDataFact]
    public void The_three_rival_chemical_quests_need_one_marker_not_three()
    {
        // Chemical - Part 4, Big Customer and Out of Curiosity: finishing one fails the other two.
        var lists = Build(["597a0f5686f774273b74f676", "597a171586f77405ba6887d3", "597a160786f77477531d39d2"]);

        var marker = Assert.Single(lists.IntoRaid, row => row.Item.Id == "5991b51486f77447b112d44f");
        Assert.Equal(1, marker.Need);
        Assert.Equal(3, marker.Sources.Count);
        Assert.All(marker.Sources, source => Assert.Equal(2, source.NotNeededIf.Count));
    }
}
