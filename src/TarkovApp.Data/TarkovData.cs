using TarkovApp.Data.Catalog;
using TarkovApp.Data.Download;
using TarkovApp.Data.Payloads;

namespace TarkovApp.Data;

/// <summary>Paths of full payload files saved from tarkov.dev, for use without a cache (tests, tools).</summary>
public sealed record PayloadFiles(
    string Tasks,
    string TasksEn,
    string Maps,
    string MapsEn,
    string MapConfig,
    string? Items = null,
    string? ItemsEn = null,
    string? Traders = null,
    string? TradersEn = null,
    string? Hideout = null,
    string? HideoutEn = null)
{
    /// <summary>Whether the quests of added-quests.json that the files lack are added, as the app does.</summary>
    public bool AddedQuests { get; init; }
}

/// <summary>One game mode's data, ready to query.</summary>
public sealed class TarkovData
{
    private readonly Dictionary<string, Trader> _traders;

    private TarkovData(
        GameMode mode, DateTimeOffset? updated, QuestCatalog quests, MapCatalog maps, ItemCatalog items,
        Dictionary<string, Trader> traders)
    {
        _traders = traders;
        Mode = mode;
        Updated = updated;
        Quests = quests;
        Maps = maps;
        Items = items;
        Pins = new PinBuilder(quests, maps, items);
    }

    /// <summary>The level table and the names an imported profile needs.</summary>
    public StatsCatalog Stats { get; private init; } = StatsCatalog.None;

    public GameMode Mode { get; }

    /// <summary>The newest date the server gave for the content.</summary>
    public DateTimeOffset? Updated { get; }

    public QuestCatalog Quests { get; }
    public MapCatalog Maps { get; }
    public ItemCatalog Items { get; }
    public PinBuilder Pins { get; }

    /// <summary>A trader by id, or null. Also for traders that are not the giver of any quest.</summary>
    public Trader? FindTrader(string? id) => id is null ? null : _traders.GetValueOrDefault(id);

    internal static TarkovData Build(GameMode mode, DateTimeOffset? updated, RawData raw, bool addedQuests)
    {
        Corrections.Apply(Corrections.Known, mode, raw); // mistakes of the data checked by hand
        if (addedQuests)
        {
            raw = AddedQuests.Apply(raw); // in the game, not yet in the data
        }

        var items = ItemCatalog.Build(raw);
        var maps = MapCatalog.Build(raw, items);
        var traders = QuestBuilder.Traders(raw);
        return new TarkovData(mode, updated, QuestCatalog.Build(raw, maps, items, traders), maps, items, traders)
        {
            Stats = StatsCatalog.Build(raw),
        };
    }

    /// <summary>Builds the catalogs straight from full payload files. A file that is left out is done without.</summary>
    public static async Task<TarkovData> LoadFilesAsync(
        GameMode mode, PayloadFiles files, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(files);

        async Task<T> Required<T>(string path, Func<Stream, CancellationToken, Task<T?>> parse)
            where T : class
        {
            await using var stream = File.OpenRead(path);
            return await parse(stream, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidDataException($"{Path.GetFileName(path)} holds no data.");
        }

        async Task<T?> Optional<T>(string? path, Func<Stream, CancellationToken, Task<T?>> parse)
            where T : class =>
            path is null ? null : await Required(path, parse).ConfigureAwait(false);

        var raw = new RawData(
            await Required(files.Tasks, PayloadParsers.Envelope<TasksData>).ConfigureAwait(false),
            await Required(files.TasksEn, PayloadParsers.Translations).ConfigureAwait(false),
            await Required(files.Maps, PayloadParsers.Envelope<MapsData>).ConfigureAwait(false),
            await Required(files.MapsEn, PayloadParsers.Translations).ConfigureAwait(false),
            await Required(files.MapConfig, PayloadParsers.MapConfig).ConfigureAwait(false),
            await Optional(files.Items, PayloadParsers.Envelope<ItemsData>).ConfigureAwait(false),
            await Optional(files.ItemsEn, PayloadParsers.ItemTranslations).ConfigureAwait(false),
            await Optional(files.Traders, PayloadParsers.Envelope<Dictionary<string, TraderDto>>).ConfigureAwait(false),
            await Optional(files.TradersEn, PayloadParsers.Translations).ConfigureAwait(false),
            await Optional(files.Hideout, PayloadParsers.Envelope<Dictionary<string, HideoutDto>>).ConfigureAwait(false),
            await Optional(files.HideoutEn, PayloadParsers.Translations).ConfigureAwait(false));
        return Build(mode, File.GetLastWriteTimeUtc(files.Tasks), raw, files.AddedQuests);
    }
}
