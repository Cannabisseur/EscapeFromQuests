using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TarkovApp.Data.Tests;

public sealed class ClientTests : IDisposable
{
    private readonly TestFolder _folder = new();
    private readonly FakeServer _server = FakeServer.WithFixtures();

    public void Dispose() => _folder.Dispose();

    private static string Url(string endpoint) => "https://json.tarkov.dev/pve/" + endpoint;

    private string Stored(string endpoint) => Path.Combine(_folder.Path, "pve", endpoint + ".json");

    [Fact]
    public async Task First_refresh_downloads_every_endpoint_and_loads()
    {
        var client = _server.Client(_folder.Path);
        Assert.Null(client.TryLoad(GameMode.Pve));

        var report = await client.RefreshAsync(GameMode.Pve);

        Assert.Equal(11, report.Endpoints.Count);
        Assert.All(report.Endpoints, endpoint => Assert.Equal(EndpointStatus.Updated, endpoint.Status));
        Assert.True(report.Complete);
        Assert.Empty(report.Warnings);
        Assert.NotNull(client.LastChecked(GameMode.Pve));
        Assert.All(_server.Requests, request => Assert.Equal("TarkovApp-Data/0.1", request.UserAgent));
        Assert.All(_server.Requests, request => Assert.Null(request.IfNoneMatch));

        var data = client.TryLoad(GameMode.Pve)!;
        Assert.Equal(3, data.Quests.All.Count);
        Assert.Equal("Dorm key", data.Items.Find("i-key")!.Name);
        Assert.Equal(new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.Zero), data.Updated);
        Assert.Null(client.TryLoad(GameMode.Regular));
    }

    [Fact]
    public async Task Second_refresh_sends_the_validators_and_keeps_the_copy_on_304()
    {
        var client = _server.Client(_folder.Path);
        await client.RefreshAsync(GameMode.Pve);
        var before = File.ReadAllText(Stored("tasks"));
        _server.Requests.Clear();

        var report = await client.RefreshAsync(GameMode.Pve);

        Assert.All(report.Endpoints, endpoint => Assert.Equal(EndpointStatus.NotModified, endpoint.Status));
        Assert.False(report.Changed);
        var tasks = _server.Requests.Single(request => request.Url == Url("tasks"));
        Assert.Equal("W/\"tasks-1\"", tasks.IfNoneMatch);
        Assert.Equal("Thu, 31 Dec 2026 10:00:00 GMT", tasks.IfModifiedSince);
        Assert.Equal(before, File.ReadAllText(Stored("tasks")));
    }

    [Theory]
    [InlineData("{ \"data\": { \"tasks\": ")] // cut off
    [InlineData("<html>Just a moment...</html>")]
    [InlineData("{ \"errors\": [] }")]
    [InlineData("{ \"data\": { \"tasks\": {} } }")]
    [InlineData("{ \"data\": { \"tasks\": { \"a\": { \"id\": \"a\" } } } }")] // entries without the fields a quest needs
    public async Task A_broken_payload_never_replaces_the_good_copy(string body)
    {
        var client = _server.Client(_folder.Path);
        await client.RefreshAsync(GameMode.Pve);
        var before = File.ReadAllText(Stored("tasks"));
        _server.Serve(Url("tasks"), body, "W/\"tasks-2\"");

        var report = await client.RefreshAsync(GameMode.Pve);

        Assert.Equal(EndpointStatus.Rejected, report.Endpoints.Single(e => e.Name == "tasks").Status);
        Assert.Single(report.Warnings);
        Assert.Equal(before, File.ReadAllText(Stored("tasks")));
        Assert.Equal(3, client.TryLoad(GameMode.Pve)!.Quests.All.Count);

        // The rejected version's ETag is not remembered, so it is asked for again.
        _server.Requests.Clear();
        await client.RefreshAsync(GameMode.Pve);
        Assert.Equal("W/\"tasks-1\"", _server.Requests.Single(r => r.Url == Url("tasks")).IfNoneMatch);
    }

    [Fact]
    public async Task A_payload_with_less_than_half_the_entries_is_rejected()
    {
        var client = _server.Client(_folder.Path);
        await client.RefreshAsync(GameMode.Pve);
        var one = JsonNode.Parse(Fixtures.Text("tasks.json"))!;
        var tasks = (JsonObject)one["data"]!["tasks"]!;
        tasks.Remove("q2");
        tasks.Remove("q3");
        _server.Serve(Url("tasks"), one.ToJsonString(), "W/\"tasks-2\"");

        var report = await client.RefreshAsync(GameMode.Pve);

        Assert.Equal(EndpointStatus.Rejected, report.Endpoints.Single(e => e.Name == "tasks").Status);
        Assert.Equal(3, client.TryLoad(GameMode.Pve)!.Quests.All.Count);
    }

    [Fact]
    public async Task The_built_in_minimum_counts_apply_without_overrides()
    {
        var client = _server.Client(_folder.Path, new TarkovDataOptions());

        var report = await client.RefreshAsync(GameMode.Pve);

        Assert.All(report.Endpoints, endpoint => Assert.Equal(EndpointStatus.Rejected, endpoint.Status));
        Assert.Null(client.TryLoad(GameMode.Pve));
    }

    [Fact]
    public async Task Offline_keeps_working_from_the_local_copy()
    {
        var client = _server.Client(_folder.Path);
        await client.RefreshAsync(GameMode.Pve);
        var checkedAt = client.LastChecked(GameMode.Pve);
        _server.Offline = true;
        _server.Requests.Clear();

        var report = await client.RefreshAsync(GameMode.Pve);

        Assert.All(report.Endpoints, endpoint => Assert.Equal(EndpointStatus.Unavailable, endpoint.Status));
        Assert.Equal(2, _server.Requests.Count); // one attempt per host, not one per file
        Assert.Equal(checkedAt, client.LastChecked(GameMode.Pve));
        Assert.Equal(3, _server.Client(_folder.Path).TryLoad(GameMode.Pve)!.Quests.All.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task A_server_error_keeps_the_copy(HttpStatusCode status)
    {
        var client = _server.Client(_folder.Path);
        await client.RefreshAsync(GameMode.Pve);
        _server.Fail = status;

        var report = await client.RefreshAsync(GameMode.Pve);

        Assert.All(report.Endpoints, endpoint => Assert.Equal(EndpointStatus.Unavailable, endpoint.Status));
        Assert.NotNull(client.TryLoad(GameMode.Pve));
    }

    [Fact]
    public async Task A_redirect_to_another_host_is_refused()
    {
        var client = _server.Client(_folder.Path);
        _server.RedirectHost = "mirror.example";

        var report = await client.RefreshAsync(GameMode.Pve);

        Assert.All(report.Endpoints, endpoint => Assert.Equal(EndpointStatus.Rejected, endpoint.Status));
        Assert.Null(client.TryLoad(GameMode.Pve));
    }

    [Fact]
    public async Task A_copy_from_an_older_format_is_fetched_again_without_validators()
    {
        var client = _server.Client(_folder.Path);
        await client.RefreshAsync(GameMode.Pve);
        var stored = JsonNode.Parse(File.ReadAllText(Stored("tasks")))!;
        stored["formatVersion"] = 0;
        File.WriteAllText(Stored("tasks"), stored.ToJsonString());
        _server.Requests.Clear();

        var report = await client.RefreshAsync(GameMode.Pve);

        Assert.Null(_server.Requests.Single(r => r.Url == Url("tasks")).IfNoneMatch);
        Assert.Equal(EndpointStatus.Updated, report.Endpoints.Single(e => e.Name == "tasks").Status);
    }

    [Fact]
    public async Task A_map_config_stored_without_place_names_is_fetched_again_by_itself()
    {
        var client = _server.Client(_folder.Path);
        await client.RefreshAsync(GameMode.Pve);
        var path = Path.Combine(_folder.Path, "shared", "mapcfg.json");
        var stored = JsonNode.Parse(File.ReadAllText(path))!;
        stored["formatVersion"] = 1; // what the previous version wrote
        foreach (var group in stored["data"]!.AsArray())
        {
            group!["maps"]![0]!.AsObject().Remove("labels");
        }

        File.WriteAllText(path, stored.ToJsonString());
        _server.Requests.Clear();

        Assert.Empty(client.TryLoad(GameMode.Pve)!.Maps.Find("customs")!.Labels); // still usable without a network
        await client.RefreshAsync(GameMode.Pve);

        var request = _server.Requests.Single(r => r.Url.EndsWith("/data/maps.json", StringComparison.Ordinal));
        Assert.Null(request.IfNoneMatch);
        Assert.Null(request.IfModifiedSince);
        Assert.NotEmpty(client.TryLoad(GameMode.Pve)!.Maps.Find("customs")!.Labels);
    }

    [Fact]
    public async Task A_damaged_local_file_is_downloaded_again()
    {
        var client = _server.Client(_folder.Path);
        await client.RefreshAsync(GameMode.Pve);
        File.WriteAllText(Stored("maps"), "{ half a file");
        Assert.Null(client.TryLoad(GameMode.Pve));

        var report = await client.RefreshAsync(GameMode.Pve);

        Assert.Equal(EndpointStatus.Updated, report.Endpoints.Single(e => e.Name == "maps").Status);
        Assert.NotNull(client.TryLoad(GameMode.Pve));
    }

    [Fact]
    public async Task The_local_copy_holds_only_the_fields_that_are_used()
    {
        var client = _server.Client(_folder.Path);
        await client.RefreshAsync(GameMode.Pve);

        Assert.DoesNotContain("Description", File.ReadAllText(Stored("items_en")), StringComparison.Ordinal);
        var mapConfig = File.ReadAllText(Path.Combine(_folder.Path, "shared", "mapcfg.json"));
        Assert.DoesNotContain("openworld", mapConfig, StringComparison.Ordinal);
        Assert.DoesNotContain("customs-2d", mapConfig, StringComparison.Ordinal);
        using var tasks = JsonDocument.Parse(File.ReadAllText(Stored("tasks")));
        Assert.Equal(Download.PayloadStore.FormatVersion, tasks.RootElement.GetProperty("formatVersion").GetInt32());
        Assert.Equal(3, tasks.RootElement.GetProperty("count").GetInt32());
        Assert.Equal("W/\"tasks-1\"", tasks.RootElement.GetProperty("eTag").GetString());
        Assert.Empty(Directory.GetFiles(_folder.Path, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Cancelling_stops_the_refresh()
    {
        var client = _server.Client(_folder.Path);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.RefreshAsync(GameMode.Pve, cancelled.Token));
    }
}
