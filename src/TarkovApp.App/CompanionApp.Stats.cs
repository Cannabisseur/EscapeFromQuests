using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TarkovApp.Core;
using TarkovApp.Data;

namespace TarkovApp.App;

// The player's numbers (docs\CONTRACT.md, "Stats"): from the profile file the player saves on tarkov.dev and
// imports here, and raids per map from the game logs. The app never fetches a profile itself. Only the parts used
// are kept, apart from the log events, so that updates and reading the logs again leave them alone.
public sealed partial class CompanionApp
{
    private const string AskMode = "mode";
    private const string AskLower = "lower";

    private PendingProfile? _pendingProfile; // a file read and waiting for the player's answer; guarded by _state

    private sealed record PendingProfile(string Account, DateTimeOffset TakenAt, ProfileData Data);

    private async Task<object> StatsRequestAsync(Request request, CancellationToken cancellationToken) => request.Method switch
    {
        "stats.get" => await StatsAsync(cancellationToken).ConfigureAwait(false),
        "stats.import" => await ImportProfileAsync(request, cancellationToken).ConfigureAwait(false),
        "stats.confirm" => ConfirmProfile(request),
        "stats.forget" => ForgetProfile(request.Text("id")),
        "stats.openProfile" => OpenProfilePage(cancellationToken),
        _ => throw new ContractException($"The app does not know \"{request.Method}\"."),
    };

    private async Task<PlayerStats> StatsAsync(CancellationToken cancellationToken)
    {
        await LogsReadAsync(cancellationToken).ConfigureAwait(false);
        GameMode mode;
        lock (_state)
        {
            mode = _settings.GameMode;
        }

        // names and levels come with the data; without it the numbers still show
        await _data.WaitAsync(mode, FirstReadWait, cancellationToken).ConfigureAwait(false);
        lock (_state)
        {
            return CurrentStats();
        }
    }

    // the account of a file is checked against the logs', so they are to be read first
    private async Task LogsReadAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _logsRead.Task.WaitAsync(FirstReadWait, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // what is read by now has to do
        }
    }

    private StatsCatalog? ProfileCatalog() => (_data.Current(_settings.GameMode) ?? _data.Any())?.Stats;

    private PlayerStats CurrentStats()
    {
        var mode = _settings.Mode;
        var log = QuestStateBuilder.Build(_events, mode);
        var all = _store.LoadProfiles();
        var account = log.Account ?? all.OrderByDescending(p => p.AddedAt).FirstOrDefault()?.Account;
        var catalog = ProfileCatalog();
        var history = all.Where(p => p.Mode == mode && p.Account == account)
            .OrderBy(p => p.TakenAt)
            .Select(p => ReadStored(p) is { } data ? Shown(p, data, catalog) : null)
            .OfType<Snapshot>()
            .ToList();
        var (raids, since) = RaidsByMap(mode, log.ResetAt);
        return new PlayerStats(history.LastOrDefault(), history, raids, since);
    }

    /// <summary>Raids per map since the character was created, or since the oldest log.</summary>
    private (IReadOnlyList<RaidMap> Raids, DateTimeOffset? Since) RaidsByMap(string mode, DateTimeOffset? resetAt)
    {
        var since = resetAt ?? (_events.Count > 0 ? _events.Min(e => e.Time) : (DateTimeOffset?)null);
        var maps = (_data.Current(_settings.GameMode) ?? _data.Any())?.Maps;
        (string Id, string Name) Place(string? game) =>
            game is null ? ("unknown", "Unknown map")
            : maps?.Find(game) is { } map ? (map.Map, map.Name)
            : (game, Readable(game));

        var rows = RaidTracker.Build(_events, Now).Raids
            .Where(raid => raid.Mode == mode && raid.StartedAt is { } at && (since is null || at >= since))
            .Select(raid => (Raid: raid, Place: Place(raid.Map)))
            .GroupBy(raid => raid.Place.Name, StringComparer.Ordinal)
            .Select(group => new RaidMap(
                group.First().Place.Id,
                group.Key,
                group.Count(r => r.Raid.Side == RaidSide.Pmc),
                group.Count(r => r.Raid.Side == RaidSide.Scav),
                group.Count(r => r.Raid.Side is null),
                // a raid closed because the log stopped, or by the clock, ended at some unknown earlier time
                (int)Math.Round(group.Sum(r => r.Raid.EndReason is null or RaidEndReason.SessionEnded or RaidEndReason.TimedOut
                    ? 0
                    : (r.Raid.EndedAt!.Value - r.Raid.StartedAt!.Value).TotalMinutes))))
            .OrderByDescending(row => row.Pmc + row.Scav + row.Unknown)
            .ThenBy(row => row.Name, StringComparer.Ordinal)
            .ToList();
        return (rows, since);
    }

    private async Task<ImportResult> ImportProfileAsync(Request request, CancellationToken cancellationToken)
    {
        if (await ProfileBytesAsync(request, cancellationToken).ConfigureAwait(false) is not { } bytes)
        {
            return new ImportResult(await StatsAsync(cancellationToken).ConfigureAwait(false), false, null, null);
        }

        var (accountId, takenAt, data) = ProfileFile.Parse(bytes, Now);
        var account = _store.AccountHash(accountId);
        await LogsReadAsync(cancellationToken).ConfigureAwait(false);
        lock (_state)
        {
            _pendingProfile = null;
            CheckAccount(account);
            if (_store.LoadProfiles().FirstOrDefault(p => p.Account == account && p.TakenAt == takenAt) is { } same)
            {
                return new ImportResult(CurrentStats(), false, null, same.Mode);
            }

            // neither the file nor its name says which mode it is from, so the player is asked
            _pendingProfile = new PendingProfile(account, takenAt, data);
            return new ImportResult(CurrentStats(), false, Question(_pendingProfile, AskMode, null), null);
        }
    }

    private ImportResult ConfirmProfile(Request request)
    {
        var mode = request.Text("mode");
        if (mode is not ("pve" or "regular"))
        {
            throw new ContractException("The mode is \"pve\" or \"regular\".");
        }

        var newCharacter = request.Params.TryGetProperty("newCharacter", out var flag) && flag.ValueKind == JsonValueKind.True;
        lock (_state)
        {
            var pending = _pendingProfile ?? throw new ContractException("No file is waiting to be added. Import it again.");
            CheckAccount(pending.Account);
            var all = _store.LoadProfiles();
            if (all.FirstOrDefault(p => p.Account == pending.Account && p.TakenAt == pending.TakenAt) is { } same)
            {
                _pendingProfile = null;
                return new ImportResult(CurrentStats(), false, null, same.Mode);
            }

            var newest = all.Where(p => p.Account == pending.Account && p.Mode == mode).MaxBy(p => p.TakenAt);
            if (newest is not null && pending.TakenAt < newest.TakenAt)
            {
                throw new ContractException(
                    $"That file is older than what is already imported for {ModeLabel(mode)}: its numbers are from "
                    + $"{Moment(pending.TakenAt)} and the newest here from {Moment(newest.TakenAt)}. "
                    + "Save the profile again on your tarkov.dev page.");
            }

            if (!newCharacter && newest is not null && ReadStored(newest) is { } last && IsLower(pending.Data, last))
            {
                return new ImportResult(CurrentStats(), false, Question(pending, AskLower, mode), null);
            }

            _store.SaveProfile(new StoredProfile(
                Guid.NewGuid().ToString("N"),
                pending.Account,
                mode,
                pending.TakenAt,
                Now,
                JsonSerializer.Serialize(pending.Data, Messages.Json)));
            _pendingProfile = null;
            Raise("stats.changed", null);
            return new ImportResult(CurrentStats(), true, null, null);
        }
    }

    // the file's account against the logs' one; without that, against what was imported before
    private void CheckAccount(string account)
    {
        var known = QuestStateBuilder.Build(_events, _settings.Mode).Account;
        if (known is not null && known != account)
        {
            throw new ContractException(
                "That profile is of another account than the one in your game logs. Open your own page with "
                + "\"Open my tarkov.dev page\" and save that one.");
        }

        if (known is null && _store.LoadProfiles().Any(p => p.Account != account))
        {
            throw new ContractException(
                "That profile is of another account than the ones imported before. Remove those first if you have changed accounts.");
        }
    }

    private PlayerStats ForgetProfile(string id)
    {
        lock (_state)
        {
            if (_store.LoadProfiles().All(p => p.Id != id))
            {
                throw new ContractException("There is no such import.");
            }

            _store.RemoveProfile(id);
            Raise("stats.changed", null);
            return CurrentStats();
        }
    }

    // The address needs the account number, which the database does not have: it is read from the logs
    // now, only for the page of "me", and neither kept nor logged.
    private OpenedProfile OpenProfilePage(CancellationToken cancellationToken)
    {
        var open = _options.OpenLink ?? throw new ContractException("There is no browser here.");
        string mode;
        string? game;
        string? account;
        lock (_state)
        {
            mode = _settings.Mode;
            game = _settings.ReadLogs ? GameFolder : null;
            account = QuestStateBuilder.Build(_events, mode).Account;
        }

        string? number = null;
        if (game is not null)
        {
            try
            {
                number = AccountNumber.Find(game, n => account is null || _store.AccountHash(n) == account, cancellationToken);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Report(error);
            }
        }

        // without it, tarkov.dev's search by name does
        var address = number is null
            ? $"https://tarkov.dev/players?gameMode={mode}"
            : $"https://tarkov.dev/players/{mode}/{number}";
        return open(new Uri(address))
            ? new OpenedProfile(number is not null)
            : throw new ContractException("The browser could not be opened.");
    }

    /// <summary>The file to import: a dropped one's text, a path, or the one picked; null when none was picked.</summary>
    private async Task<byte[]?> ProfileBytesAsync(Request request, CancellationToken cancellationToken)
    {
        if (TextGiven(request, "content") is { } content)
        {
            return content.Length > ProfileFile.MaxBytes ? throw ProfileFile.TooLarge() : Encoding.UTF8.GetBytes(content);
        }

        var path = TextGiven(request, "path");
        if (path is null)
        {
            var pick = _options.PickProfileFile ?? throw new ContractException("There is no file dialog here.");
            path = await pick(cancellationToken).ConfigureAwait(false);
        }

        if (path is null)
        {
            return null;
        }

        if (!Path.IsPathFullyQualified(path))
        {
            throw new ContractException("Give the full path of the file.");
        }

        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buffer = new byte[Math.Min(stream.Length, ProfileFile.MaxBytes) + 1];
            var read = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken)
                .ConfigureAwait(false);
            return read > ProfileFile.MaxBytes ? throw ProfileFile.TooLarge() : buffer[..read];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // their messages hold the path, and the file is often named after the account number
            throw new ContractException("That file could not be read.");
        }
    }

    private static string? TextGiven(Request request, string name) =>
        request.Params.ValueKind == JsonValueKind.Object && request.Params.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private ImportQuestion Question(PendingProfile pending, string reason, string? mode) => new(
        reason,
        mode,
        pending.TakenAt,
        ProfileCatalog()?.Level(pending.Data.Experience)?.Level,
        Hours(pending.Data),
        pending.Data.Pmc.Raids + pending.Data.Scav.Raids);

    // numbers only go down with a wipe, or a prestige, which the prestige level itself shows
    private static bool IsLower(ProfileData now, ProfileData before) =>
        now.Prestige <= before.Prestige
        && (now.Experience < before.Experience || now.Pmc.Raids + now.Scav.Raids < before.Pmc.Raids + before.Scav.Raids);

    private static ProfileData? ReadStored(StoredProfile entry)
    {
        try
        {
            return JsonSerializer.Deserialize<ProfileData>(entry.Data, Messages.Json)
                is { Pmc: not null, Scav: not null, Skills: not null, Achievements: not null } data
                ? data
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static Snapshot Shown(StoredProfile entry, ProfileData data, StatsCatalog? catalog)
    {
        var level = catalog?.Level(data.Experience);
        var skills = data.Skills
            // the file has skills of bots too, which the game does not show
            .Where(skill => catalog is { ListsSkills: true }
                ? catalog.SkillName(skill.Id) is not null
                : !skill.Id.StartsWith("Bot", StringComparison.Ordinal))
            .Select(skill => new StatsSkill(
                skill.Id, catalog?.SkillName(skill.Id) ?? SplitWords(skill.Id), Math.Floor(skill.Progress) / 100))
            .OrderByDescending(skill => skill.Level)
            .ThenBy(skill => skill.Name, StringComparer.Ordinal);
        var achievements = data.Achievements.OrderByDescending(a => a.At).Select(a =>
        {
            var known = catalog?.Achievement(a.Id);
            return new StatsAchievement(
                a.Id, known?.Name ?? "Unknown achievement", known?.Rarity, DateTimeOffset.FromUnixTimeSeconds(a.At));
        });
        return new Snapshot(
            entry.Id,
            entry.TakenAt,
            level?.Level,
            data.Experience,
            level?.Progress,
            data.Side,
            data.Prestige,
            Hours(data),
            data.Pmc,
            data.Scav,
            [.. skills],
            [.. achievements]);
    }

    private static double Hours(ProfileData data) => Math.Round(data.SecondsInGame / 3600.0, 1);

    private static string SplitWords(string id) => CamelCase().Replace(id, " ");

    // a map the data does not list, such as an event one: its name in the game, as words
    private static string Readable(string game) =>
        game.Length == 0 ? "Unknown map" : char.ToUpperInvariant(game[0]) + game[1..].Replace('_', ' ');

    private static string ModeLabel(string mode) => mode == "pve" ? "PvE" : "PvP";

    private string Moment(DateTimeOffset time) =>
        TimeZoneInfo.ConvertTime(time, _options.TimeZone).ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);

    [GeneratedRegex("(?<=[a-z])(?=[A-Z])")]
    private static partial Regex CamelCase();
}
