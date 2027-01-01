namespace TarkovApp.Core;

/// <summary>What the logs say was in force at a moment.</summary>
public static class GameContext
{
    /// <summary>The mode and account of the last thing logged up to then; null where the logs do not say.</summary>
    public static (string? Mode, string? Account) At(IEnumerable<GameEvent> events, DateTimeOffset time)
    {
        var last = Timeline.Place(events).LastOrDefault(p => p.Event.Time <= time);
        return (last.Mode, last.Account);
    }
}
