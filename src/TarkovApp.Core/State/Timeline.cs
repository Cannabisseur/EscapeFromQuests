namespace TarkovApp.Core;

/// <summary>An event with the mode, account and selected profile that were in force at its time.</summary>
internal readonly record struct PlacedEvent(GameEvent Event, string? Mode, string? Account, string? Profile);

internal static class Timeline
{
    /// <summary>
    /// Orders events by log time and gives each the mode and account of its session. Facts written
    /// before a session's first mode line or profile selection get those first values: the request
    /// that creates a character comes before the selection of its profile.
    /// </summary>
    public static List<PlacedEvent> Place(IEnumerable<GameEvent> events)
    {
        var ordered = events
            .DistinctBy(e => e.Key)
            .OrderBy(e => e.Time)
            .ThenBy(Rank)
            .ThenBy(e => e.Key, StringComparer.Ordinal)
            .ToList();

        var first = new Dictionary<string, (string? Mode, AccountSelected? Selection)>(StringComparer.Ordinal);
        foreach (var e in ordered)
        {
            var seen = first.GetValueOrDefault(e.Session);
            if (e is ModeChanged mode)
            {
                first[e.Session] = (seen.Mode ?? mode.Mode, seen.Selection);
            }
            else if (e is AccountSelected selection)
            {
                first[e.Session] = (seen.Mode, seen.Selection ?? selection);
            }
        }

        var current = new Dictionary<string, (string? Mode, AccountSelected? Selection)>(StringComparer.Ordinal);
        var placed = new List<PlacedEvent>(ordered.Count);
        foreach (var e in ordered)
        {
            if (!current.TryGetValue(e.Session, out var state))
            {
                state = first.GetValueOrDefault(e.Session);
            }

            if (e is ModeChanged mode)
            {
                state.Mode = mode.Mode;
            }
            else if (e is AccountSelected selection)
            {
                state.Selection = selection;
            }

            current[e.Session] = state;
            placed.Add(new PlacedEvent(e, state.Mode, state.Selection?.Account, state.Selection?.Profile));
        }

        return placed;
    }

    /// <summary>"Me": the account of the latest profile selection.</summary>
    public static string? LatestAccount(List<PlacedEvent> placed) =>
        (placed.LastOrDefault(p => p.Event is AccountSelected).Event as AccountSelected)?.Account;

    // Order of events written in the same millisecond. A transit writes "match over" for one raid and
    // "confirmed" for the next at once: the end has to come first.
    private static int Rank(GameEvent e) => e switch
    {
        ModeChanged => 0,
        RaidSignal { Signal: RaidSignalKind.MatchOver or RaidSignalKind.Disconnected or RaidSignalKind.LocalEnd } end =>
            10 + (int)end.Signal,
        AccountSelected => 30,
        CharacterReset => 31,
        RaidSignal raid => 40 + (int)raid.Signal,
        _ => 100,
    };
}

/// <summary>What the logs say about the player right now.</summary>
/// <param name="Account">Hashed id of "me", null before any profile selection.</param>
/// <param name="Mode">Mode of the latest "Session mode" line.</param>
/// <param name="ReadUntil">Time of the newest event.</param>
/// <param name="UnknownModes">Modes other than pve and regular, kept as separate tracks; worth a warning.</param>
public sealed record LogSummary(
    string? Account,
    string? Mode,
    DateTimeOffset? ReadUntil,
    IReadOnlyList<string> UnknownModes)
{
    public static LogSummary From(IEnumerable<GameEvent> events)
    {
        var placed = Timeline.Place(events);
        var modes = placed.Select(p => p.Event).OfType<ModeChanged>().Select(m => m.Mode).ToList();
        return new LogSummary(
            Timeline.LatestAccount(placed),
            modes.Count > 0 ? modes[^1] : null,
            placed.Count > 0 ? placed[^1].Event.Time : null,
            [.. modes.Distinct().Where(m => m is not (GameModes.Pve or GameModes.Regular))]);
    }
}

public static class GameModes
{
    public const string Pve = "pve";
    public const string Regular = "regular";
}
