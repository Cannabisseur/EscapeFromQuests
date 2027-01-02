using System.Globalization;
using System.Text.Json;

namespace TarkovApp.Data;

/// <summary>A quest the game no longer offers, known by name only.</summary>
/// <param name="Event">An event quest, or one that only follows one; the event is over.</param>
public sealed record OldQuest(string Name, string Trader, bool Event = false);

/// <summary>
/// The names of old-quests.json, by id: old, removed and past event quests that the data does not list, so that what
/// only the logs know still has its name.
/// </summary>
public static class OldQuests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static readonly OldFile Book = Load();

    public static IReadOnlyDictionary<string, OldQuest> Known => Book.Quests;

    /// <summary>When the list was checked: its events were over then.</summary>
    public static DateTimeOffset Checked { get; } =
        DateTimeOffset.Parse(Book.Checked, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

    private static OldFile Load()
    {
        using var stream = typeof(OldQuests).Assembly.GetManifestResourceStream("TarkovApp.Data.old-quests.json")
            ?? throw new InvalidOperationException("old-quests.json is not built in.");
        return JsonSerializer.Deserialize<OldFile>(stream, Web)!;
    }

    private sealed record OldFile(string Checked, Dictionary<string, OldQuest> Quests);
}
