using System.Globalization;
using System.Text;
using System.Text.Json;
using TarkovApp.Core;

namespace TarkovApp.Core.Tests;

/// <summary>Invented ids and names: nothing here comes from a real log.</summary>
internal static class Ids
{
    public const string Account = "1000001";
    public const string OtherAccount = "2000002";
    public const string Pmc = "c0c0c0c0c0c0c0c0c0c0c0c1";
    public const string Scav = "c0c0c0c0c0c0c0c0c0c0c0c2";
    public const string PvpPmc = "d0d0d0d0d0d0d0d0d0d0d0d1";
    public const string OtherPmc = "e0e0e0e0e0e0e0e0e0e0e0e1";
    public const string Trader = "7aade47aade47aade47aade4";
    public const string QuestA = "aaaaaaaaaaaaaaaaaaaaaaa1";
    public const string QuestB = "aaaaaaaaaaaaaaaaaaaaaaa2";
    public const string QuestC = "aaaaaaaaaaaaaaaaaaaaaaa3";
    public const string Daily = "bbbbbbbbbbbbbbbbbbbbbbb1";
    public const string Objective = "ffffffffffffffffffffff01";
    public const string Nickname = "InventedSquadMate";
    public const string Token = "invented-session-token-000";
    public const string Address = "203.0.113.77";
}

/// <summary>A game folder with made up logs in the game's formats.</summary>
internal sealed class FakeGame : IDisposable
{
    private int _messages;

    public FakeGame()
    {
        Folder = Path.Combine(AppContext.BaseDirectory, "fixtures", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(Folder, "Logs"));
    }

    public static TimeZoneInfo Zone { get; } =
        TimeZoneInfo.CreateCustomTimeZone("Test", TimeSpan.FromHours(2), "Test", "Test");

    public string Folder { get; }

    public static LogReader Reader() => new(new LogReaderOptions { TimeZone = Zone });

    public static DateTimeOffset At(string local) =>
        new(DateTime.ParseExact(local, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), Zone.BaseUtcOffset);

    public IReadOnlyList<GameEvent> Read() => Reader().ReadAll(Folder);

    public FakeSession Session(string start, string version = "1.4.0.0.1") => new(this, At(start), version);

    public string NextId() => (++_messages).ToString("x24", CultureInfo.InvariantCulture);

    public void Dispose()
    {
        if (Directory.Exists(Folder))
        {
            Directory.Delete(Folder, true);
        }
    }
}

/// <summary>One log session folder. Every method appends one record; times are local "HH:mm:ss".</summary>
internal sealed class FakeSession
{
    private readonly FakeGame _game;
    private readonly DateTimeOffset _start;
    private readonly string _version;
    private readonly string _prefix;
    private readonly bool _old;

    public FakeSession(FakeGame game, DateTimeOffset start, string version)
    {
        _game = game;
        _start = start;
        _version = version;
        _old = version.StartsWith("0.", StringComparison.Ordinal);
        var stamp = start.ToString("yyyy.MM.dd_H-mm-ss", CultureInfo.InvariantCulture);
        Name = $"log_{stamp}_{version}";
        _prefix = $"{stamp}_{version} ";
        Folder = Path.Combine(game.Folder, "Logs", Name);
        Directory.CreateDirectory(Folder);
    }

    public string Name { get; }

    public string Folder { get; }

    public string FilePath(string type) => Path.Combine(Folder, _prefix + type + (_old ? ".log" : "_000.log"));

    public void Raw(string type, string text) => File.AppendAllText(FilePath(type), text, new UTF8Encoding(false));

    public void Line(string type, string logger, string time, string message, string level = "Info")
    {
        var at = Time(time).ToString(_old ? "yyyy-MM-dd HH:mm:ss.fff zzz" : "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
        Raw(type, $"{at}|{_version}|{level}|{logger}|{message}\r\n");
    }

    public void App(string time, string message) => Line("application", "application", time, message);

    public void Mode(string time, string mode) => App(time, "Session mode: " + mode);

    public void Select(string time, string account = Ids.Account, string profile = Ids.Pmc) =>
        App(time, $"{(_old ? "SelectProfile" : "PrepareSelectedProfileLocally")} ProfileId:{profile} AccountId:{account}");

    public void Request(string time, string path) =>
        Line("backend", "backend", time, $"---> Request HTTPS, id [7]: URL: https://example.invalid{path}. ");

    public void Create(string time)
    {
        Request(time, "/client/game/profile/create");
        Line("backend", "backend", time, "<--- Response HTTPS, id [7]: URL: https://example.invalid/client/game/profile/create, x");
    }

    public void Push(string time, string name, object body)
    {
        Line(_old ? "notifications" : "push-notifications", "push-notifications", time, "Got notification | " + name);
        var json = JsonSerializer.Serialize(body, new JsonSerializerOptions { WriteIndented = true });
        Raw(_old ? "notifications" : "push-notifications", json.ReplaceLineEndings("\r\n") + "\r\n");
    }

    public void BackendNotification(string time, string name, object body) => Line(
        "backend",
        "backend",
        time,
        $"WebSocketSharp - message received: NOTIFICATION {_game.NextId()} {name} [{JsonSerializer.Serialize(body)}]");

    public object Chat(
        string time, string questId, int type, string? id = null, bool repeatable = false, string? template = null)
    {
        var suffix = type switch { 10 => "description", 11 => "failMessageText", _ => "successMessageText" };
        return new
        {
            type = "new_message",
            eventId = _game.NextId(),
            dialogId = Ids.Trader,
            message = new
            {
                _id = id ?? _game.NextId(),
                uid = Ids.Trader,
                type,
                dt = Time(time).ToUnixTimeSeconds(),
                text = "text with { braces } and \"quotes\" [ " + Ids.Nickname,
                templateId = template ?? (repeatable ? $"{questId} {suffix} {Ids.Trader} 0" : $"{questId} {suffix}"),
            },
        };
    }

    public void Quest(string time, string questId, int type, bool repeatable = false) =>
        Push(time, "ChatMessageReceived", Chat(time, questId, type, repeatable: repeatable));

    public void Started(string time, string questId) => Quest(time, questId, 10);

    public void Failed(string time, string questId) => Quest(time, questId, 11);

    public void Finished(string time, string questId) => Quest(time, questId, 12);

    public object Server(string type, string location, string shortId, string profile) => new
    {
        type,
        eventId = _game.NextId(),
        profileid = profile,
        profileToken = Ids.Token,
        status = type == "userMatchOver" ? "Free" : "Busy",
        ip = Ids.Address,
        port = 17000,
        sid = "invented-server-sid",
        location,
        raidMode = "Online",
        shortId,
    };

    public void Confirmed(string time, string map, string shortId, string profile = Ids.Pmc) =>
        Push(time, "UserConfirmed", Server("userConfirmed", map, shortId, profile));

    public void MatchOver(string time, string map, string shortId, string profile = Ids.Pmc) =>
        Push(time, "UserMatchOver", Server("userMatchOver", map, shortId, profile));

    public void Preset(string time, string rcid) =>
        App(time, $"scene preset path:maps/{rcid.ToLowerInvariant()}_preset.bundle rcid:{rcid}.ScenesPreset.asset");

    public void NetworkCreate(string time, string map, string shortId, string profile = Ids.Pmc) => App(
        time,
        $"TRACE-NetworkGameCreate profileStatus: 'Profileid: {profile}, Status: Busy, RaidMode: Online, "
        + $"Ip: {Ids.Address}, Port: 17000, Location: {map}, Sid: invented-server-sid, GameMode: deathmatch, shortId: {shortId}'");

    public void GameStarted(string time) => App(time, "GameStarted:100.5(10.0) real:120.1(12.0) diff:19.6");

    public void Transit(string time, int count, string profile = Ids.Pmc) =>
        App(time, $"[Transit] `{profile}` Count:{count}, EventPlayer:False");

    public void Disconnected(string time) => Line(
        "network-connection",
        "network-connection",
        time,
        $"Enter to the 'Disconnected' state (address: {Ids.Address}:17000, reason: 0)");

    /// <summary>A full online raid: queue, load, server, start.</summary>
    public void Enter(string queued, string started, string map, string shortId, string profile = Ids.Pmc)
    {
        App(queued, "Matching with group id: ");
        Preset(queued, map);
        App(started, "LocationLoaded:17.4 real:27.2 diff:9.8");
        Confirmed(started, map, shortId, profile);
        NetworkCreate(started, map, shortId, profile);
        GameStarted(started);
    }

    private DateTimeOffset Time(string time)
    {
        var clock = TimeSpan.ParseExact(time, @"hh\:mm\:ss", CultureInfo.InvariantCulture);
        return new DateTimeOffset(_start.Date + clock, _start.Offset);
    }
}
