using TarkovApp.Core;
using TarkovApp.Data;

namespace TarkovApp.App;

// The models of docs\CONTRACT.md that the data library does not already have. With Web JSON
// defaults their property names are the contract's.

public sealed record AppState(
    string Mode,
    bool ReadLogs,
    bool ReadScreenshots,
    bool ReadTaskScreens,
    bool AutoUpdate,
    bool BlockWikiAds,
    string GameFolder,
    string ScreenshotFolder,
    DateTimeOffset? DataUpdated,
    DateTimeOffset? LogsReadUntil,
    RaidInfo? Raid,
    IReadOnlyList<string> Warnings);

/// <summary>The contract's Raid. <paramref name="Map"/> is the contract's map name, not the game's.</summary>
public sealed record RaidInfo(string Map, RaidSide? Side, DateTimeOffset StartedAt, bool Online);

/// <summary>The contract's Position.</summary>
public sealed record PositionInfo(string Map, double X, double Y, double Z, double Yaw, DateTimeOffset TakenAt);

public sealed record GameProgress(double Percent, DateTimeOffset SeenAt);

public record QuestRow
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public bool Known { get; init; }

    /// <summary>The data does not have it; its steps are the app's own, written from player guides.</summary>
    public bool FromGuides { get; init; }

    /// <summary>The data does not have it; its name is from the app's list of old and event quests.</summary>
    public bool OldName { get; init; }
    public string Group { get; init; } = "side";
    public Trader Trader { get; init; } = new("", "Unknown trader", null);
    public string Type { get; init; } = "other";
    public int? LoyaltyLevel { get; init; }
    public int? MinLevel { get; init; }
    public IReadOnlyList<MapRef> Maps { get; init; } = [];
    public QuestStatus Status { get; init; }
    public QuestSource Source { get; init; }
    public DateTimeOffset? Since { get; init; }
    public int ObjectivesDone { get; init; }
    public int ObjectivesTotal { get; init; }
    public int PinCount { get; init; }

    /// <summary>Probably no longer in the game. It is then never available; active, it counts like any other.</summary>
    public bool Removed { get; init; }

    /// <summary>An event quest whose event is over: never available, and not active by an old message.</summary>
    public bool EventOver { get; init; }

    /// <summary>An event quest whose event may be over: no source gives its end.</summary>
    public bool EventEndUnknown { get; init; }

    /// <summary>From a Tasks screenshot, for an open quest.</summary>
    public GameProgress? GameProgress { get; init; }
}

public sealed partial record QuestDetail : QuestRow
{
    public QuestDetail(QuestRow row)
        : base(row)
    {
    }

    public string? Description { get; init; }
    public string? ImageUrl { get; init; }
    public string? WikiUrl { get; init; }
    public IReadOnlyList<ObjectiveState> Objectives { get; init; } = [];
    public IReadOnlyList<Requirement> Requirements { get; init; } = [];
    public IReadOnlyList<Item> RequiredKeys { get; init; } = [];
    public IReadOnlyList<Item> StartItems { get; init; } = [];
    public IReadOnlyList<Reward> Rewards { get; init; } = [];

    /// <summary>What makes the quest fail, and the quests finishing it fails; as in its guide.</summary>
    public IReadOnlyList<string> Fails { get; init; } = [];
    public IReadOnlyList<string> Closes { get; init; } = [];
    public bool Restartable { get; init; }

    /// <summary>"pvp-season", "regular" or "pve" for a quest taken from that mode's data; otherwise null.</summary>
    public string? OtherMode { get; init; }
}

/// <summary>The contract's Objective: the data's objective with the player's progress.</summary>
public sealed record ObjectiveState
{
    public required string Id { get; init; }
    public required string Type { get; init; }
    public required string Text { get; init; }
    public bool Optional { get; init; }
    public bool Done { get; init; }

    /// <summary>"manual", "screenshot" or null.</summary>
    public string? DoneSource { get; init; }

    public int? Count { get; init; }
    public int? Target { get; init; }
    public bool FoundInRaid { get; init; }
    public IReadOnlyList<string> Maps { get; init; } = [];
    public IReadOnlyList<Item> Items { get; init; } = [];
    public bool AnyItem { get; init; }
    public IReadOnlyList<string> PinIds { get; init; } = [];

    /// <summary>What decides whether the step counts, beyond what its text says.</summary>
    public IReadOnlyList<Condition> Conditions { get; init; } = [];

    /// <summary>For a weapon build: what the modded weapon must have and reach.</summary>
    public WeaponBuild? Build { get; init; }
}

public sealed record Suggestion(string Id, string Name, string Reason);
