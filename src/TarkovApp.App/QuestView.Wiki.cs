namespace TarkovApp.App;

internal sealed partial class QuestView
{
    /// <summary>
    /// The quests that need this one, whatever they ask of it (finished, started or failed). Those of
    /// the other faction are left out, as in the quest list.
    /// </summary>
    private IReadOnlyList<QuestRef> Unlocks(string questId) =>
        [.. _data.Quests.All
            .Where(q => q.Rules.Any(r => r.Kind == "quest" && r.QuestId == questId))
            .Where(q => _log.Quests.ContainsKey(q.Id) || !OtherFaction(q))
            .Select(q => new QuestRef(q.Id, q.Name))];
}
