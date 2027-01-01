using TarkovApp.Data;

namespace TarkovApp.App;

// Daily and weekly tasks. The logs say only that one was completed, with which trader and when: not which
// task it was, not whether it was daily or weekly, and nothing of the ones open (docs\research\01-local-game-data.md).
public sealed partial class CompanionApp
{
    private const int RecentCompletions = 30;

    private async Task<OperationalTasks> OperationalAsync(CancellationToken cancellationToken)
    {
        var player = await PlayerAsync(cancellationToken).ConfigureAwait(false);
        var weekAgo = Now - TimeSpan.FromDays(7);
        Trader TraderOf(string? id) => player.Data.FindTrader(id) ?? new Trader(id ?? "", "Unknown trader", null);

        var done = player.Log.Repeatables;
        return new OperationalTasks(
            player.Log.ResetAt,
            done.Count,
            [.. done.GroupBy(completion => completion.TraderId)
                .Select(group => new OperationalTrader(
                    TraderOf(group.Key),
                    group.Count(),
                    group.Count(completion => completion.At >= weekAgo),
                    group.Max(completion => completion.At)))
                .OrderByDescending(trader => trader.LastAt)],
            [.. done.OrderByDescending(completion => completion.At)
                .Take(RecentCompletions)
                .Select(completion => new OperationalCompletion(TraderOf(completion.TraderId), completion.At))]);
    }
}

/// <summary>What the logs tell of daily and weekly tasks, counted since the last character reset seen.</summary>
public sealed record OperationalTasks(
    DateTimeOffset? ResetAt,
    int Total,
    IReadOnlyList<OperationalTrader> Traders,
    IReadOnlyList<OperationalCompletion> Recent);

public sealed record OperationalTrader(Trader Trader, int Total, int LastWeek, DateTimeOffset LastAt);

public sealed record OperationalCompletion(Trader Trader, DateTimeOffset At);
