namespace TarkovApp.Data;

public enum QuestProgress
{
    NotStarted,
    Active,
    Complete,
    Failed,
}

public enum QuestAvailability
{
    /// <summary>At least one rule cannot be checked and none is known to be unmet.</summary>
    Unknown,
    Available,
    Locked,
}

/// <summary>What is known about the player. Anything left out stays unknown; nothing is assumed.</summary>
public sealed record PlayerFacts
{
    public int? Level { get; init; }

    /// <summary>"BEAR" or "USEC".</summary>
    public string? Faction { get; init; }

    /// <summary>
    /// The state of a quest, or null when it is not known. A quest missing from the logs is not proof that it was
    /// never done, so return <see cref="QuestProgress.NotStarted"/> only when that is certain.
    /// </summary>
    public Func<string, QuestProgress?>? Quest { get; init; }

    /// <summary>Loyalty level by trader id.</summary>
    public IReadOnlyDictionary<string, int>? Loyalty { get; init; }

    /// <summary>Standing by trader id.</summary>
    public IReadOnlyDictionary<string, double>? Standing { get; init; }
}

/// <summary>
/// The contract's requirement: { kind, text, met, questId, counted }. Met is null when it cannot be checked.
/// </summary>
public sealed record Requirement(string Kind, string Text, bool? Met, string? QuestId = null)
{
    /// <summary>For a number of finished quests: those that count. Filled in by who knows the quests' names.</summary>
    public IReadOnlyList<CountedQuest> Counted { get; init; } = [];
}

/// <summary>A quest that counts towards a requirement. Done is false as well when nothing is known of it.</summary>
public sealed record CountedQuest(string Id, string Name, bool Done);

public static class Requirements
{
    public static IReadOnlyList<Requirement> Evaluate(Quest quest, PlayerFacts? facts = null)
    {
        ArgumentNullException.ThrowIfNull(quest);
        facts ??= new PlayerFacts();
        return quest.Rules.Select(rule => new Requirement(rule.Kind, rule.Text, Met(rule, facts), rule.QuestId)).ToList();
    }

    /// <summary>Locked when a rule is known to be unmet, available when every rule is met, otherwise unknown.</summary>
    public static QuestAvailability Availability(IReadOnlyList<Requirement> requirements)
    {
        ArgumentNullException.ThrowIfNull(requirements);
        return requirements.Any(requirement => requirement.Met == false) ? QuestAvailability.Locked
            : requirements.All(requirement => requirement.Met == true) ? QuestAvailability.Available
            : QuestAvailability.Unknown;
    }

    private static bool? Met(UnlockRule rule, PlayerFacts facts) => rule.Kind switch
    {
        "level" => facts.Level is { } level ? level >= rule.Value : null,
        "faction" => facts.Faction is { } faction ? string.Equals(faction, rule.Faction, StringComparison.OrdinalIgnoreCase) : null,
        "quest" => rule.QuestId is { } id && facts.Quest?.Invoke(id) is { } progress ? MetBy(rule.Statuses, progress) : null,
        "loyalty" => rule.TraderId is { } trader && facts.Loyalty?.TryGetValue(trader, out var loyalty) == true
            ? Compare(loyalty, rule.Compare, rule.Value)
            : null,
        "standing" => rule.TraderId is { } trader && facts.Standing?.TryGetValue(trader, out var standing) == true
            ? Compare(standing, rule.Compare, rule.Value)
            : null,
        "questCount" => MetByCount(rule, facts),
        _ => null, // Dialogues and delays cannot be checked.
    };

    // Enough finished quests meet it. Too few do not fail it while the state of others is unknown.
    private static bool? MetByCount(UnlockRule rule, PlayerFacts facts)
    {
        if (rule.Counted.Count == 0 || rule.Compare != ">=" || facts.Quest is not { } progress)
        {
            return null;
        }

        var states = rule.Counted.Select(progress).ToList();
        var done = states.Count(state => state == QuestProgress.Complete);
        return done >= rule.Value ? true
            : done + states.Count(state => state is null) < rule.Value ? false
            : null;
    }

    private static bool? MetBy(IReadOnlyList<string> statuses, QuestProgress progress)
    {
        var met = false;
        var unknown = false;
        foreach (var status in statuses)
        {
            switch (status)
            {
                case "complete":
                    met |= progress == QuestProgress.Complete;
                    break;
                case "active":
                    // A finished quest was active; a failed one may or may not have unlocked its follow-ups.
                    met |= progress is QuestProgress.Active or QuestProgress.Complete;
                    unknown |= progress == QuestProgress.Failed;
                    break;
                case "failed":
                    met |= progress == QuestProgress.Failed;
                    break;
                default:
                    unknown = true;
                    break;
            }
        }

        return met ? true : unknown ? null : false;
    }

    private static bool? Compare(double actual, string compare, double wanted) => compare switch
    {
        ">=" => actual >= wanted,
        "<=" => actual <= wanted,
        ">" => actual > wanted,
        "<" => actual < wanted,
        "==" => actual == wanted,
        _ => null,
    };
}
