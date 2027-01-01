using System.Text.Json;
using TarkovApp.Data.Payloads;

namespace TarkovApp.Data.Download;

/// <summary>One file the client keeps: where it comes from, how to read it and what a sane copy holds.</summary>
internal abstract class Endpoint(string name, bool shared, int minimum)
{
    public string Name { get; } = name;

    /// <summary>Not tied to a game mode (the map drawing config).</summary>
    public bool Shared { get; } = shared;

    /// <summary>The smallest plausible number of entries in a good copy.</summary>
    public int Minimum { get; } = minimum;

    public abstract Uri Url(GameMode mode, TarkovDataOptions options);

    /// <summary>Reads a raw payload and returns its trimmed form and number of valid entries.</summary>
    public abstract Task<(object? Data, int Count)> ParseAsync(Stream stream, CancellationToken cancellationToken);

    /// <summary>Writes the trimmed form with its HTTP validators to the store.</summary>
    public abstract void Store(
        string path, object data, int count, string source, string? etag, string? lastModified, DateTimeOffset fetchedAt);
}

internal sealed class Endpoint<T>(
    string name,
    bool shared,
    int minimum,
    Func<GameMode, TarkovDataOptions, Uri> url,
    Func<Stream, CancellationToken, Task<T?>> parse,
    Func<T, int> count) : Endpoint(name, shared, minimum)
    where T : class
{
    public override Uri Url(GameMode mode, TarkovDataOptions options) => url(mode, options);

    public override async Task<(object? Data, int Count)> ParseAsync(Stream stream, CancellationToken cancellationToken)
    {
        var data = await parse(stream, cancellationToken).ConfigureAwait(false);
        return data is null ? (null, 0) : (data, count(data));
    }

    public override void Store(
        string path, object data, int entries, string source, string? etag, string? lastModified, DateTimeOffset fetchedAt) =>
        PayloadStore.Write(path, new StoredPayload<T>
        {
            FormatVersion = PayloadStore.FormatVersion,
            Source = source,
            ETag = etag,
            LastModified = lastModified,
            FetchedAt = fetchedAt,
            Count = entries,
            Data = (T)data,
        });
}

/// <summary>The endpoints and the checks a payload has to pass before it replaces the last good copy.</summary>
internal static class Endpoints
{
    public const string Tasks = "tasks";
    public const string TasksEn = "tasks_en";
    public const string Maps = "maps";
    public const string MapsEn = "maps_en";
    public const string Items = "items";
    public const string ItemsEn = "items_en";
    public const string Traders = "traders";
    public const string TradersEn = "traders_en";
    public const string Hideout = "hideout";
    public const string HideoutEn = "hideout_en";
    public const string MapConfig = "mapcfg";

    public static IReadOnlyList<Endpoint> All(TarkovDataOptions options) =>
    [
        Api<TasksData>(Tasks, options, 200, PayloadParsers.Envelope<TasksData>,
            data => data.Tasks?.Values.Count(task => task is { Id: not null, Trader: not null, Objectives: not null }) ?? 0),
        Api(TasksEn, options, 1000, PayloadParsers.Translations, words => words.Count),
        Api<MapsData>(Maps, options, 10, PayloadParsers.Envelope<MapsData>,
            data => data.Maps?.Values.Count(map => map is { Id: not null, NormalizedName: not null, Extracts: not null }) ?? 0),
        Api(MapsEn, options, 40, PayloadParsers.Translations, words => words.Count),
        Api<ItemsData>(Items, options, 2000, PayloadParsers.Envelope<ItemsData>,
            data => data.Items?.Values.Count(item => item is { Name: not null, IconLink: not null }) ?? 0),
        Api(ItemsEn, options, 2000, PayloadParsers.ItemTranslations,
            words => words.Keys.Count(key => key.EndsWith(" Name", StringComparison.Ordinal))),
        Api<Dictionary<string, TraderDto>>(Traders, options, 8, PayloadParsers.Envelope<Dictionary<string, TraderDto>>,
            data => data.Values.Count(trader => trader is { Id: not null, NormalizedName: not null })),
        Api(TradersEn, options, 8, PayloadParsers.Translations, words => words.Count),
        Api<Dictionary<string, HideoutDto>>(Hideout, options, 15, PayloadParsers.Envelope<Dictionary<string, HideoutDto>>,
            data => data.Values.Count(station => station is { Id: not null, Levels: not null })),
        Api(HideoutEn, options, 10, PayloadParsers.Translations, words => words.Count),
        new Endpoint<List<MapConfigGroup>>(
            MapConfig,
            shared: true,
            options.Minimum(MapConfig, 8),
            (_, settings) => settings.MapConfigUrl,
            PayloadParsers.MapConfig,
            groups => groups.Count(group => group.Maps!.Any(map => map is { Key: not null, Bounds.Count: 2 }))),
    ];

    private static Endpoint<T> Api<T>(
        string name,
        TarkovDataOptions options,
        int minimum,
        Func<Stream, CancellationToken, Task<T?>> parse,
        Func<T, int> count)
        where T : class =>
        new(
            name,
            shared: false,
            options.Minimum(name, minimum),
            (mode, settings) => new Uri(settings.ApiBase, $"{mode.ApiName()}/{name}"),
            parse,
            count);
}
