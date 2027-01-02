using TarkovApp.Data.Payloads;

namespace TarkovApp.Data.Catalog;

/// <summary>The trimmed payloads the catalogs are built from. Everything after MapConfig may be missing.</summary>
internal sealed record RawData(
    TasksData Tasks,
    Dictionary<string, string> TasksEn,
    MapsData Maps,
    Dictionary<string, string> MapsEn,
    List<MapConfigGroup> MapConfig,
    ItemsData? Items,
    Dictionary<string, string>? ItemsEn,
    Dictionary<string, TraderDto>? Traders,
    Dictionary<string, string>? TradersEn,
    Dictionary<string, HideoutDto>? Hideout,
    Dictionary<string, string>? HideoutEn)
{
    /// <summary>The quests taken from another mode's list, and which, by quest id.</summary>
    public IReadOnlyDictionary<string, string> Borrowed { get; init; } = new Dictionary<string, string>();

    /// <summary>The quests of added-quests.json put into the tasks, by quest id.</summary>
    public IReadOnlyDictionary<string, AddedQuest> Added { get; init; } = new Dictionary<string, AddedQuest>();
}
