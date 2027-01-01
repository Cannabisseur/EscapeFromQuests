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
        var applied = reads
            .Where(r => r.Stored.State == ScreenRead.Applied
                && r.Stored.Mode == log.Mode
                && (r.Stored.Account.Length == 0 || log.Account is null || r.Stored.Account == log.Account)
                && (log.ResetAt is not { } reset || r.Stored.TakenAt >= reset))
            .OrderBy(r => r.Stored.TakenAt);
        foreach (var read in applied)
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

    /// <summary>The quest the player gave exactly this name.</summary>
    public static string? Named(IReadOnlyDictionary<string, string> names, string name) =>
        names.FirstOrDefault(n => string.Equals(n.Value, name.Trim(), StringComparison.OrdinalIgnoreCase)).Key;
}
