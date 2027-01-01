using System.Text.Json;
using TarkovApp.Data.Payloads;

namespace TarkovApp.Data.Download;

/// <summary>Reads raw payloads into the trimmed form. Downloads and local full copies share these.</summary>
internal static class PayloadParsers
{
    public static async Task<T?> Envelope<T>(Stream stream, CancellationToken cancellationToken)
        where T : class =>
        (await JsonSerializer.DeserializeAsync<ApiEnvelope<T>>(stream, PayloadStore.Json, cancellationToken)
            .ConfigureAwait(false))?.Data;

    public static async Task<Dictionary<string, string>?> Translations(Stream stream, CancellationToken cancellationToken)
    {
        var data = await Envelope<Dictionary<string, string?>>(stream, cancellationToken).ConfigureAwait(false);
        return data?.Where(pair => pair.Value is not null).ToDictionary(pair => pair.Key, pair => pair.Value!);
    }

    /// <summary>The item dictionary holds long descriptions too; only names are kept, skills among them (keys of one word).</summary>
    public static async Task<Dictionary<string, string>?> ItemTranslations(Stream stream, CancellationToken cancellationToken)
    {
        var data = await Translations(stream, cancellationToken).ConfigureAwait(false);
        return data?
            .Where(pair => pair.Key.EndsWith(" Name", StringComparison.Ordinal)
                || pair.Key.EndsWith(" ShortName", StringComparison.Ordinal)
                || !pair.Key.Contains(' '))
            .ToDictionary(pair => pair.Key, pair => pair.Value);
    }

    /// <summary>The map config is a plain array; only the interactive drawing of each map is kept.</summary>
    public static async Task<List<MapConfigGroup>?> MapConfig(Stream stream, CancellationToken cancellationToken)
    {
        var groups = await JsonSerializer
            .DeserializeAsync<List<MapConfigGroup>>(stream, PayloadStore.Json, cancellationToken)
            .ConfigureAwait(false);
        if (groups is null)
        {
            return null;
        }

        foreach (var group in groups)
        {
            group.Maps = group.Maps?.Where(map => map.Projection == "interactive").ToList();
        }

        return groups.Where(group => group.Maps is { Count: > 0 }).ToList();
    }
}
