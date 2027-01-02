using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace TarkovApp.Data.Tests;

internal static class Fixtures
{
    public static string Path(string name) => System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    public static string Text(string name) => File.ReadAllText(Path(name));

    public static PayloadFiles Files => new(
        Path("tasks.json"), Path("tasks_en.json"), Path("maps.json"), Path("maps_en.json"), Path("mapcfg.json"),
        Path("items.json"), Path("items_en.json"), Path("traders.json"), Path("traders_en.json"),
        Path("hideout.json"), Path("hideout_en.json"));

    public static TarkovData Load() => TarkovData.LoadFilesAsync(GameMode.Pve, Files).GetAwaiter().GetResult();
}

/// <summary>A folder under the test output (never the system temp folder), removed when disposed.</summary>
internal sealed class TestFolder : IDisposable
{
    public TestFolder()
    {
        Path = System.IO.Path.Combine(AppContext.BaseDirectory, "work", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

/// <summary>Stands in for the servers: one body and ETag per address, with 304s and failures on demand.</summary>
internal sealed class FakeServer : HttpMessageHandler
{
    private readonly Dictionary<string, (string Body, string ETag, DateTimeOffset Modified)> _files = new(StringComparer.Ordinal);

    public List<(string Url, string? IfNoneMatch, string? IfModifiedSince, string? UserAgent)> Requests { get; } = [];

    public bool Offline { get; set; }

    public HttpStatusCode? Fail { get; set; }

    public string? RedirectHost { get; set; }

    public void Serve(string url, string body, string etag) =>
        _files[url] = (body, etag, new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.Zero));

    public static FakeServer WithFixtures(GameMode mode = GameMode.Pve)
    {
        var server = new FakeServer();
        foreach (var name in new[] { "tasks", "tasks_en", "maps", "maps_en", "items", "items_en", "traders", "traders_en", "hideout", "hideout_en" })
        {
            server.Serve($"https://json.tarkov.dev/{mode.ApiName()}/{name}", Fixtures.Text(name + ".json"), $"W/\"{name}-1\"");
        }

        server.Serve(
            "https://raw.githubusercontent.com/the-hideout/tarkov-dev/main/src/data/maps.json",
            Fixtures.Text("mapcfg.json"),
            "W/\"mapcfg-1\"");
        return server;
    }

    public TarkovDataClient Client(string folder, TarkovDataOptions? options = null) =>
        new(folder, new HttpClient(this), options ?? Options);

    /// <summary>The fixtures are far smaller than real payloads, and hold none of the added quests.</summary>
    public static TarkovDataOptions Options => new()
    {
        AddedQuests = false,
        MinimumCounts = new[] { "tasks", "tasks_en", "maps", "maps_en", "items", "items_en", "traders", "traders_en", "hideout", "hideout_en", "mapcfg" }
            .ToDictionary(name => name, _ => 1),
    };

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!.ToString();
        Requests.Add((
            url,
            request.Headers.TryGetValues("If-None-Match", out var etags) ? string.Join(",", etags) : null,
            request.Headers.TryGetValues("If-Modified-Since", out var dates) ? string.Join(",", dates) : null,
            request.Headers.TryGetValues("User-Agent", out var agents) ? string.Join(" ", agents) : null));
        if (Offline)
        {
            throw new HttpRequestException("no network");
        }

        if (Fail is { } status)
        {
            return Task.FromResult(new HttpResponseMessage(status) { RequestMessage = request });
        }

        if (!_files.TryGetValue(url, out var file))
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request });
        }

        var known = request.Headers.TryGetValues("If-None-Match", out var sent) && string.Join(",", sent) == file.ETag;
        var response = new HttpResponseMessage(known ? HttpStatusCode.NotModified : HttpStatusCode.OK)
        {
            RequestMessage = RedirectHost is null
                ? request
                : new HttpRequestMessage(HttpMethod.Get, new UriBuilder(request.RequestUri) { Host = RedirectHost }.Uri),
        };
        if (!known)
        {
            response.Content = new StringContent(file.Body, Encoding.UTF8);
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            response.Content.Headers.LastModified = file.Modified;
            response.Headers.ETag = EntityTagHeaderValue.Parse(file.ETag);
        }

        return Task.FromResult(response);
    }
}
