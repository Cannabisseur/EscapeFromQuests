using TarkovApp.Core;

namespace TarkovApp.App;

/// <summary>
/// What the applied Tasks screenshots still say about the open quests of one mode and account. A
/// quest that was finished, failed, started again or belongs to an older character since a
/// screenshot was taken gets nothing from it.
/// </summary>
internal sealed class ScreenProgress
{
    // The game server's clock, which times the logs, may differ a little from this PC's.
    private static readonly TimeSpan ClockSlack = TimeSpan.FromMinutes(2);

    private readonly Dictionary<string, (int Percent, DateTimeOffset At)> _percent = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Quest, string Objective), (bool Done, DateTimeOffset At)> _ticks = [];

    public static ScreenProgress None { get; } = new();

    /// <summary>The newest word of the screenshots on each objective.</summary>
    public IReadOnlyDictionary<(string Quest, string Objective), (bool Done, DateTimeOffset At)> Ticks => _ticks;

    public (int Percent, DateTimeOffset At)? Percent(string questId) =>
        _percent.TryGetValue(questId, out var seen) ? seen : null;

    /// <param name="names">Names the player gave to quests the data does not know.</param>
    public static ScreenProgress From(
        IEnumerable<ScreenRead> reads, QuestLog log, IReadOnlyDictionary<string, string> names)
    {
        var progress = new ScreenProgress();
        foreach (var read in Applied(reads, log))
        {
            var at = read.Stored.TakenAt;
            foreach (var row in read.Data.Rows)
            {
                if ((row.QuestId ?? Named(names, row.Name)) is not { } id
                    || !log.Quests.TryGetValue(id, out var state)
                    || state.Status != QuestStatus.Active
                    || (state.Source == QuestSource.Log && at < state.Since - ClockSlack))
                {
                    continue;
                }

                if (row.Percent is { } percent)
                {
                    progress._percent[id] = (percent, at);
                }

                foreach (var objective in row.Objectives)
                {
                    if (objective.ObjectiveId is { } objectiveId)
                    {
                        progress._ticks[(id, objectiveId)] = (objective.Done, at);
                    }
                }
            }
        }

        return progress;
    }

    /// <summary>
    /// The log, with a quest the app takes to be gone from the game made active when an applied screenshot
    /// shows it and nothing else speaks of it: the game had it open. Nothing is stored, so discarding the
    /// reading takes that back.
    /// </summary>
    public static QuestLog Revive(QuestLog log, IEnumerable<ScreenRead> reads, Func<string, bool> gone)
    {
        var quests = new Dictionary<string, QuestState>(log.Quests, StringComparer.Ordinal);
        foreach (var read in Applied(reads, log))
        {
            foreach (var row in read.Data.Rows)
            {
                if (row.QuestId is { } id && row.Status == ScreenRow.Open && gone(id) && !quests.ContainsKey(id))
                {
                    quests[id] = new QuestState(id, QuestStatus.Active, QuestSource.None, read.Stored.TakenAt, null);
                }
            }
        }

        return quests.Count == log.Quests.Count ? log : log with { Quests = quests };
    }

    // The readings that count for this mode, account and character, oldest first.
    private static IOrderedEnumerable<ScreenRead> Applied(IEnumerable<ScreenRead> reads, QuestLog log) => reads
        .Where(r => r.Stored.State == ScreenRead.Applied
            && r.Stored.Mode == log.Mode
            && (r.Stored.Account.Length == 0 || log.Account is null || r.Stored.Account == log.Account)
            && (log.ResetAt is not { } reset || r.Stored.TakenAt >= reset))
        .OrderBy(r => r.Stored.TakenAt);

    /// <summary>The quest the player gave exactly this name.</summary>
    public static string? Named(IReadOnlyDictionary<string, string> names, string name) =>
        names.FirstOrDefault(n => string.Equals(n.Value, name.Trim(), StringComparison.OrdinalIgnoreCase)).Key;
}
