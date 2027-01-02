using System.Text.Json.Serialization;

namespace TarkovApp.Core;

/// <summary>Status names of the contract. The logs only ever give active, complete and failed.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<QuestStatus>))]
public enum QuestStatus
{
    [JsonStringEnumMemberName("active")]
    Active,

    [JsonStringEnumMemberName("complete")]
    Complete,

    [JsonStringEnumMemberName("failed")]
    Failed,

    [JsonStringEnumMemberName("available")]
    Available,

    [JsonStringEnumMemberName("locked")]
    Locked,
}

[JsonConverter(typeof(JsonStringEnumConverter<QuestSource>))]
public enum QuestSource
{
    [JsonStringEnumMemberName("none")]
    None,

    [JsonStringEnumMemberName("log")]
    Log,

    [JsonStringEnumMemberName("manual")]
    Manual,
}

public sealed record QuestState(string QuestId, QuestStatus Status, QuestSource Source, DateTimeOffset Since, string? TraderId);

/// <summary>A finished daily or weekly quest. The logs do not say which task it was.</summary>
public sealed record RepeatableCompletion(string TemplateId, string? TraderId, DateTimeOffset At);

/// <summary>A status set by hand. <paramref name="Account"/> is "" when no account was known.</summary>
public sealed record ManualQuestStatus(string Account, string Mode, string QuestId, QuestStatus Status, DateTimeOffset ChangedAt);

/// <summary>An objective ticked or counted by hand.</summary>
public sealed record ManualObjective(
    string Account,
    string Mode,
    string QuestId,
    string ObjectiveId,
    bool Done,
    int? Count,
    DateTimeOffset ChangedAt);

public sealed record ManualData(IReadOnlyList<ManualQuestStatus> Quests, IReadOnlyList<ManualObjective> Objectives)
{
    public static ManualData Empty { get; } = new([], []);
}

/// <summary>Quest states of one mode and account since the last character creation.</summary>
/// <param name="ResetAt">Time of that creation, null if the logs hold none.</param>
/// <param name="Quests">Only quests the logs or a manual change say something about.</param>
/// <param name="Objectives">Manual objective progress that still applies.</param>
public sealed record QuestLog(
    string Mode,
    string? Account,
    DateTimeOffset? ResetAt,
    IReadOnlyDictionary<string, QuestState> Quests,
    IReadOnlyList<RepeatableCompletion> Repeatables,
    IReadOnlyList<ManualObjective> Objectives);

public static class QuestStateBuilder
{
    // Repeatable tasks whose messages were read before their form was known, and so are kept as a quest's.
    private static readonly HashSet<string> ReadAsQuests = new(StringComparer.Ordinal) { "68fa00bda5ef093c440fb0ba" };

    /// <summary>
    /// Rules: the latest message of a quest wins. A character creation hides everything before it,
    /// manual changes included. A manual status holds until a log message newer than the change
    /// arrives. Objective ticks older than a later failure of the quest are dropped.
    /// </summary>
    /// <param name="events">All log events, in any order.</param>
    /// <param name="mode">"pve", "regular" or another mode value from the logs.</param>
    /// <param name="account">Hashed account id; by default that of the latest profile selection.</param>
    /// <param name="manual">Changes made by hand.</param>
    public static QuestLog Build(
        IEnumerable<GameEvent> events,
        string mode,
        string? account = null,
        ManualData? manual = null)
    {
        var placed = Timeline.Place(events);
        account ??= Timeline.LatestAccount(placed);
        var mine = placed
            .Where(p => p.Mode == mode && (account is null || p.Account is null || p.Account == account))
            .Select(p => p.Event)
            .ToList();
        var resetAt = mine.OfType<CharacterReset>().Select(r => (DateTimeOffset?)r.Time).Max();

        var quests = new Dictionary<string, QuestState>(StringComparer.Ordinal);
        var failedAt = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        var repeatables = new List<RepeatableCompletion>();
        var messages = mine.OfType<QuestMessage>()
            .Where(q => resetAt is null || q.Time >= resetAt)
            .OrderBy(q => q.SentAt)
            .ThenBy(q => q.Time);
        foreach (var message in messages)
        {
            if (message.Repeatable || ReadAsQuests.Contains(message.QuestId))
            {
                if (message.Kind == QuestMessageKind.Finished)
                {
                    repeatables.Add(new RepeatableCompletion(message.QuestId, message.TraderId, message.SentAt));
                }

                continue;
            }

            var status = message.Kind switch
            {
                QuestMessageKind.Started => QuestStatus.Active,
                QuestMessageKind.Failed => QuestStatus.Failed,
                _ => QuestStatus.Complete,
            };
            if (message.Kind == QuestMessageKind.Failed)
            {
                failedAt[message.QuestId] = message.SentAt;
            }

            var trader = message.TraderId ?? quests.GetValueOrDefault(message.QuestId)?.TraderId;
            quests[message.QuestId] = new QuestState(message.QuestId, status, QuestSource.Log, message.SentAt, trader);
        }

        bool Applies(string entryAccount, string entryMode, DateTimeOffset changedAt) =>
            entryMode == mode && (entryAccount == account || entryAccount.Length == 0) && (resetAt is null || changedAt >= resetAt);

        var objectives = new List<ManualObjective>();
        if (manual is not null)
        {
            var changes = manual.Quests.Where(m => Applies(m.Account, m.Mode, m.ChangedAt)).OrderBy(m => m.ChangedAt);
            foreach (var change in changes)
            {
                var existing = quests.GetValueOrDefault(change.QuestId);
                if (existing is { Source: QuestSource.Log } && existing.Since >= change.ChangedAt)
                {
                    continue;
                }

                quests[change.QuestId] =
                    new QuestState(change.QuestId, change.Status, QuestSource.Manual, change.ChangedAt, existing?.TraderId);
            }

            objectives.AddRange(manual.Objectives
                .Where(o => Applies(o.Account, o.Mode, o.ChangedAt))
                .GroupBy(o => (o.QuestId, o.ObjectiveId))
                .Select(g => g.MaxBy(o => o.ChangedAt)!)
                .Where(o => !failedAt.TryGetValue(o.QuestId, out var failed) || failed < o.ChangedAt));
        }

        return new QuestLog(mode, account, resetAt, quests, repeatables, objectives);
    }
}
