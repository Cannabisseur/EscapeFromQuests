namespace TarkovApp.App;

// What the stats methods answer (docs\CONTRACT.md, "Stats"); with the Web JSON options the names are the contract's.

/// <param name="Current">The newest imported profile of the current mode, or null before the first import.</param>
/// <param name="History">The imported profiles of the current mode, oldest first, the current one last.</param>
/// <param name="Raids">Raids per map from the game logs, most played first.</param>
/// <param name="RaidsSince">What the raids are counted from: the character's creation, or the oldest log.</param>
public sealed record PlayerStats(
    Snapshot? Current,
    IReadOnlyList<Snapshot> History,
    IReadOnlyList<RaidMap> Raids,
    DateTimeOffset? RaidsSince);

/// <param name="TakenAt">When tarkov.dev last read the profile, not when it was imported.</param>
/// <param name="Level">Null until the level table has been downloaded.</param>
/// <param name="LevelProgress">The way to the next level, 0 to 1; null at the top level.</param>
public sealed record Snapshot(
    string Id,
    DateTimeOffset TakenAt,
    int? Level,
    long Experience,
    double? LevelProgress,
    string? Side,
    int Prestige,
    double HoursInGame,
    StatsSide Pmc,
    StatsSide Scav,
    IReadOnlyList<StatsSkill> Skills,
    IReadOnlyList<StatsAchievement> Achievements);

/// <summary>One side's lifetime counters.</summary>
public sealed record StatsSide(
    long Raids,
    long Survived,
    long Killed,
    long Transits,
    long Runs,
    long Missing,
    long Kills,
    long Deaths,
    long PmcKills,
    long LongestStreak);

/// <param name="Level">The skill's level with two decimals of the way to the next one.</param>
public sealed record StatsSkill(string Id, string Name, double Level);

public sealed record StatsAchievement(string Id, string Name, string? Rarity, DateTimeOffset At);

/// <param name="Unknown">Raids whose side the logs do not tell (run on this PC).</param>
/// <param name="Minutes">Time of the raids whose end the logs show.</param>
public sealed record RaidMap(string Map, string Name, int Pmc, int Scav, int Unknown, int Minutes);

/// <summary>What stats.import and stats.confirm answer.</summary>
/// <param name="Ask">The file is read and waits for an answer (stats.confirm).</param>
/// <param name="Already">The mode this file was already imported as.</param>
public sealed record ImportResult(PlayerStats Stats, bool Added, ImportQuestion? Ask, string? Already);

/// <param name="Reason">"mode": which game mode it is from (the file does not say). "lower": its numbers are
/// below the last import's of <paramref name="Mode"/>, as after a wipe.</param>
public sealed record ImportQuestion(
    string Reason,
    string? Mode,
    DateTimeOffset TakenAt,
    int? Level,
    double HoursInGame,
    long Raids);

/// <summary>What stats.openProfile answers.</summary>
/// <param name="Direct">False when the logs did not give the account number, so the search page was opened.</param>
public sealed record OpenedProfile(bool Direct);
