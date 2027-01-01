using TarkovApp.Data.Catalog;

namespace TarkovApp.Data;

/// <summary>Quests by tarkov.dev id.</summary>
public sealed class QuestCatalog
{
    private readonly Dictionary<string, Quest> _byId;

    internal QuestCatalog(IEnumerable<Quest> quests)
    {
        All = quests.OrderBy(quest => quest.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(quest => quest.Id, StringComparer.Ordinal)
            .ToList();
        _byId = All.ToDictionary(quest => quest.Id, StringComparer.Ordinal);
    }

    public IReadOnlyList<Quest> All { get; }

    public Quest? Find(string? id) => id is null ? null : _byId.GetValueOrDefault(id);

    internal static QuestCatalog Build(RawData raw, MapCatalog maps, ItemCatalog items, Dictionary<string, Trader> traders) =>
        new(new QuestBuilder(raw, maps, items, traders).All());
}
