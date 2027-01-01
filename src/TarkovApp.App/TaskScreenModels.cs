using TarkovApp.Core;

namespace TarkovApp.App;

/// <summary>The contract's TaskScreenRead: what one Tasks screenshot said.</summary>
/// <param name="TakenAt">When the screenshot file was written.</param>
/// <param name="State">"pending" (waits for a yes), "applied" or "discarded".</param>
public sealed record TaskScreenRead(
    string Id,
    DateTimeOffset TakenAt,
    string State,
    IReadOnlyList<TaskScreenRow> Rows,
    IReadOnlyList<TaskScreenSkipped> Skipped);

/// <summary>A quest of the screenshot. <paramref name="QuestId"/> is null for a name no quest has.</summary>
public sealed record TaskScreenRow(
    string? QuestId,
    string Name,
    int? Percent,
    IReadOnlyList<TaskScreenObjective> Objectives)
{
    /// <summary>For a name no quest has: the open quests without a name that it may belong to.</summary>
    public IReadOnlyList<NameChoice> NameFor { get; init; } = [];
}

public sealed record TaskScreenObjective(string? ObjectiveId, string Text, bool Done);

/// <summary>A quest the quest data does not know, offered for a name read from the screen.</summary>
public sealed record NameChoice(string Id, string Trader, DateTimeOffset Since);

/// <summary>Something on the screenshot that is not used, and why.</summary>
public sealed record TaskScreenSkipped(string Text, string Reason);

/// <summary>Screenshots from before the app started reading them, offered once.</summary>
public sealed record TaskScreenOffer(int Count, int Days);

/// <summary>What is kept of one read, in the app's database.</summary>
internal sealed record ScreenData(IReadOnlyList<ScreenRow> Rows, IReadOnlyList<TaskScreenSkipped> Skipped);

internal sealed record ScreenRow(
    string? QuestId,
    string Name,
    int? Percent,
    IReadOnlyList<TaskScreenObjective> Objectives,
    string? TraderPicture = null,
    string? Status = null)
{
    /// <summary>The status word of a quest the Tasks screen shows as open.</summary>
    public const string Open = "active!";
}

internal sealed record ScreenRead(StoredScreenRead Stored, ScreenData Data)
{
    public const string Pending = "pending";
    public const string Applied = "applied";
    public const string Discarded = "discarded";
}
