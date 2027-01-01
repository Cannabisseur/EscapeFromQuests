using System.Collections.Concurrent;
using System.Text.Json;
using TarkovApp.Core.Tests;
using TarkovApp.Data.Tests;
using TarkovApp.TaskScreens;

namespace TarkovApp.App.Tests;

internal sealed class TestClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();
}

/// <summary>A running service over a made up game folder, data server and screenshot folder.</summary>
internal sealed class TestApp : IAsyncDisposable
{
    private readonly List<(string Name, JsonElement Data)> _events = [];
    private int _requests;
    private int _shots;

    public FakeGame Game { get; } = new();

    public TestFolder DataFolder { get; } = new();

    public TestFolder Screenshots { get; } = new();

    public FakeServer Server { get; set; } = FakeData.Server();

    public TestClock Clock { get; } = new(FakeGame.At("2026-06-01 12:30:00"));

    public List<string> Log { get; } = [];

    public CompanionApp App { get; private set; } = null!;

    /// <summary>What the stand-in reader sees in a screenshot, by file name; others are no Tasks screen.</summary>
    public ConcurrentDictionary<string, Func<TaskScreenResult>> TaskScreens { get; } = new();

    /// <summary>The screenshots the reader was given, and the quests it was given last.</summary>
    public ConcurrentQueue<string> ReadFiles { get; } = new();

    public IReadOnlyList<KnownQuest> KnownQuests { get; private set; } = [];

    /// <summary>Changes to the options of the next start.</summary>
    public Func<AppOptions, AppOptions> Configure { get; set; } = o => o;

    public AppOptions Options => Configure(new AppOptions
    {
        DataFolder = DataFolder.Path,
        FindGameFolder = () => Game.Folder,
        DefaultScreenshotFolder = Screenshots.Path,
        TimeZone = FakeGame.Zone,
        Clock = Clock,
        Http = new HttpClient(Server, disposeHandler: false),
        DataOptions = FakeServer.Options,
        // tests read by asking; the timers must not get in the way
        LogPollInterval = TimeSpan.FromHours(1),
        ScreenshotPollInterval = TimeSpan.FromHours(1),
        ReadTaskScreen = (path, known, _) =>
        {
            KnownQuests = known;
            var name = Path.GetFileName(path);
            ReadFiles.Enqueue(name);
            return Task.FromResult(TaskScreens.TryGetValue(name, out var result)
                ? result()
                : new TaskScreenResult(false, [], [], "not a Tasks screen"));
        },
        TaskScreenRetries = [],
        DataWaitTimeout = TimeSpan.FromSeconds(10),
        Log = line =>
        {
            lock (Log)
            {
                Log.Add(line);
            }
        },
    });

    public static async Task<TestApp> StartAsync(Action<FakeGame>? logs = null, Func<AppOptions, AppOptions>? configure = null)
    {
        var app = new TestApp();
        logs?.Invoke(app.Game);
        app.Configure = configure ?? app.Configure;
        await app.RestartAsync();
        return app;
    }

    /// <summary>Closes the service, if one runs, and starts another on the same folders.</summary>
    public async Task RestartAsync()
    {
        if (App is not null)
        {
            await App.DisposeAsync();
        }

        lock (_events)
        {
            _events.Clear();
        }

        App = new CompanionApp(Options);
        App.EventRaised += json =>
        {
            using var message = JsonDocument.Parse(json);
            lock (_events)
            {
                _events.Add((message.RootElement.GetProperty("event").GetString()!, message.RootElement.GetProperty("data").Clone()));
            }
        };
        App.Start();
        await App.SyncAsync();
        // the data arrives on its own; tests that care about its absence configure the server
        if (!Server.Offline)
        {
            await CallAsync("maps.list");
        }
    }

    public async Task<JsonElement> ReplyAsync(string method, object? parameters = null)
    {
        var request = JsonSerializer.Serialize(new { id = ++_requests, method, @params = parameters ?? new { } });
        var reply = await App.HandleAsync(request);
        using var document = JsonDocument.Parse(reply!);
        Assert.Equal(_requests, document.RootElement.GetProperty("id").GetInt32());
        return document.RootElement.Clone();
    }

    public async Task<JsonElement> CallAsync(string method, object? parameters = null)
    {
        var reply = await ReplyAsync(method, parameters);
        Assert.False(reply.TryGetProperty("error", out var error), $"{method}: {error}");
        return reply.GetProperty("result");
    }

    public async Task<string> ErrorAsync(string method, object? parameters = null)
    {
        var reply = await ReplyAsync(method, parameters);
        return reply.GetProperty("error").GetProperty("message").GetString()!;
    }

    public async Task<JsonElement> QuestAsync(string id) =>
        (await CallAsync("quests.list")).EnumerateArray().Single(q => q.Text("id") == id);

    /// <summary>The data of the events of one name, oldest first.</summary>
    public List<JsonElement> Events(string name)
    {
        lock (_events)
        {
            return [.. _events.Where(e => e.Name == name).Select(e => e.Data)];
        }
    }

    public void ClearEvents()
    {
        lock (_events)
        {
            _events.Clear();
        }
    }

    /// <summary>Waits for an event that is raised on another thread.</summary>
    public async Task<JsonElement> EventAsync(string name, Func<JsonElement, bool>? where = null)
    {
        for (var i = 0; i < 500; i++)
        {
            var found = Events(name).Where(e => where?.Invoke(e) != false).ToList();
            if (found.Count > 0)
            {
                return found[^1];
            }

            await Task.Delay(20);
        }

        throw new Xunit.Sdk.XunitException($"No {name} event arrived.");
    }

    /// <summary>A screenshot file with a position in its name, written at the given local time.</summary>
    public void Screenshot(string at, double x = 100.5, double z = -200.25, string? folder = null)
    {
        var time = FakeGame.At(at);
        var name = string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{time:yyyy-MM-dd'['HH-mm']'}_{x}, 1.5, {z}_0.0, 0.7, 0.0, 0.7_10.0 ({Guid.NewGuid().GetHashCode() & 0xffff}).png");
        var path = Path.Combine(folder ?? Screenshots.Path, name);
        File.WriteAllBytes(path, []);
        File.SetLastWriteTimeUtc(path, time.UtcDateTime);
    }

    /// <summary>A screenshot without a position, written at the given local time; returns its name.</summary>
    public string TaskShot(string at, Func<TaskScreenResult>? result = null)
    {
        var time = FakeGame.At(at);
        var name = string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{time:yyyy-MM-dd'['HH-mm']'} ({Interlocked.Increment(ref _shots)}).png");
        if (result is not null)
        {
            TaskScreens[name] = result;
        }

        var path = Path.Combine(Screenshots.Path, name);
        File.WriteAllBytes(path, []);
        File.SetLastWriteTimeUtc(path, time.UtcDateTime);
        return name;
    }

    public async ValueTask DisposeAsync()
    {
        if (App is not null)
        {
            await App.DisposeAsync();
        }

        Game.Dispose();
        DataFolder.Dispose();
        Screenshots.Dispose();
        Server.Dispose();
    }
}

internal static class JsonExtensions
{
    public static string? Text(this JsonElement element, string name) => element.GetProperty(name).GetString();

    public static int Number(this JsonElement element, string name) => element.GetProperty(name).GetInt32();

    public static bool Flag(this JsonElement element, string name) => element.GetProperty(name).GetBoolean();

    public static bool IsNull(this JsonElement element, string name) => element.GetProperty(name).ValueKind == JsonValueKind.Null;

    public static List<JsonElement> List(this JsonElement element, string name) => [.. element.GetProperty(name).EnumerateArray()];

    public static List<string> Texts(this JsonElement element, string name) =>
        [.. element.GetProperty(name).EnumerateArray().Select(e => e.GetString()!)];
}
