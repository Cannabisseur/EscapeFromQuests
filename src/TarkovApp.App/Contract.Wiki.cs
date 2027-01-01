namespace TarkovApp.App;

/// <summary>A quest by id and name.</summary>
public sealed record QuestRef(string Id, string Name);

/// <summary>
/// "quests.notSeen": the quests from player guides that are not in the logs, for the wiki only, and the ids
/// of those another quest has taken the place of, so that a link to one still leads somewhere.
/// </summary>
public sealed record NotSeenQuests(IReadOnlyList<QuestRow> Quests, IReadOnlyList<Replaced> Replaced);

/// <summary>The "guide:" id of a quest, and the id of the quest of the logs or the data that it now is.</summary>
public sealed record Replaced(string Id, string QuestId);

public sealed partial record QuestDetail
{
    /// <summary>Quests that need this one.</summary>
    public IReadOnlyList<QuestRef> Unlocks { get; init; } = [];
}
