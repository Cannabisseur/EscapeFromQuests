using TarkovApp.Data;

namespace TarkovApp.App;

internal sealed partial class QuestView
{
    /// <summary>
    /// The quests that need this one, whatever they ask of it (finished, started or failed). Those of
    /// the other faction are left out, as in the quest list, and those probably gone unless active.
    /// </summary>
    private IReadOnlyList<QuestRef> Unlocks(string questId) =>
        [.. _data.Quests.All
            .Where(q => q.Rules.Any(r => r.Kind == "quest" && r.QuestId == questId))
            .Where(Listed)
            .Where(q => !q.Removed || _active.Contains(q.Id))
            .Select(q => new QuestRef(q.Id, q.Name))];

    // Every quest of the player's faction, and of the others those the logs show; a quest borrowed from
    // another mode only while they do.
    private bool Listed(Quest quest) =>
        _log.Quests.ContainsKey(quest.Id) || (quest.OtherMode is null && !OtherFaction(quest));
}
