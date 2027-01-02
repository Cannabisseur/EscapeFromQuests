namespace TarkovApp.Data;

public sealed class TarkovDataOptions
{
    public Uri ApiBase { get; init; } = new("https://json.tarkov.dev/");

    public Uri MapConfigUrl { get; init; } =
        new("https://raw.githubusercontent.com/the-hideout/tarkov-dev/main/src/data/maps.json");

    /// <summary>Names the app and nothing about the person running it.</summary>
    public string UserAgent { get; init; } = "TarkovApp-Data/0.1";

    /// <summary>Time allowed for one request, body included.</summary>
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(90);

    /// <summary>Replaces the built-in smallest plausible entry count of an endpoint. Meant for tests.</summary>
    public IReadOnlyDictionary<string, int> MinimumCounts { get; init; } = new Dictionary<string, int>();

    /// <summary>Whether the quests of added-quests.json that the downloaded data lacks are added.</summary>
    public bool AddedQuests { get; init; } = true;

    internal int Minimum(string endpoint, int fallback) => MinimumCounts.GetValueOrDefault(endpoint, fallback);
}
