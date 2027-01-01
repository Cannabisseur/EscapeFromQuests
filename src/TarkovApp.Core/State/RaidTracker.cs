using System.Text.Json.Serialization;

namespace TarkovApp.Core;

[JsonConverter(typeof(JsonStringEnumConverter<RaidSide>))]
public enum RaidSide
{
    [JsonStringEnumMemberName("pmc")]
    Pmc,

    [JsonStringEnumMemberName("scav")]
    Scav,
}

[JsonConverter(typeof(JsonStringEnumConverter<RaidEndReason>))]
public enum RaidEndReason
{
    MatchOver,
    Disconnected,
    ReturnedToMenu,
    LocalEnd,
    NextRaid,
    SessionEnded,
    TimedOut,
}

/// <summary>The raid in progress, shaped like the contract's Raid.</summary>
/// <param name="Map">The game's internal map name ("bigmap"), null if the logs have not named it.</param>
/// <param name="Side">Null when the logs do not tell (raids run on this PC).</param>
public sealed record Raid(string? Map, RaidSide? Side, DateTimeOffset StartedAt, bool Online);

/// <summary>One raid, or a server assignment that never started (<paramref name="StartedAt"/> null).</summary>
/// <param name="ByTransit">The raid was entered by a transit from another map.</param>
/// <param name="EndedAt">With <see cref="RaidEndReason.SessionEnded"/> and <see cref="RaidEndReason.TimedOut"/>
/// the latest moment it can have ended: the logs do not say when it did.</param>
public sealed record RaidRecord(
    string Session,
    string? Mode,
    string? Map,
    RaidSide? Side,
    bool Online,
    bool ByTransit,
    DateTimeOffset? StartedAt,
    DateTimeOffset? EndedAt,
    RaidEndReason? EndReason);

/// <summary>A screenshot position during a raid, shaped like the contract's Position.</summary>
public sealed record PlayerPosition(string? Map, double X, double Y, double Z, double Yaw, DateTimeOffset TakenAt);

/// <param name="Raids">Oldest first.</param>
/// <param name="Current">The raid in progress, or null.</param>
public sealed record RaidHistory(IReadOnlyList<RaidRecord> Raids, Raid? Current)
{
    /// <summary>
    /// Null unless the screenshot was written while a raid ran: menu screenshots carry positions too.
    /// Read the logs first (<see cref="LogWatcher.Poll"/>), then build this, then place.
    /// </summary>
    public PlayerPosition? Place(Screenshot screenshot)
    {
        var raid = Raids.LastOrDefault(r => r.StartedAt <= screenshot.WrittenAt
            && (r.EndedAt is null || screenshot.WrittenAt <= r.EndedAt));
        if (raid is null)
        {
            return null;
        }

        var position = screenshot.Position;
        return new PlayerPosition(raid.Map, position.X, position.Y, position.Z, position.Yaw, screenshot.WrittenAt);
    }
}

public static class RaidTracker
{
    /// <summary>Longer than any raid timer: a raid with no end signal is over by then.</summary>
    public static readonly TimeSpan DefaultMaxDuration = TimeSpan.FromMinutes(75);

    /// <summary>Builds the raids of one account (by default "me") from the log events.</summary>
    /// <param name="now">Decides whether a raid without an end signal is still running.</param>
    public static RaidHistory Build(
        IEnumerable<GameEvent> events,
        DateTimeOffset now,
        string? account = null,
        TimeSpan? maxDuration = null)
    {
        var placed = Timeline.Place(events);
        account ??= Timeline.LatestAccount(placed);
        var limit = maxDuration ?? DefaultMaxDuration;

        var sessions = placed.GroupBy(p => p.Event.Session)
            .Select(g => (Name: g.Key, Start: LogFolders.TryParseSessionStart(g.Key, out var s) ? s : DateTime.MinValue, Events: g.ToList()))
            .OrderBy(s => s.Start)
            .ThenBy(s => s.Events[0].Event.Time)
            .ToList();

        var raids = new List<RaidRecord>();
        Raid? current = null;
        for (var i = 0; i < sessions.Count; i++)
        {
            var newest = i == sessions.Count - 1;
            var tracker = new Session(sessions[i].Name, account, raids);
            foreach (var p in sessions[i].Events)
            {
                tracker.Apply(p);
            }

            var open = tracker.Open;
            if (open is null || !open.Mine(account))
            {
                continue;
            }

            if (open.StartedAt is { } startedAt)
            {
                if (!newest)
                {
                    // the game was closed, or its log stops mid-raid: it was over by the next start at the latest
                    var next = sessions[i + 1].Events[0].Event.Time;
                    tracker.Close(next < startedAt + limit ? next : startedAt + limit, RaidEndReason.SessionEnded);
                }
                else if (now - startedAt > limit)
                {
                    tracker.Close(startedAt + limit, RaidEndReason.TimedOut);
                }
                else
                {
                    var record = open.ToRecord(sessions[i].Name, null, null);
                    raids.Add(record);
                    current = new Raid(record.Map, record.Side, startedAt, record.Online);
                }
            }
            else if (!newest)
            {
                tracker.Drop();
            }
        }

        return new RaidHistory(raids, current);
    }

    /// <summary>A raid being put together from the signals.</summary>
    private sealed class Candidate(string? mode, string? account)
    {
        public string? PresetMap { get; set; }

        public string? ServerMap { get; set; }

        public string? TransitMap { get; set; }

        public string? SelectedProfile { get; set; }

        public string? RaidProfile { get; set; }

        public string? RaidKey { get; set; }

        public bool Local { get; set; }

        public int Transits { get; set; }

        public bool Loaded { get; set; }

        public bool HasServer { get; set; }

        public DateTimeOffset? StartedAt { get; set; }

        /// <summary>Loading had begun, so a return to the menu means this attempt is over.</summary>
        public bool Loading => PresetMap is not null || Loaded || HasServer;

        public bool Mine(string? me) => me is null || account is null || account == me;

        public RaidRecord ToRecord(string session, DateTimeOffset? endedAt, RaidEndReason? reason) => new(
            session,
            mode,
            ServerMap ?? TransitMap ?? PresetMap,
            RaidProfile is null || SelectedProfile is null
                ? null
                : RaidProfile == SelectedProfile ? RaidSide.Pmc : RaidSide.Scav,
            !Local,
            Transits > 0,
            StartedAt,
            endedAt,
            reason);
    }

    /// <summary>The state machine of one log session: at most one raid is open at a time.</summary>
    private sealed class Session(string name, string? me, List<RaidRecord> raids)
    {
        private string? _lastClosedKey;

        public Candidate? Open { get; private set; }

        public void Apply(PlacedEvent placed)
        {
            switch (placed.Event)
            {
                case AccountSelected selection:
                    // every return to the menu selects the profile again
                    if (Open?.StartedAt is not null)
                    {
                        Close(selection.Time, RaidEndReason.ReturnedToMenu);
                    }
                    else if (Open is { Loading: true })
                    {
                        Drop();
                    }

                    break;
                case RaidSignal signal:
                    Signal(placed, signal);
                    break;
            }
        }

        public void Close(DateTimeOffset at, RaidEndReason reason)
        {
            if (Open is null)
            {
                return;
            }

            _lastClosedKey = Open.RaidKey;
            if (Open.Mine(me))
            {
                raids.Add(Open.ToRecord(name, at, reason));
            }

            Open = null;
        }

        /// <summary>Gives up a raid that never started. A server assignment is still recorded.</summary>
        public void Drop()
        {
            if (Open is { HasServer: true } && Open.Mine(me))
            {
                raids.Add(Open.ToRecord(name, null, null));
            }

            Open = null;
        }

        private void Signal(PlacedEvent placed, RaidSignal signal)
        {
            var running = Open?.StartedAt is not null;
            switch (signal.Signal)
            {
                case RaidSignalKind.Queued:
                    CloseRunning(signal.Time);
                    if (Open is { Loading: true })
                    {
                        Drop();
                    }

                    Ensure(placed);
                    break;

                case RaidSignalKind.MapPreset:
                    CloseRunning(signal.Time);
                    if (Open?.PresetMap is not null)
                    {
                        Drop();
                    }

                    Ensure(placed).PresetMap = signal.Map;
                    break;

                case RaidSignalKind.Loaded:
                    CloseRunning(signal.Time);
                    Ensure(placed).Loaded = true;
                    break;

                case RaidSignalKind.Confirmed:
                case RaidSignalKind.ServerAssigned:
                {
                    // while a raid runs this is the next one: a transit
                    CloseRunning(signal.Time);
                    if (Open?.RaidKey is { } key && signal.RaidKey is not null && key != signal.RaidKey)
                    {
                        Drop();
                    }

                    var raid = Ensure(placed);
                    raid.ServerMap = signal.Map ?? raid.ServerMap;
                    raid.RaidProfile = signal.Profile ?? raid.RaidProfile;
                    raid.RaidKey = signal.RaidKey ?? raid.RaidKey;
                    raid.HasServer |= signal.Signal == RaidSignalKind.ServerAssigned;
                    break;
                }

                case RaidSignalKind.LocalStart:
                    CloseRunning(signal.Time);
                    Ensure(placed).Local = true;
                    break;

                case RaidSignalKind.Started:
                    CloseRunning(signal.Time);
                    Ensure(placed).StartedAt = signal.Time;
                    break;

                case RaidSignalKind.Transit:
                    if (Open is { } transit)
                    {
                        transit.Transits = Math.Max(transit.Transits, signal.TransitCount ?? 0);
                        transit.RaidProfile ??= signal.Profile;
                        transit.TransitMap ??= signal.Map;
                        transit.Local |= signal.Local == true;
                    }

                    break;

                case RaidSignalKind.Disconnected:
                    if (running && !Open!.Local)
                    {
                        Close(signal.Time, RaidEndReason.Disconnected);
                    }

                    break;

                case RaidSignalKind.MatchOver:
                    // after a transit, a late one of the previous raid must not end the next
                    var late = signal.RaidKey is not null && Open?.RaidKey != signal.RaidKey
                        && (Open?.RaidKey is not null || signal.RaidKey == _lastClosedKey);
                    if (running && !late)
                    {
                        Close(signal.Time, RaidEndReason.MatchOver);
                    }
                    else if (!running && Open?.RaidKey is not null && Open.RaidKey == signal.RaidKey)
                    {
                        Drop();
                    }

                    break;

                case RaidSignalKind.LocalEnd:
                    if (running)
                    {
                        Close(signal.Time, RaidEndReason.LocalEnd);
                    }
                    else if (Open is { Local: true })
                    {
                        Drop();
                    }

                    break;

                case RaidSignalKind.Aborted:
                    // only a queue or a load can be aborted; a running raid stays
                    if (!running)
                    {
                        Drop();
                    }

                    break;
            }
        }

        private void CloseRunning(DateTimeOffset at)
        {
            if (Open?.StartedAt is not null)
            {
                Close(at, RaidEndReason.NextRaid);
            }
        }

        private Candidate Ensure(PlacedEvent placed)
        {
            Open ??= new Candidate(placed.Mode, placed.Account);
            Open.SelectedProfile ??= placed.Profile;
            return Open;
        }
    }
}
