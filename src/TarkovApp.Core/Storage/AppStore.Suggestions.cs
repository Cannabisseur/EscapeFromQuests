namespace TarkovApp.Core;

/// <summary>A suggested completion the player set aside. <paramref name="Account"/> is "" when no account was known.</summary>
public sealed record DismissedSuggestion(string Account, string Mode, string QuestId, DateTimeOffset At);

/// <summary>The "Not now" answers, apart from the log events and the manual changes.</summary>
public sealed partial class AppStore
{
    private const string SuggestionSchema = """
        CREATE TABLE IF NOT EXISTS dismissed_suggestions (
            account TEXT NOT NULL, mode TEXT NOT NULL, quest_id TEXT NOT NULL, dismissed_at TEXT NOT NULL,
            PRIMARY KEY (account, mode, quest_id));
        """;

    public IReadOnlyList<DismissedSuggestion> LoadDismissedSuggestions() =>
        Query(
            "SELECT account, mode, quest_id, dismissed_at FROM dismissed_suggestions",
            r => new DismissedSuggestion(r.GetString(0), r.GetString(1), r.GetString(2), Time(r.GetString(3))));

    public void DismissSuggestion(string? account, string mode, string questId, DateTimeOffset at) =>
        Execute(
            "INSERT OR REPLACE INTO dismissed_suggestions (account, mode, quest_id, dismissed_at) "
            + "VALUES ($account, $mode, $quest, $at)",
            ("$account", account ?? string.Empty),
            ("$mode", mode),
            ("$quest", questId),
            ("$at", Stamp(at)));
}
