namespace TarkovApp.Data;

// The typed data model. These records carry the data half of the contract's QuestRow, QuestDetail,
// Objective, MapDetail, Pin and Item; player state (status, done, progress count) is added by the shell.

/// <summary>The contract's Item: an item with a count.</summary>
public sealed record Item(string Id, string Name, string ShortName, string? IconUrl, int Count = 1, bool FoundInRaid = false);

public sealed record Trader(string Id, string Name, string? ImageUrl);

/// <summary>A map by normalized name (variants already folded into their base map) and display name.</summary>
public sealed record MapRef(string Map, string Name);

/// <summary>One quest. <see cref="Group"/> is "side" for every quest in the data.</summary>
public sealed record Quest
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Group { get; init; } = "side";
    public required Trader Trader { get; init; }

    /// <summary>
    /// Derived from the objectives, because the data has no quest type: elimination, weaponAssembly, placement,
    /// pickup, exploration, extraction, completion, skill, loyalty or other.
    /// </summary>
    public required string Type { get; init; }

    public int? LoyaltyLevel { get; init; }
    public int? MinLevel { get; init; }

    /// <summary>"Any", "BEAR" or "USEC".</summary>
    public string Faction { get; init; } = "Any";

    /// <summary>Every map the quest names, base maps only, the quest's own map first.</summary>
    public IReadOnlyList<MapRef> Maps { get; init; } = [];

    /// <summary>The quest's own base map, when the data names one.</summary>
    public string? MainMap { get; init; }

    /// <summary>Always null: json.tarkov.dev has no quest description.</summary>
    public string? Description { get; init; }

    public string? ImageUrl { get; init; }
    public string? WikiUrl { get; init; }
    public IReadOnlyList<Objective> Objectives { get; init; } = [];
    public IReadOnlyList<UnlockRule> Rules { get; init; } = [];

    /// <summary>Keys the quest or one of its objectives needs, flattened (the data groups them as "one of each group").</summary>
    public IReadOnlyList<Item> RequiredKeys { get; init; } = [];

    /// <summary>Keys needed on a given base map, from the quest's neededKeys.</summary>
    public IReadOnlyList<MapKeys> NeededKeys { get; init; } = [];

    public IReadOnlyList<Item> StartItems { get; init; } = [];
    public IReadOnlyList<Reward> Rewards { get; init; } = [];
    public int Experience { get; init; }
    public bool Restartable { get; init; }

    /// <summary>
    /// "pvp-season", "regular" or "pve" for a quest the mode's own list lacks, taken from that one's; otherwise null.
    /// </summary>
    public string? OtherMode { get; init; }

    /// <summary>Probably no longer in the game (removed-quests.json), unless something says it is active.</summary>
    public bool Removed { get; init; }

    /// <summary>The data does not have it: its name and steps are from added-quests.json.</summary>
    public bool FromGuides { get; init; }

    /// <summary>
    /// For an event quest of added-quests.json: its event is over, as far as that list knew on this date.
    /// </summary>
    public DateTimeOffset? EventOverAsOf { get; init; }

    public bool EventOver => EventOverAsOf is not null;

    /// <summary>An event quest whose event may be over: no source gives its end. One that is active stays so.</summary>
    public bool EventEndUnknown { get; init; }

    /// <summary>Not one to work on any more: probably gone from the game, or its event is over.</summary>
    public bool SetAside => Removed || EventOver || EventEndUnknown;

    /// <summary>A few words of the guides on an added quest as a whole.</summary>
    public string? Note { get; init; }

    /// <summary>The note rests on more than one group of sources.</summary>
    public bool NoteChecked { get; init; }

    /// <summary>Quests whose completion fails this one: the two sides of a branch.</summary>
    public IReadOnlyList<string> FailsWhenComplete { get; init; } = [];

    /// <summary>What makes the quest fail, in plain words.</summary>
    public IReadOnlyList<string> Fails { get; init; } = [];

    /// <summary>Names of quests lost by finishing this one, besides those that say "only one of".</summary>
    public IReadOnlyList<string> Closes { get; init; } = [];
}

public sealed record MapKeys(string Map, IReadOnlyList<string> KeyIds);

/// <summary>One objective, without player state.</summary>
public sealed record Objective
{
    public required string Id { get; init; }
    public required string Type { get; init; }
    public required string Text { get; init; }
    public bool Optional { get; init; }

    /// <summary>The amount the objective asks for (kills, items, ...); null when it is not countable.</summary>
    public int? Target { get; init; }

    public bool FoundInRaid { get; init; }

    /// <summary>For a step of added-quests.json: false where a place rests on one source. Null for a step of the data.</summary>
    public bool? Confirmed { get; init; }

    /// <summary>
    /// Base maps the objective is tied to. When the data names none, the quest's own map is used for in-raid
    /// objectives. Empty means any map, or not a place at all.
    /// </summary>
    public IReadOnlyList<string> Maps { get; init; } = [];

    /// <summary>Items involved. When there are several, the game accepts any of them for find, hand-over and plant objectives.</summary>
    public IReadOnlyList<Item> Items { get; init; } = [];

    /// <summary>The contract's anyItem: there are several items and any one of them counts.</summary>
    public bool AnyItem { get; init; }

    /// <summary>True when the objective is done during a raid (not a hand-in, build, level or similar).</summary>
    public bool InRaid { get; init; }

    /// <summary>Exact positions from the data, one entry per distinct spot and base map.</summary>
    public IReadOnlyList<ObjectivePosition> Positions { get; init; } = [];

    /// <summary>Mob keys of a kill objective, such as "bossKilla" or "Savage".</summary>
    public IReadOnlyList<string> TargetMobs { get; init; } = [];

    /// <summary>The exit an extract objective names, as the data's key, trimmed.</summary>
    public string? ExitKey { get; init; }

    public string? ExitName { get; init; }

    /// <summary>Keys needed for the objective: one key of each inner list.</summary>
    public IReadOnlyList<IReadOnlyList<string>> RequiredKeys { get; init; } = [];

    /// <summary>Short description of the conditions, for the list of objectives without a position.</summary>
    public string? Conditions { get; init; }

    /// <summary>What decides whether the step counts, besides its text.</summary>
    public IReadOnlyList<Condition> Checks { get; init; } = [];

    /// <summary>What a weapon build asks for; null for every other objective.</summary>
    public WeaponBuild? Build { get; init; }
}

public sealed record ObjectivePosition(
    string Map,
    double X,
    double Y,
    double Z,
    double? Top = null,
    double? Bottom = null,
    IReadOnlyList<PinPoint>? Outline = null,
    double? Radius = null); // set when placed by hand (corrections.json): within this many metres

/// <summary>A reward for finishing a quest, as the contract's { kind, text, item }.</summary>
public sealed record Reward(string Kind, string Text, Item? Item = null);

/// <summary>A condition that unlocks a quest. Turn it into the contract's requirement with <see cref="Requirements"/>.</summary>
public sealed record UnlockRule
{
    /// <summary>level, quest, loyalty, standing, questCount, dialogue, faction, delay or other.</summary>
    public required string Kind { get; init; }

    public required string Text { get; init; }
    public string? QuestId { get; init; }

    /// <summary>For quest rules: the states of the earlier quest that count ("complete", "active", "failed").</summary>
    public IReadOnlyList<string> Statuses { get; init; } = [];

    /// <summary>For questCount rules: the quests that count, empty when the data does not list them.</summary>
    public IReadOnlyList<string> Counted { get; init; } = [];

    public string? TraderId { get; init; }
    public string Compare { get; init; } = ">=";
    public double Value { get; init; }
    public string? Faction { get; init; }
}

/// <summary>A ground-plane point of an outline, in world coordinates.</summary>
public sealed record PinPoint(double X, double Z);

/// <summary>The contract's Pin. World coordinates: x and z are the ground plane, y is height.</summary>
public sealed record Pin
{
    public required string Id { get; init; }

    /// <summary>objective, extract, transit, btr, key, boss or story.</summary>
    public required string Kind { get; init; }

    public double X { get; init; }
    public double Y { get; init; }
    public double Z { get; init; }
    public double? Top { get; init; }
    public double? Bottom { get; init; }
    public IReadOnlyList<PinPoint>? Outline { get; init; }
    public required string Title { get; init; }
    public string? Subtitle { get; init; }
    public string? QuestId { get; init; }
    public string? ObjectiveId { get; init; }

    /// <summary>The type of that objective, such as "visit" or "plantItem".</summary>
    public string? ObjectiveType { get; init; }

    /// <summary>pmc, scav or shared, on extract pins.</summary>
    public string? Faction { get; init; }

    /// <summary>A spot the player saved for the objective.</summary>
    public bool Mine { get; init; }
}

/// <summary>An objective of a map without an exact position.</summary>
public sealed record UnplacedObjective(
    string QuestId,
    string QuestName,
    string ObjectiveId,
    string Text,
    string Type,
    string? Hint,
    bool AnyMap);

public sealed record MapPins(IReadOnlyList<Pin> Pins, IReadOnlyList<UnplacedObjective> Unplaced);

public sealed record MapDetail(
    string Map,
    string Name,
    MapProjectionInfo Projection,
    IReadOnlyList<MapFloor> Floors,
    IReadOnlyList<MapLabel> Labels,
    IReadOnlyList<Pin> Pins,
    IReadOnlyList<UnplacedObjective> Unplaced);

public sealed record MapRow(string Map, string Name, bool Drawable, int ActiveObjectives, int PinCount);
