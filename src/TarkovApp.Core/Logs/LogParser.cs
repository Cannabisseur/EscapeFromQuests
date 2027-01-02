using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TarkovApp.Core;

/// <summary>
/// Turns the records of one log file into events. Only named fields are taken: message text,
/// nicknames, tokens, addresses and group payloads are never read into anything that is kept.
/// Messages raised for errors never contain line text.
/// </summary>
internal sealed partial class LogParser(
    string session,
    LogFileKind kind,
    TimeZoneInfo zone,
    IdHasher hasher,
    ICollection<GameEvent> events) : IRecordHandler
{
    // "scene preset" spells some maps differently from the name used everywhere else
    private static readonly Dictionary<string, string> PresetMaps = new(StringComparer.OrdinalIgnoreCase)
    {
        ["bigmap"] = "bigmap",
        ["city"] = "TarkovStreets",
        ["factory_day"] = "factory4_day",
        ["factory_night"] = "factory4_night",
        ["laboratory"] = "laboratory",
        ["laboratory_event"] = "laboratory_event",
        ["lighthouse"] = "Lighthouse",
        ["rezerv_base"] = "RezervBase",
        ["sandbox"] = "Sandbox",
        ["sandbox_high"] = "Sandbox_high",
        ["sandbox_sl"] = "Sandbox_start",
        ["shopping_mall"] = "Interchange",
        ["shoreline"] = "Shoreline",
        ["woods"] = "Woods",
    };

    /// <summary>Records that looked relevant but could not be understood.</summary>
    public int Skipped { get; private set; }

    public RecordInterest Classify(ReadOnlySpan<byte> header, out int jsonStart)
    {
        jsonStart = -1;
        switch (kind)
        {
            case LogFileKind.Application:
                return header.IndexOf("|application|"u8) >= 0 ? RecordInterest.Line : RecordInterest.None;

            case LogFileKind.Notifications:
            {
                var marker = "Got notification | "u8;
                var at = header.IndexOf(marker);
                if (at < 0)
                {
                    return RecordInterest.None;
                }

                var name = header[(at + marker.Length)..].TrimEnd((byte)' ');
                return name.SequenceEqual("ChatMessageReceived"u8) || name.SequenceEqual("UserConfirmed"u8)
                    || name.SequenceEqual("UserMatchOver"u8)
                    ? RecordInterest.Json
                    : RecordInterest.None;
            }

            case LogFileKind.Backend:
            {
                var at = header.IndexOf("message received: NOTIFICATION "u8);
                if (at >= 0)
                {
                    var rest = header[at..];
                    if (rest.IndexOf(" new_message "u8) < 0 && rest.IndexOf(" userConfirmed "u8) < 0
                        && rest.IndexOf(" userMatchOver "u8) < 0)
                    {
                        return RecordInterest.None;
                    }

                    var open = rest.IndexOfAny((byte)'[', (byte)'{');
                    jsonStart = open < 0 ? -1 : at + open;
                    return RecordInterest.Json;
                }

                return header.IndexOf("/client/"u8) >= 0 ? RecordInterest.Line : RecordInterest.None;
            }

            default:
                return header.IndexOf("'Disconnected' state"u8) >= 0 ? RecordInterest.Line : RecordInterest.None;
        }
    }

    public void OnLine(ReadOnlySpan<byte> header)
    {
        if (!TryParseTime(header, out var time))
        {
            Skipped++;
            return;
        }

        switch (kind)
        {
            case LogFileKind.Application:
                var marker = "|application|"u8;
                Application(time, Encoding.UTF8.GetString(header[(header.IndexOf(marker) + marker.Length)..]).Trim());
                break;
            case LogFileKind.Backend:
                Backend(time, Encoding.UTF8.GetString(header));
                break;
            case LogFileKind.Network:
                Raid(time, RaidSignalKind.Disconnected);
                break;
        }
    }

    public void OnJson(ReadOnlySpan<byte> header, ReadOnlyMemory<byte> json)
    {
        if (!TryParseTime(header, out var time))
        {
            Skipped++;
            return;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in root.EnumerateArray())
                {
                    Notification(time, item);
                }
            }
            else
            {
                Notification(time, root);
            }
        }
        catch (JsonException)
        {
            Skipped++;
        }
    }

    private void Application(DateTimeOffset time, string message)
    {
        if (message.StartsWith("Session mode:", StringComparison.Ordinal))
        {
            var value = message["Session mode:".Length..].Trim().ToLowerInvariant();
            var mode = ModeName().IsMatch(value) ? value : "unknown";
            events.Add(new ModeChanged(Key("mode", Stamp(time), mode), session, time, mode));
        }
        else if (message.StartsWith("SelectProfile ", StringComparison.Ordinal)
            || message.StartsWith("PrepareSelectedProfileLocally ", StringComparison.Ordinal))
        {
            var match = ProfileSelection().Match(message);
            if (!match.Success)
            {
                Skipped++;
                return;
            }

            var profile = hasher.Hash("profile", match.Groups[1].Value);
            var account = hasher.Hash("account", match.Groups[2].Value);
            events.Add(new AccountSelected(Key("account", Stamp(time), account, profile), session, time, account, profile));
        }
        else if (message.StartsWith("scene preset path:", StringComparison.Ordinal))
        {
            var match = Preset().Match(message);
            if (match.Success)
            {
                var name = match.Groups[1].Value;
                Raid(time, RaidSignalKind.MapPreset, map: PresetMaps.GetValueOrDefault(name, name));
            }
        }
        else if (message.StartsWith("Matching with group id:", StringComparison.Ordinal))
        {
            Raid(time, RaidSignalKind.Queued);
        }
        else if (message.StartsWith("LocationLoaded:", StringComparison.Ordinal))
        {
            Raid(time, RaidSignalKind.Loaded);
        }
        else if (message.StartsWith("GameStarted:", StringComparison.Ordinal))
        {
            Raid(time, RaidSignalKind.Started);
        }
        else if (message.StartsWith("TRACE-NetworkGameCreate profileStatus:", StringComparison.Ordinal))
        {
            ServerAssigned(time, message);
        }
        else if (message.StartsWith("[Transit]", StringComparison.Ordinal))
        {
            Transit(time, message);
        }
        else if (MatchingStopped().IsMatch(message))
        {
            Raid(time, RaidSignalKind.Aborted);
        }
    }

    private void ServerAssigned(DateTimeOffset time, string message)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in message[(message.IndexOf('\'') + 1)..].TrimEnd('\'').Split(", "))
        {
            var colon = part.IndexOf(": ", StringComparison.Ordinal);
            if (colon > 0)
            {
                fields[part[..colon]] = part[(colon + 2)..];
            }
        }

        var profile = fields.GetValueOrDefault("Profileid");
        var shortId = fields.GetValueOrDefault("shortId");
        Raid(
            time,
            RaidSignalKind.ServerAssigned,
            map: MapName(fields.GetValueOrDefault("Location")),
            profile: IsId(profile) ? hasher.Hash("profile", profile!) : null,
            raidKey: string.IsNullOrEmpty(shortId) ? null : hasher.Hash("raid", shortId),
            local: fields.GetValueOrDefault("RaidMode") == "Online" ? false : null);
    }

    private void Transit(DateTimeOffset time, string message)
    {
        var count = TransitCountField().Match(message);
        var profile = QuotedId().Match(message);
        string? map = null;
        var locations = message.IndexOf("Locations:", StringComparison.Ordinal);
        if (locations >= 0)
        {
            var names = message[(locations + "Locations:".Length)..]
                .Split(["->", ","], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            map = names.Length > 0 ? MapName(names[^1]) : null;
        }

        Raid(
            time,
            RaidSignalKind.Transit,
            map: map,
            profile: profile.Success ? hasher.Hash("profile", profile.Groups[1].Value) : null,
            local: message.Contains("RaidId:", StringComparison.Ordinal) ? true : null,
            transitCount: count.Success && int.TryParse(count.Groups[1].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
                ? n
                : null);
    }

    private void Backend(DateTimeOffset time, string line)
    {
        if (!line.Contains("---> Request", StringComparison.Ordinal))
        {
            return;
        }

        if (CreateProfile().IsMatch(line))
        {
            events.Add(new CharacterReset(Key("reset", Stamp(time)), session, time));
            return;
        }

        var local = LocalMatch().Match(line);
        if (local.Success)
        {
            Raid(time, local.Groups[1].Value == "start" ? RaidSignalKind.LocalStart : RaidSignalKind.LocalEnd);
        }
    }

    private void Notification(DateTimeOffset time, JsonElement notification)
    {
        if (notification.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        switch (Text(notification, "type"))
        {
            case "new_message":
                ChatMessage(time, notification);
                break;
            case "userConfirmed":
                ServerNotice(time, notification, RaidSignalKind.Confirmed);
                break;
            case "userMatchOver":
                ServerNotice(time, notification, RaidSignalKind.MatchOver);
                break;
        }
    }

    private void ChatMessage(DateTimeOffset time, JsonElement notification)
    {
        if (!notification.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object
            || !message.TryGetProperty("type", out var typeValue) || typeValue.ValueKind != JsonValueKind.Number
            || !typeValue.TryGetInt32(out var type))
        {
            return;
        }

        // every other type is mail or chat, some of it from other players: not ours to read
        QuestMessageKind kindOfMessage;
        switch (type)
        {
            case 10:
                kindOfMessage = QuestMessageKind.Started;
                break;
            case 11:
                kindOfMessage = QuestMessageKind.Failed;
                break;
            case 12:
                kindOfMessage = QuestMessageKind.Finished;
                break;
            default:
                return;
        }

        var tokens = Text(message, "templateId")?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens is not { Length: > 0 } || !IsId(tokens[0])
            || !message.TryGetProperty("dt", out var dt) || dt.ValueKind != JsonValueKind.Number
            || !dt.TryGetDouble(out var seconds) || seconds is < 0 or > 32_000_000_000)
        {
            Skipped++;
            return;
        }

        var sentAt = DateTimeOffset.FromUnixTimeMilliseconds((long)(seconds * 1000)).ToOffset(time.Offset);
        var trader = Text(notification, "dialogId");
        var id = Text(message, "_id") ?? $"{session}|{tokens[0]}|{type}|{seconds.ToString(CultureInfo.InvariantCulture)}";
        events.Add(new QuestMessage(
            hasher.Hash("key", "quest|" + id),
            session,
            time,
            tokens[0],
            kindOfMessage,
            sentAt,
            IsId(trader) ? trader : null,
            // a normal message is "<questId> <text key>"; a daily or weekly one has a trader id and a number too,
            // or, as one of them does, nothing but a number
            tokens.Length >= 3 || (tokens.Length == 2 && tokens[1].All(char.IsAsciiDigit))));
    }

    private void ServerNotice(DateTimeOffset time, JsonElement notification, RaidSignalKind signal)
    {
        var profile = Text(notification, "profileid");
        var shortId = Text(notification, "shortId");
        var eventId = Text(notification, "eventId");
        var raidKey = string.IsNullOrEmpty(shortId) ? null : hasher.Hash("raid", shortId);
        events.Add(new RaidSignal(
            // both log channels carry the same event id
            hasher.Hash("key", $"{signal}|{eventId ?? $"{session}|{raidKey}|{Stamp(time)}"}"),
            session,
            time,
            signal)
        {
            Map = signal == RaidSignalKind.Confirmed ? MapName(Text(notification, "location")) : null,
            Profile = IsId(profile) ? hasher.Hash("profile", profile!) : null,
            RaidKey = raidKey,
            Local = Text(notification, "raidMode") == "Online" ? false : null,
        });
    }

    private void Raid(
        DateTimeOffset time,
        RaidSignalKind signal,
        string? map = null,
        string? profile = null,
        string? raidKey = null,
        bool? local = null,
        int? transitCount = null) =>
        events.Add(new RaidSignal(Key("raid", Stamp(time), signal.ToString(), map ?? string.Empty), session, time, signal)
        {
            Map = map,
            Profile = profile,
            RaidKey = raidKey,
            Local = local,
            TransitCount = transitCount,
        });

    private string Key(params string[] parts) => hasher.Hash("key", session + "|" + string.Join('|', parts));

    private static string Stamp(DateTimeOffset time) => time.ToString("O", CultureInfo.InvariantCulture);

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool IsId(string? value) => value is { Length: 24 } && value.All(char.IsAsciiHexDigit);

    private static string? MapName(string? value) => value is not null && MapNamePattern().IsMatch(value) ? value : null;

    /// <summary>
    /// "2026-12-30 18:15:21.793", followed before version 1.0 by " +01:00". Since 1.0 there is no
    /// offset: the time is local.
    /// </summary>
    private bool TryParseTime(ReadOnlySpan<byte> header, out DateTimeOffset time)
    {
        time = default;
        static int Number(ReadOnlySpan<byte> line, int start, int length)
        {
            var value = 0;
            for (var i = start; i < start + length; i++)
            {
                value = (value * 10) + (line[i] - '0');
            }

            return value;
        }

        try
        {
            var local = new DateTime(
                Number(header, 0, 4), Number(header, 5, 2), Number(header, 8, 2),
                Number(header, 11, 2), Number(header, 14, 2), Number(header, 17, 2), Number(header, 20, 3),
                DateTimeKind.Unspecified);
            if (header.Length >= 30 && header[23] == ' ' && header[24] is (byte)'+' or (byte)'-' && header[27] == ':')
            {
                var offset = new TimeSpan(Number(header, 25, 2), Number(header, 28, 2), 0);
                time = new DateTimeOffset(local, header[24] == '-' ? -offset : offset);
            }
            else
            {
                time = new DateTimeOffset(local, zone.GetUtcOffset(local));
            }

            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    [GeneratedRegex(@"^[a-z0-9_\-]{1,32}$", RegexOptions.CultureInvariant)]
    private static partial Regex ModeName();

    [GeneratedRegex(@"^[A-Za-z0-9_]{1,48}$", RegexOptions.CultureInvariant)]
    private static partial Regex MapNamePattern();

    [GeneratedRegex(@"ProfileId:\s*([0-9a-f]{24}) AccountId:\s*(\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex ProfileSelection();

    [GeneratedRegex(@"rcid:(\w+)\.scenes?preset\.asset", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Preset();

    [GeneratedRegex(@"Count:(\d{1,4})", RegexOptions.CultureInvariant)]
    private static partial Regex TransitCountField();

    [GeneratedRegex("`([0-9a-f]{24})`", RegexOptions.CultureInvariant)]
    private static partial Regex QuotedId();

    [GeneratedRegex(@"^(Network|Local) game matching (aborted|cancelled)", RegexOptions.CultureInvariant)]
    private static partial Regex MatchingStopped();

    [GeneratedRegex(@"/client/game/profile/create(?![A-Za-z0-9_])", RegexOptions.CultureInvariant)]
    private static partial Regex CreateProfile();

    [GeneratedRegex(@"/client/match/local/(start|end)(?![A-Za-z0-9_])", RegexOptions.CultureInvariant)]
    private static partial Regex LocalMatch();
}
