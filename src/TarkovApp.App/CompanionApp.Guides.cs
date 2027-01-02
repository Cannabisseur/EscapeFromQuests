using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TarkovApp.Core;
using TarkovApp.Data;

namespace TarkovApp.App;

// The app's own quest guides (docs\CONTRACT.md, "Own guides"): what the guide.* and spot.* requests answer,
// and the offer to save a spot after a raid screenshot.
public sealed partial class CompanionApp
{
    private const int RecentShots = 24;
    private List<StoredSpot>? _spots; // read when first needed; guarded by _state, as all of it

    private IReadOnlyList<StoredSpot> Spots => _spots ??= [.. _store.LoadSpots()];

    private static bool IsGuideRequest(string method) =>
        method.StartsWith("guide.", StringComparison.Ordinal) || method.StartsWith("spot.", StringComparison.Ordinal);

    private async Task<object?> GuideRequestAsync(Request request, CancellationToken cancellationToken) =>
        request.Method switch
        {
            "guide.get" => await GuideAsync(request.Text("id"), cancellationToken).ConfigureAwait(false),
            "guide.screenshots" => await RecentScreenshotsAsync(request, cancellationToken).ConfigureAwait(false),
            "spot.save" => await SaveSpotAsync(request, cancellationToken).ConfigureAwait(false),
            "spot.remove" => await RemoveSpotAsync(request, cancellationToken).ConfigureAwait(false),
            "guide.setNote" => await SetNoteAsync(request, cancellationToken).ConfigureAwait(false),
            "guide.addPicture" => await AddPictureAsync(request, cancellationToken).ConfigureAwait(false),
            "guide.removePicture" => await RemovePictureAsync(request, cancellationToken).ConfigureAwait(false),
            _ => throw new ContractException($"The app does not know \"{request.Method}\"."),
        };

    private async Task<Guide> GuideAsync(string questId, CancellationToken cancellationToken)
    {
        var view = await ViewAsync(cancellationToken).ConfigureAwait(false);
        return view.Guide(questId) ?? throw new ContractException("There is no such quest.");
    }

    // "objectives.set" for a quest the data does not know: its steps are the ones read from screenshots.
    private QuestDetail TickRead(TarkovData data, string questId, string objectiveId, bool done)
    {
        QuestDetail detail;
        lock (_state)
        {
            // without any step read there is nothing here to tick, as for a quest that is not there at all
            if (View(data).Guide(questId) is not { Steps.Count: > 0 } guide)
            {
                throw new ContractException("There is no such quest.");
            }

            if (guide.Steps.All(s => s.ObjectiveId != objectiveId))
            {
                throw new ContractException("The quest has no such objective.");
            }

            var mode = data.Mode.ApiName();
            var logs = QuestStateBuilder.Build(_events, mode);
            _store.SetObjective(logs.Account, mode, questId, objectiveId, done, null, ChangeTime(logs, questId));
            _manual = _store.LoadManual();
            detail = View(data).Detail(questId)!;
        }

        Publish();
        return detail;
    }

    // ---- spots

    /// <summary>What a screenshot is called outside: its file name stays here.</summary>
    internal static string ScreenshotId(string fileName) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fileName.ToUpperInvariant())).AsSpan(0, 16));

    private const string ScreenshotsOff = "Reading screenshots is off in Settings. A picture can still be chosen from a file.";

    // A spot comes from a screenshot's name, so it takes what a position takes.
    private string SpotFolder() =>
        _settings is { ReadScreenshots: true, ReadLogs: true } && ScreenshotFolder is { } folder
            ? folder
            : throw new ContractException("Positions from screenshots are off. Turn on the screenshots and the logs in Settings.");

    // Where a screenshot was taken, if in a raid of this mode: menu pictures carry positions too.
    private (string Map, ScreenshotPosition At)? RaidPlace(
        string name, DateTimeOffset written, IReadOnlyList<RaidRecord> raids, string mode)
    {
        if (!ScreenshotReader.TryParse(name, out var position))
        {
            return null;
        }

        var raid = raids.LastOrDefault(r => r.StartedAt <= written && (r.EndedAt is null || written <= r.EndedAt));
        if (raid is null || (raid.Mode is not null && raid.Mode != mode))
        {
            return null;
        }

        var map = MapName(raid.Map);
        return map == "unknown" ? null : (map, position);
    }

    /// <summary>
    /// "guide.screenshots": the newest screenshots, newest first. With a step, only those taken in a raid on a
    /// map of that step.
    /// </summary>
    private async Task<IReadOnlyList<RecentScreenshot>> RecentScreenshotsAsync(
        Request request, CancellationToken cancellationToken)
    {
        var questId = IfGiven(request, "questId");
        var objectiveId = IfGiven(request, "objectiveId");
        var data = await DataAsync(cancellationToken).ConfigureAwait(false);
        var mode = data.Mode.ApiName();
        string folder;
        IReadOnlyList<RaidRecord> raids;
        IReadOnlyList<string>? maps = null;
        lock (_state)
        {
            // choosing a picture needs no positions, and so no logs
            folder = questId is not null ? SpotFolder()
                : _settings.ReadScreenshots && ScreenshotFolder is { } shown ? shown
                : throw new ContractException(ScreenshotsOff);
            raids = Raids();
            if (questId is not null)
            {
                maps = [.. StepOf(View(data), questId, objectiveId).Maps.Select(m => m.Map)];
            }
        }

        var shots = Screenshots(folder)
            .OrderByDescending(file => file.Written)
            .Select(file => (file.Name, file.Written, Place: RaidPlace(file.Name, file.Written, raids, mode)));
        if (maps is not null)
        {
            shots = shots.Where(shot => shot.Place is { } place && (maps.Count == 0 || maps.Contains(place.Map)));
        }

        return [.. shots.Take(RecentShots).Select(shot => Recent(shot.Name, shot.Written, shot.Place, data))];
    }

    /// <summary>
    /// "maps.shots": the player's newest screenshots from raids on a map, to show a place of it. None while
    /// positions from screenshots are off. Those read as pictures of the Tasks screen show no place.
    /// </summary>
    private async Task<IReadOnlyList<MapShot>> MapShotsAsync(string map, CancellationToken cancellationToken)
    {
        var data = await DataAsync(cancellationToken).ConfigureAwait(false);
        var mode = data.Mode.ApiName();
        string folder;
        IReadOnlyList<RaidRecord> raids;
        HashSet<string> tasks;
        lock (_state)
        {
            if (_settings is not { ReadScreenshots: true, ReadLogs: true } || ScreenshotFolder is not { } shown)
            {
                return [];
            }

            folder = shown;
            raids = Raids();
            tasks = TaskScreenFiles();
        }

        return
        [
            .. from file in Screenshots(folder)
               where !tasks.Contains(file.Name)
               orderby file.Written descending
               let place = RaidPlace(file.Name, file.Written, raids, mode)
               where place is not null && place.Value.Map == map
               let at = place.Value.At
               select new MapShot(PictureAddress.Shot(ScreenshotId(file.Name)), at.X, at.Y, at.Z, at.Yaw, file.Written),
        ];
    }

    // both ids may be left out: then every recent screenshot is listed
    private static string? IfGiven(Request request, string name) =>
        request.Params.ValueKind == JsonValueKind.Object && request.Params.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static RecentScreenshot Recent(
        string name, DateTimeOffset written, (string Map, ScreenshotPosition At)? place, TarkovData data) =>
        place is { } p
            ? new(ScreenshotId(name), written, p.Map, p.At.X, p.At.Y, p.At.Z,
                data.Maps.Find(p.Map) is { } map ? GuideBuilder.FloorName(map, p.At.X, p.At.Y, p.At.Z) : null,
                PictureAddress.Shot(ScreenshotId(name)))
            : new(ScreenshotId(name), written, null, null, null, null, null, PictureAddress.Shot(ScreenshotId(name)));

    private static GuideStep StepOf(QuestView view, string questId, string? objectiveId)
    {
        var guide = view.Guide(questId) ?? throw new ContractException("There is no such quest.");
        return guide.Steps.FirstOrDefault(s => s.ObjectiveId == objectiveId)
            ?? throw new ContractException("The quest has no such step.");
    }

    private async Task<Guide> SaveSpotAsync(Request request, CancellationToken cancellationToken)
    {
        var questId = request.Text("questId");
        var objectiveId = request.Text("objectiveId");
        var screenshot = request.Text("screenshot");
        var data = await DataAsync(cancellationToken).ConfigureAwait(false);
        var mode = data.Mode.ApiName();
        string folder;
        lock (_state)
        {
            folder = SpotFolder();
        }

        // the position is read from the file's name again: the page's word for it is not taken
        var file = Screenshots(folder).FirstOrDefault(f => ScreenshotId(f.Name) == screenshot);
        if (file.Name is null)
        {
            throw new ContractException("That screenshot is not there any more.");
        }

        lock (_state)
        {
            var step = StepOf(View(data), questId, objectiveId);
            var place = RaidPlace(file.Name, file.Written, Raids(), mode)
                ?? throw new ContractException("That screenshot was not taken in a raid.");
            if (step.Maps.Count > 0 && step.Maps.All(m => m.Map != place.Map))
            {
                throw new ContractException("That screenshot is from another map.");
            }

            var account = QuestStateBuilder.Build(_events, mode).Account ?? string.Empty;
            var at = place.At;
            var same = Spots.FirstOrDefault(s => s.Mode == mode && s.Account == account && s.QuestId == questId
                && s.ObjectiveId == objectiveId && s.Map == place.Map
                && Math.Abs(s.X - at.X) < 1.5 && Math.Abs(s.Y - at.Y) < 1.5 && Math.Abs(s.Z - at.Z) < 1.5);
            _store.SaveSpot(new StoredSpot(
                same?.Id ?? Guid.NewGuid().ToString("n"), account, mode, questId, objectiveId, place.Map,
                at.X, at.Y, at.Z, file.Written, Now));
            _spots = null;
            Raise("guide.changed", new { questId });
        }

        Publish(); // the maps show it
        return await GuideAsync(questId, cancellationToken).ConfigureAwait(false);
    }

    private async Task<Guide> RemoveSpotAsync(Request request, CancellationToken cancellationToken)
    {
        var id = request.Text("id");
        string questId;
        lock (_state)
        {
            var spot = Spots.FirstOrDefault(s => s.Id == id) ?? throw new ContractException("There is no such spot.");
            questId = spot.QuestId;
            _store.RemoveSpot(id);
            _spots = null;
            Raise("guide.changed", new { questId });
        }

        Publish();
        return await GuideAsync(questId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// After a screenshot in the running raid: the open steps it could be saved for. The interface shows this
    /// only when the player wants it to.
    /// </summary>
    private void OfferSpot(Screenshot screenshot)
    {
        if (_data.Current(_settings.GameMode) is not { } data
            || RaidPlace(screenshot.FileName, screenshot.WrittenAt, Raids(), data.Mode.ApiName()) is not { } place)
        {
            return;
        }

        var steps = View(data).SpotSteps(place.Map);
        if (steps.Count > 0)
        {
            var at = place.At;
            Raise("spot.offer", new SpotOffer(
                ScreenshotId(screenshot.FileName), place.Map, at.X, at.Y, at.Z, screenshot.WrittenAt, steps));
        }
    }

    // Saved spots are pins: the maps are told when they change, as with the quests.
    private void AppendSpots(StringBuilder key)
    {
        foreach (var spot in Spots)
        {
            key.Append('|').Append(spot.Id).Append(' ').Append(spot.SavedAt.UtcTicks);
        }
    }
}
