using TarkovApp.Data;

namespace TarkovApp.App;

// The app's own quest guides (docs\CONTRACT.md, "Own guides"). What the contract does not list is set in the
// record's body.

/// <summary>A quest's guide. <paramref name="Missing"/> says in plain words what is not known.</summary>
public sealed record Guide(
    string QuestId,
    IReadOnlyList<GuideStep> Steps,
    IReadOnlyList<Item> Bring,
    IReadOnlyList<Item> Keys,
    IReadOnlyList<Item> HandIn,
    string? Note,
    IReadOnlyList<Picture> Pictures,
    string? Missing)
{
    /// <summary>What the trader gives on accepting the quest.</summary>
    public IReadOnlyList<Item> Given { get; init; } = [];

    /// <summary>"Any of these" requirements, which the lists above leave out.</summary>
    public IReadOnlyList<GuideChoice> Choices { get; init; } = [];

    /// <summary>Tips on the quest as a whole.</summary>
    public IReadOnlyList<Tip> Tips { get; init; } = [];

    /// <summary>What makes the quest fail, in plain words; quests that exclude each other are named.</summary>
    public IReadOnlyList<string> Fails { get; init; } = [];

    /// <summary>Quests that finishing this one fails, beyond those already named in <see cref="Fails"/>.</summary>
    public IReadOnlyList<string> Closes { get; init; } = [];

    /// <summary>What opens the quest besides other quests and levels: talking to a trader, a wait.</summary>
    public IReadOnlyList<string> Unlock { get; init; } = [];

    /// <summary>It can be taken again after failing.</summary>
    public bool Restartable { get; init; }

    /// <summary>"pvp-season", "regular" or "pve" for a quest taken from that mode's data; otherwise null.</summary>
    public string? OtherMode { get; init; }

    /// <summary>The quest is probably no longer in the game.</summary>
    public bool Removed { get; init; }
}

public sealed record GuideStep
{
    public required string ObjectiveId { get; init; }
    public required string Type { get; init; }
    public required string Text { get; init; }
    public bool Optional { get; init; }
    public bool Done { get; init; }
    public int? Count { get; init; }
    public int? Target { get; init; }
    public bool FoundInRaid { get; init; }
    public IReadOnlyList<MapRef> Maps { get; init; } = [];
    public IReadOnlyList<GuideSpot> Spots { get; init; } = [];
    public IReadOnlyList<Item> Bring { get; init; } = [];
    public IReadOnlyList<Item> Keys { get; init; } = [];
    public IReadOnlyList<Tip> Tips { get; init; } = [];
    public string? Note { get; init; }
    public IReadOnlyList<Picture> Pictures { get; init; } = [];

    /// <summary>What the step finds or hands over.</summary>
    public IReadOnlyList<Item> Items { get; init; } = [];

    /// <summary>Any one of <see cref="Bring"/> or <see cref="Items"/> counts.</summary>
    public bool AnyItem { get; init; }

    /// <summary>One key of each group is needed.</summary>
    public IReadOnlyList<IReadOnlyList<Item>> KeyGroups { get; init; } = [];

    /// <summary>What decides whether the step counts, beyond what its text says.</summary>
    public IReadOnlyList<Condition> Conditions { get; init; } = [];

    /// <summary>For a weapon build: what the modded weapon must have and reach.</summary>
    public WeaponBuild? Build { get; init; }

    /// <summary>
    /// "data", "screenshot" for a step read from a Tasks screenshot, or "guides" for a quest the data does
    /// not have yet.
    /// </summary>
    public string Source { get; init; } = GuideSource.Data;

    /// <summary>For a step from guides: false where it rests on one source. Otherwise null.</summary>
    public bool? Confirmed { get; init; }
}

internal static class GuideSource
{
    public const string Data = "data";
    public const string Screenshot = "screenshot";
    public const string Guides = "guides";
}

/// <summary>A place of a step. <paramref name="Id"/> is set for a spot the player saved.</summary>
public sealed record GuideSpot(string? Id, string Map, double X, double Y, double Z, string? Floor, bool Mine);

/// <summary>A picture kept in the app's data folder.</summary>
public sealed record Picture(string Id, string Url, DateTimeOffset? TakenAt);

public sealed record Tip(string Text, bool Checked);

/// <summary>
/// A screenshot of the game's folder, without its file name. The map and the place are set when it was taken
/// in a raid of the app's mode; <paramref name="Url"/> is a small picture of it.
/// </summary>
public sealed record RecentScreenshot(
    string Id, DateTimeOffset TakenAt, string? Map, double? X, double? Y, double? Z, string? Floor, string? Url);

/// <summary>A screenshot taken in a raid on a map: a small picture of it, where from and which way it looks.</summary>
public sealed record MapShot(string Url, double X, double Y, double Z, double Yaw, DateTimeOffset TakenAt);

/// <summary>The addresses the pictures are served at.</summary>
internal static class PictureAddress
{
    /// <summary>A picture the player added.</summary>
    public static string Kept(string id) => $"https://{NavigationPolicy.PicturesHost}/p/{id}.jpg";

    /// <summary>A small one of a screenshot.</summary>
    public static string Shot(string id) => $"https://{NavigationPolicy.PicturesHost}/s/{id}.jpg";
}

/// <summary>A step a spot can be saved for.</summary>
public sealed record SpotStep(string QuestId, string QuestName, string ObjectiveId, string Text, bool HasSpot);

/// <summary>The contract's spot.offer event.</summary>
public sealed record SpotOffer(
    string Screenshot, string Map, double X, double Y, double Z, DateTimeOffset TakenAt, IReadOnlyList<SpotStep> Steps);
