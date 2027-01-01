using System.Text.Json;

namespace TarkovApp.Data;

/// <summary>One of the game's counters of finished quests: whose quests it counts and from which loyalty level.</summary>
/// <param name="Level">Null when it is not known.</param>
/// <param name="Confirmed">False when the level is only probable.</param>
internal sealed record QuestCounter(
    string Id, string Trader, string TraderName, int? Level, bool Confirmed, IReadOnlyList<string> Sources, string Date);

/// <summary>The counters of quest-counters.json, by id, and the words of a condition that counts with one.</summary>
internal static class QuestCounters
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    public static IReadOnlyDictionary<string, QuestCounter> Known { get; } = Load();

    /// <summary>The counter of the id, when it counts the quests of this trader.</summary>
    public static QuestCounter? Find(string? id, string? traderId) =>
        id is not null && Known.TryGetValue(id, out var counter) && counter.Trader == traderId ? counter : null;

    /// <summary>The condition in the player's words; the level is left open when it is not known.</summary>
    /// <param name="listed">How many quests the data lists as counting; 0 when it lists none.</param>
    public static string Text(double count, string trader, QuestCounter? counter, int listed = 0) => FormattableString.Invariant(counter switch
    {
        { Level: { } level, Confirmed: true } => $"Finish {count} of {trader}'s loyalty level {level} quests",
        { Level: { } level } => (FormattableString)$"Finish {count} of {trader}'s quests, probably from loyalty level {level}",
        _ when listed > 0 => $"Finish {count} of {listed} certain quests of {trader}",
        _ => $"Finish {count} of {trader}'s quests from a certain loyalty level (tarkov.dev does not say which)",
    });

    private static Dictionary<string, QuestCounter> Load()
    {
        using var stream = typeof(QuestCounters).Assembly.GetManifestResourceStream("TarkovApp.Data.quest-counters.json")
            ?? throw new InvalidOperationException("quest-counters.json is not built in.");
        return (JsonSerializer.Deserialize<CounterFile>(stream, Web)?.Counters ?? [])
            .ToDictionary(counter => counter.Id, StringComparer.Ordinal);
    }

    private sealed record CounterFile(List<QuestCounter> Counters);
}
