using System.Text.Json;

namespace TarkovApp.Data;

/// <summary>A quest the data still holds that is probably no longer in the game, checked by hand.</summary>
internal sealed record RemovedQuest(string Name, string Reason, IReadOnlyList<string> Sources, string Date);

/// <summary>The quests of removed-quests.json, by id.</summary>
internal static class RemovedQuests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    public static IReadOnlyDictionary<string, RemovedQuest> Known { get; } = Load();

    private static Dictionary<string, RemovedQuest> Load()
    {
        using var stream = typeof(RemovedQuests).Assembly.GetManifestResourceStream("TarkovApp.Data.removed-quests.json")
            ?? throw new InvalidOperationException("removed-quests.json is not built in.");
        return JsonSerializer.Deserialize<RemovedFile>(stream, Web)?.Quests ?? [];
    }

    private sealed record RemovedFile(Dictionary<string, RemovedQuest> Quests);
}
