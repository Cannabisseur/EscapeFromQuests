using System.Globalization;
using System.Net;
using System.Text.Json;
using TarkovApp.Data.Catalog;
using TarkovApp.Data.Download;
using TarkovApp.Data.Payloads;

namespace TarkovApp.Data;

/// <summary>
/// Downloads quest, map and item data per game mode into a folder the caller chooses, and loads it from there.
/// Every refresh asks the server with the ETag and date of the last good copy (the server's max-age of eight days
/// is ignored). A payload replaces that copy only after it parses and holds a plausible number of entries, so a
/// broken or unreachable server leaves the app working with what it has.
/// </summary>
public sealed partial class TarkovDataClient
{
    private readonly string _cacheDirectory;
    private readonly HttpClient _http;
    private readonly TarkovDataOptions _options;
    private readonly SemaphoreSlim _refreshing = new(1, 1);

    public TarkovDataClient(string cacheDirectory, HttpClient? http = null, TarkovDataOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDirectory);
        _cacheDirectory = cacheDirectory;
        _http = http ?? CreateHttpClient();
        _options = options ?? new TarkovDataOptions();
    }

    /// <summary>A client that accepts compressed responses. Timeouts are handled per request.</summary>
    public static HttpClient CreateHttpClient() =>
        new(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };

    /// <summary>Asks the server for anything newer than the local copy of one mode's data.</summary>
    public async Task<RefreshReport> RefreshAsync(GameMode mode, CancellationToken cancellationToken = default)
    {
        await _refreshing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var results = new List<EndpointResult>();
            var unreachable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var endpoint in Endpoints.All(_options))
            {
                var url = endpoint.Url(mode, _options);
                if (unreachable.Contains(url.Host))
                {
                    results.Add(new(endpoint.Name, EndpointStatus.Unavailable, $"{url.Host} could not be reached"));
                    continue;
                }

                var path = PathOf(mode.ApiName(), endpoint.Name, endpoint.Shared);
                var (result, connectionFailed) = await RefreshEndpointAsync(endpoint, path, url, cancellationToken)
                    .ConfigureAwait(false);
                results.Add(result);
                if (connectionFailed)
                {
                    unreachable.Add(url.Host);
                }
            }

            var report = new RefreshReport(mode, DateTimeOffset.UtcNow, results);
            if (results.Any(result => result.Status is EndpointStatus.Updated or EndpointStatus.NotModified))
            {
                PayloadStore.Write(CheckedPath(mode), new RefreshState { CheckedAt = report.CheckedAt });
            }

            return report;
        }
        finally
        {
            _refreshing.Release();
        }
    }

    /// <summary>When the server last answered for this mode, or null if it never has.</summary>
    public DateTimeOffset? LastChecked(GameMode mode)
    {
        try
        {
            var path = CheckedPath(mode);
            return File.Exists(path)
                ? JsonSerializer.Deserialize<RefreshState>(File.ReadAllText(path), PayloadStore.Json)?.CheckedAt
                : null;
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Builds the catalogs from the local copies, without any request. Null until a first download. Quests of
    /// <paramref name="borrow"/> that the mode's list lacks are taken from another mode's copy, where there is one.
    /// </summary>
    public TarkovData? TryLoad(GameMode mode, IReadOnlyCollection<string>? borrow = null)
    {
        var tasks = Read<TasksData>(mode, Endpoints.Tasks);
        var tasksEn = Read<Dictionary<string, string>>(mode, Endpoints.TasksEn);
        var maps = Read<MapsData>(mode, Endpoints.Maps);
        var mapsEn = Read<Dictionary<string, string>>(mode, Endpoints.MapsEn);
        var mapConfig = Read<List<MapConfigGroup>>(mode, Endpoints.MapConfig, shared: true);
        if (tasks?.Data is null || tasksEn?.Data is null || maps?.Data is null || mapsEn?.Data is null || mapConfig?.Data is null)
        {
            return null;
        }

        var items = Read<ItemsData>(mode, Endpoints.Items);
        var itemsEn = Read<Dictionary<string, string>>(mode, Endpoints.ItemsEn);
        var traders = Read<Dictionary<string, TraderDto>>(mode, Endpoints.Traders);
        var tradersEn = Read<Dictionary<string, string>>(mode, Endpoints.TradersEn);
        var hideout = Read<Dictionary<string, HideoutDto>>(mode, Endpoints.Hideout);
        var hideoutEn = Read<Dictionary<string, string>>(mode, Endpoints.HideoutEn);

        // "Updated" is the newest date the server gave for the content, not when it was downloaded.
        var updated = new[]
            {
                tasks.LastModified, maps.LastModified, items?.LastModified, traders?.LastModified, hideout?.LastModified,
            }
            .Select(ParseHttpDate)
            .Where(date => date is not null)
            .DefaultIfEmpty(tasks.FetchedAt)
            .Max();

        var quests = Borrow(mode, tasks.Data, tasksEn.Data, borrow ?? []);
        return TarkovData.Build(
            mode,
            updated,
            new RawData(
                quests.Tasks, quests.Words, maps.Data, mapsEn.Data, mapConfig.Data,
                items?.Data, itemsEn?.Data, traders?.Data, tradersEn?.Data, hideout?.Data, hideoutEn?.Data)
            {
                Borrowed = quests.From,
            },
            _options.AddedQuests);
    }

    private static DateTimeOffset? ParseHttpDate(string? value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)
            ? date
            : null;

    private StoredPayload<T>? Read<T>(GameMode mode, string endpoint, bool shared = false) =>
        PayloadStore.TryReadPayload<T>(PathOf(mode.ApiName(), endpoint, shared));

    private StoredPayload<T>? Read<T>(string source, string endpoint) =>
        PayloadStore.TryReadPayload<T>(PathOf(source, endpoint, shared: false));

    // a source is a game mode's name as the server has it: also one the app has no mode for
    private string PathOf(string source, string endpoint, bool shared) =>
        Path.Combine(_cacheDirectory, shared ? "shared" : source, endpoint + ".json");

    private string CheckedPath(GameMode mode) => Path.Combine(_cacheDirectory, mode.ApiName(), "checked.json");

    private async Task<(EndpointResult Result, bool ConnectionFailed)> RefreshEndpointAsync(
        Endpoint endpoint, string path, Uri url, CancellationToken cancellationToken)
    {
        var stored = PayloadStore.TryReadHeader(path);

        // A copy in an older trimmed form cannot answer a 304, so it is fetched again without validators.
        var current = stored is { FormatVersion: PayloadStore.FormatVersion };

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.RequestTimeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("User-Agent", _options.UserAgent);
            if (current && stored!.ETag is not null)
            {
                request.Headers.TryAddWithoutValidation("If-None-Match", stored.ETag);
            }

            if (current && stored!.LastModified is not null)
            {
                request.Headers.TryAddWithoutValidation("If-Modified-Since", stored.LastModified);
            }

            using var response = await _http
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.NotModified)
            {
                return (current
                    ? new(endpoint.Name, EndpointStatus.NotModified)
                    : new(endpoint.Name, EndpointStatus.Unavailable, "not modified, but there is no usable local copy"), false);
            }

            if (!response.IsSuccessStatusCode)
            {
                return (new(endpoint.Name, EndpointStatus.Unavailable, $"HTTP {(int)response.StatusCode}"), false);
            }

            var final = response.RequestMessage?.RequestUri ?? url;
            if (final.Scheme != url.Scheme || !string.Equals(final.Host, url.Host, StringComparison.OrdinalIgnoreCase))
            {
                return (new(endpoint.Name, EndpointStatus.Rejected, $"redirected to {final.Host}"), false);
            }

            var body = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            await using (body.ConfigureAwait(false))
            {
                var (data, count) = await endpoint.ParseAsync(body, timeout.Token).ConfigureAwait(false);
                if (data is null)
                {
                    return (new(endpoint.Name, EndpointStatus.Rejected, "the payload has no data"), false);
                }

                if (count < endpoint.Minimum)
                {
                    return (new(endpoint.Name, EndpointStatus.Rejected,
                        $"only {count} entries, expected at least {endpoint.Minimum}"), false);
                }

                if (current && count * 2 < stored!.Count)
                {
                    return (new(endpoint.Name, EndpointStatus.Rejected,
                        $"only {count} entries, the last copy had {stored.Count}"), false);
                }

                endpoint.Store(
                    path,
                    data,
                    count,
                    url.ToString(),
                    response.Headers.ETag?.ToString(),
                    response.Content.Headers.LastModified?.ToString("R"),
                    DateTimeOffset.UtcNow);
                return (new(endpoint.Name, EndpointStatus.Updated), false);
            }
        }
        catch (JsonException error)
        {
            return (new(endpoint.Name, EndpointStatus.Rejected, "not valid JSON: " + error.Message), false);
        }
        catch (HttpRequestException error)
        {
            return (new(endpoint.Name, EndpointStatus.Unavailable, error.Message), error.StatusCode is null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (new(endpoint.Name, EndpointStatus.Unavailable, "the request timed out"), true);
        }
        catch (IOException error)
        {
            return (new(endpoint.Name, EndpointStatus.Unavailable, error.Message), false);
        }
    }

    private sealed class RefreshState
    {
        public DateTimeOffset CheckedAt { get; set; }
    }
}
