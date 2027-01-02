namespace TarkovApp.App;

/// <summary>A quest by id and name.</summary>
public sealed record QuestRef(string Id, string Name);

public sealed partial record QuestDetail
{
    /// <summary>Quests that need this one.</summary>
    public IReadOnlyList<QuestRef> Unlocks { get; init; } = [];
}
