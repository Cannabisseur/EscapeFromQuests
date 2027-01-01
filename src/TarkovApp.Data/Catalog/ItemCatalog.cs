using System.Text.Json;
using TarkovApp.Data.Catalog;
using TarkovApp.Data.Payloads;

namespace TarkovApp.Data;

public sealed record ItemInfo(string Id, string Name, string ShortName, string? IconUrl)
{
    /// <summary>The handbook groups the item is in, by name, the nearest first; empty where the data has none.</summary>
    public IReadOnlyList<string> Groups { get; init; } = [];
}

/// <summary>A station. <paramref name="StartLevel"/> is what every character has from the start.</summary>
public sealed record HideoutStation(
    string Id, string Name, IReadOnlyList<HideoutLevel> Levels, string? ImageUrl = null, int StartLevel = 0);

public sealed record HideoutLevel(int Level, IReadOnlyList<Item> Items);

/// <summary>Items and quest items by id, and the hideout's item requirements.</summary>
public sealed class ItemCatalog
{
    private readonly Dictionary<string, ItemInfo> _items = new(StringComparer.Ordinal);

    private ItemCatalog()
    {
    }

    public int Count => _items.Count;

    public IReadOnlyList<HideoutStation> Hideout { get; private set; } = [];

    public ItemInfo? Find(string id) => _items.GetValueOrDefault(id);

    /// <summary>The handbook groups of an item, the nearest first.</summary>
    public IReadOnlyList<string> GroupsOf(string id) => Find(id)?.Groups ?? [];

    /// <summary>The contract's Item for an id. Never null: an unknown id gives "Unknown item".</summary>
    public Item Get(string id, int count = 1, bool foundInRaid = false) =>
        Find(id) is { } info
            ? new Item(info.Id, info.Name, info.ShortName, info.IconUrl, count, foundInRaid)
            : new Item(id, "Unknown item", "?", null, count, foundInRaid);

    internal static ItemCatalog Build(RawData raw)
    {
        var catalog = new ItemCatalog();
        var english = raw.ItemsEn;

        if (raw.Items?.Items is { } items)
        {
            foreach (var (id, item) in items)
            {
                var name = Words.Find(english, item.Name) ?? Words.Prettify(item.NormalizedName);
                catalog._items[id] = new ItemInfo(
                    id, name, Words.Find(english, item.ShortName) ?? name, UrlPolicy.Image(item.IconLink))
                {
                    Groups = [.. (item.HandbookCategories ?? []).Select(group => Words.Find(english, group)).OfType<string>()],
                };
            }
        }

        // Without the items payload the names still resolve, and icons follow tarkov.dev's usual address.
        foreach (var key in english?.Keys ?? Enumerable.Empty<string>())
        {
            if (!key.EndsWith(" Name", StringComparison.Ordinal) || Words.Find(english, key) is not { } name)
            {
                continue;
            }

            var id = key[..^" Name".Length];
            catalog._items.TryAdd(id, new ItemInfo(
                id,
                name,
                Words.Find(english, id + " ShortName") ?? name,
                raw.Items is null ? UrlPolicy.Image($"https://assets.tarkov.dev/{id}-icon.webp") : null));
        }

        // Quest items are not stash items; they come with the tasks.
        foreach (var (id, item) in raw.Tasks.QuestItems ?? [])
        {
            var name = Words.Find(raw.TasksEn, item.Name) ?? "Quest item";
            catalog._items[id] = new ItemInfo(
                id, name, Words.Find(raw.TasksEn, item.ShortName) ?? name, UrlPolicy.Image(item.IconLink));
        }

        catalog.Hideout = (raw.Hideout?.Values ?? Enumerable.Empty<HideoutDto>())
            .Where(station => station.Id is not null)
            .Select(station => new HideoutStation(
                station.Id!,
                Words.Find(raw.HideoutEn, station.Name) ?? Words.Prettify(station.NormalizedName),
                (station.Levels ?? [])
                    .Select(level => new HideoutLevel(
                        (int)(level.Level ?? 0),
                        (level.ItemRequirements ?? [])
                            .Where(required => required.Item is not null)
                            .Select(required => catalog.Get(
                                required.Item!, (int)(required.Count ?? 1), IsFoundInRaid(required.Attributes)))
                            .ToList()))
                    .OrderBy(level => level.Level)
                    .ToList(),
                UrlPolicy.Image(station.ImageLink),
                station.NormalizedName == "stash" ? 1 : 0))
            .OrderBy(station => station.Name, StringComparer.Ordinal)
            .ToList();
        return catalog;
    }

    private static bool IsFoundInRaid(JsonElement? attributes) =>
        attributes is { ValueKind: JsonValueKind.Object } value
        && value.TryGetProperty("foundInRaid", out var found)
        && found.ValueKind == JsonValueKind.True;
}
