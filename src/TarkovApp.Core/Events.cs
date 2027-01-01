using System.Text.Json.Serialization;

namespace TarkovApp.Core;

/// <summary>
/// One fact read from the game logs. A fact carries no game mode or account of its own:
/// those follow from the facts before it in the same log session (see <see cref="QuestStateBuilder"/>
/// and <see cref="RaidTracker"/>). This way a read that resumes in the middle of a session loses nothing.
/// </summary>
/// <param name="Key">Stable across re-reads; two events with one key are the same fact.</param>
/// <param name="Session">Name of the log session folder.</param>
/// <param name="Time">Time of the log line.</param>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(ModeChanged), "mode")]
[JsonDerivedType(typeof(AccountSelected), "account")]
[JsonDerivedType(typeof(CharacterReset), "reset")]
[JsonDerivedType(typeof(QuestMessage), "quest")]
[JsonDerivedType(typeof(RaidSignal), "raid")]
public abstract record GameEvent(string Key, string Session, DateTimeOffset Time);

/// <summary>A "Session mode" line. <paramref name="Mode"/> is "pve", "regular" or another value in lower case.</summary>
public sealed record ModeChanged(string Key, string Session, DateTimeOffset Time, string Mode) : GameEvent(Key, Session, Time);

/// <summary>A profile selection (also written on every return to the menu). Both ids are hashed.</summary>
public sealed record AccountSelected(string Key, string Session, DateTimeOffset Time, string Account, string Profile)
    : GameEvent(Key, Session, Time);

/// <summary>A new character was created (game start or wipe) for the current mode.</summary>
public sealed record CharacterReset(string Key, string Session, DateTimeOffset Time) : GameEvent(Key, Session, Time);

[JsonConverter(typeof(JsonStringEnumConverter<QuestMessageKind>))]
public enum QuestMessageKind
{
    Started,
    Failed,
    Finished,
}

/// <summary>A trader message saying a quest started, failed or finished.</summary>
/// <param name="QuestId">tarkov.dev quest id; a template id for repeatable quests.</param>
/// <param name="SentAt">Time the game server gave the message.</param>
/// <param name="Repeatable">A daily or weekly quest: only completions appear and the id is shared by many quests.</param>
public sealed record QuestMessage(
    string Key,
    string Session,
    DateTimeOffset Time,
    string QuestId,
    QuestMessageKind Kind,
    DateTimeOffset SentAt,
    string? TraderId,
    bool Repeatable) : GameEvent(Key, Session, Time);

[JsonConverter(typeof(JsonStringEnumConverter<RaidSignalKind>))]
public enum RaidSignalKind
{
    Queued,
    MapPreset,
    Loaded,
    Confirmed,
    ServerAssigned,
    Started,
    Transit,
    Disconnected,
    MatchOver,
    LocalStart,
    LocalEnd,
    Aborted,
}

/// <summary>One line or notification about a raid. <see cref="RaidTracker"/> turns these into raids.</summary>
public sealed record RaidSignal(string Key, string Session, DateTimeOffset Time, RaidSignalKind Signal)
    : GameEvent(Key, Session, Time)
{
    /// <summary>The game's internal map name (for example "bigmap"), equal to nameId in map data.</summary>
    public string? Map { get; init; }

    /// <summary>Hashed id of the profile played in this raid (the PMC profile or the Scav profile).</summary>
    public string? Profile { get; init; }

    /// <summary>Hashed server short id, to match a late end signal to its own raid.</summary>
    public string? RaidKey { get; init; }

    /// <summary>True for a raid run on this PC (no server), false for an online raid.</summary>
    public bool? Local { get; init; }

    /// <summary>Number of transits that led here.</summary>
    public int? TransitCount { get; init; }
}
