using System.Text.RegularExpressions;

namespace TarkovApp.Data.Tests;

public sealed class RemovedQuestTests
{
    [Fact]
    public void Every_entry_of_the_file_is_complete_and_rests_on_more_than_the_wiki()
    {
        Assert.NotEmpty(RemovedQuests.Known);
        Assert.All(RemovedQuests.Known, entry =>
        {
            var (id, quest) = entry;
            Assert.Matches("^[0-9a-f]{24}$", id);
            Assert.False(string.IsNullOrWhiteSpace(quest.Name));
            Assert.False(string.IsNullOrWhiteSpace(quest.Reason));
            Assert.All(quest.Sources, source => Assert.StartsWith("https://", source));
            Assert.Contains(quest.Sources, source => !source.Contains("miraheze.org", StringComparison.Ordinal));
            Assert.Matches(new Regex(@"^20\d\d-\d\d-\d\d$"), quest.Date);
        });
    }

    [FullDataFact]
    public async Task Only_those_of_the_file_are_marked_and_no_other_quest_needs_one()
    {
        static string Full(string name) => Path.Combine(FullDataFactAttribute.Folder, name);
        var data = await TarkovData.LoadFilesAsync(GameMode.Pve, new PayloadFiles(
            Full("tasks_pve.json"), Full("tasks_en_pve.json"), Full("maps.json"), Full("maps_en.json"), Full("mapcfg.json")));

        var marked = data.Quests.All.Where(q => q.Removed).ToList();
        Assert.All(marked, q => Assert.Equal(RemovedQuests.Known[q.Id].Name, q.Name));
        Assert.NotEmpty(marked);
        Assert.Empty(data.Quests.All
            .Where(q => !q.Removed && q.Rules.Any(r => r.QuestId is { } id && RemovedQuests.Known.ContainsKey(id)))
            .Select(q => q.Name));
    }
}
