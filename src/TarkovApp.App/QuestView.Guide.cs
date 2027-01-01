using TarkovApp.Core;
using TarkovApp.Data;

namespace TarkovApp.App;

/// <summary>
/// The app's own guide to a quest: the data's steps joined with what the player has done and kept. The
/// spots the player saved show on the maps as pins of their own.
/// </summary>
internal sealed partial class QuestView
{
    private const string SpotPin = "spot:";
    private const int MostOffered = 30;

    // Steps a spot can belong to, on a map the data names for them.
    private static readonly HashSet<string> AtAPlace = new(StringComparer.Ordinal)
    {
        "visit", "plantItem", "plantQuestItem", "mark", "findQuestItem", "useItem", "findItem",
    };

    // ... and where it names none: these happen somewhere particular all the same.
    private static readonly HashSet<string> SomewhereParticular = new(StringComparer.Ordinal)
    {
        "visit", "plantItem", "plantQuestItem", "mark",
    };

    /// <summary>Every saved spot; those of another mode or account are passed over.</summary>
    public IReadOnlyList<StoredSpot> Saved { get; init; } = [];

    /// <summary>Every note, and every picture added; likewise.</summary>
    public IReadOnlyList<StoredNote> Notes { get; init; } = [];

    public IReadOnlyList<StoredPicture> Pictures { get; init; } = [];

    /// <summary>The Tasks screenshots read, for the steps of quests the data does not know.</summary>
    public IReadOnlyList<ScreenRead> ScreenReads { get; init; } = [];

    /// <summary>The quests of the logs that the data lacks and player guides describe.</summary>
    public ExtraJoin Extras { get; init; } = ExtraJoin.None;

    // what the player kept belongs to the mode and account it was made in
    private bool Kept(string mode, string account) =>
        mode == _log.Mode && (account.Length == 0 || _log.Account is null || account == _log.Account);

    private IEnumerable<StoredSpot> Own => Saved.Where(spot => Kept(spot.Mode, spot.Account));

    // Spots of steps still to be done in active quests: these are on the maps.
    private IEnumerable<StoredSpot> OnMap(string? map = null, string? quest = null) => Own.Where(spot =>
        (map is null || spot.Map == map) && (quest is null || spot.QuestId == quest)
        && _active.Contains(spot.QuestId) && !_done.Contains(spot.ObjectiveId));

    /// <summary>Null for a quest that neither the data nor the logs know.</summary>
    public Guide? Guide(string id)
    {
        if (_data.Quests.Find(id) is not { } quest)
        {
            return Find(id) is null ? null : Extras.For(id) is { } extra ? FromGuides(id, extra) : FromScreens(id);
        }

        var status = Row(quest).Status;
        var data = GuideBuilder.Steps(quest, _data.Maps, _data.Items);
        var steps = data.Select(step => Step(quest, status, step)).ToList();
        var done = steps.Where(step => step.Done).Select(step => step.ObjectiveId).ToHashSet(StringComparer.Ordinal);
        var kit = GuideBuilder.Kit(quest, data, done.Contains, _data.Items);
        var missing = GuideBuilder.Missing(data, objective => SpotsOf(id, objective).Any(), _data.Maps);
        return Guide(id, steps, missing) with
        {
            Bring = kit.Bring,
            Keys = kit.Keys,
            HandIn = kit.HandIn,
            Choices = kit.Choices,
            Given = quest.StartItems,
            Fails = quest.Fails,
            Closes = quest.Closes,
            Unlock = [.. quest.Rules.Where(rule => Opens(rule, quest)).Select(rule => rule.Text)],
            Restartable = quest.Restartable,
            OtherMode = quest.OtherMode,
            Removed = quest.Removed,
        };
    }

    // The rules of a quest the guide says besides the earlier quests and the player's level; the loyalty
    // level of the quest's own trader stands beside its name already.
    private static bool Opens(UnlockRule rule, Quest quest) =>
        rule.Kind is "standing" or "questCount" or "dialogue" or "delay" or "other"
        || (rule.Kind == "loyalty" && rule.TraderId != quest.Trader.Id);

    /// <summary>
    /// The open steps of active quests that a spot on this map could belong to; those without a spot there come
    /// first.
    /// </summary>
    public IReadOnlyList<SpotStep> SpotSteps(string map) =>
    [
        .. _active.Select(_data.Quests.Find).OfType<Quest>()
            .SelectMany(quest => GuideBuilder.Steps(quest, _data.Maps, _data.Items)
                .Where(step => !_done.Contains(step.Objective.Id) && (step.Maps.Count == 0
                    ? SomewhereParticular.Contains(step.Objective.Type)
                    : AtAPlace.Contains(step.Objective.Type) && step.Maps.Any(m => m.Map == map)))
                .Select(step => (Quest: quest, Step: step, HasSpot: step.Places.Any(p => p.Map == map)
                    || SpotsOf(quest.Id, step.Objective.Id).Any(s => s.Map == map))))
            .OrderBy(found => found.HasSpot)
            .ThenBy(found => found.Step.Maps.Count == 0)
            .ThenBy(found => found.Quest.Name, StringComparer.OrdinalIgnoreCase)
            .Take(MostOffered)
            .Select(found => new SpotStep(
                found.Quest.Id, found.Quest.Name, found.Step.Objective.Id, found.Step.Objective.Text, found.HasSpot)),
    ];

    private IEnumerable<StoredSpot> SpotsOf(string quest, string objective) =>
        Own.Where(spot => spot.QuestId == quest && spot.ObjectiveId == objective);

    private MapDetail? WithSpots(MapDetail? detail)
    {
        if (detail is null || OnMap(detail.Map).ToList() is not { Count: > 0 } spots)
        {
            return detail;
        }

        var placed = spots.Select(spot => spot.ObjectiveId).ToHashSet(StringComparer.Ordinal);
        return detail with
        {
            Pins = [.. detail.Pins, .. spots.Select(AsPin)],
            Unplaced = [.. detail.Unplaced.Where(u => !placed.Contains(u.ObjectiveId))],
        };
    }

    private IReadOnlyList<MapRow> WithSpots(IReadOnlyList<MapRow> rows) =>
        [.. rows.Select(row => row with { PinCount = row.PinCount + OnMap(row.Map).Count() })];

    private IReadOnlyDictionary<string, IReadOnlyList<string>> WithSpots(
        IReadOnlyDictionary<string, IReadOnlyList<string>> pins, string quest)
    {
        var all = new Dictionary<string, IReadOnlyList<string>>(pins, StringComparer.Ordinal);
        foreach (var spot in OnMap(quest: quest))
        {
            all[spot.ObjectiveId] = [.. all.GetValueOrDefault(spot.ObjectiveId) ?? [], SpotPin + spot.Id];
        }

        return all;
    }

    private Pin AsPin(StoredSpot spot)
    {
        var quest = _data.Quests.Find(spot.QuestId);
        var objective = quest?.Objectives.FirstOrDefault(o => o.Id == spot.ObjectiveId);
        return new Pin
        {
            Id = SpotPin + spot.Id,
            Kind = "objective",
            X = spot.X,
            Y = spot.Y,
            Z = spot.Z,
            Title = quest?.Name ?? Find(spot.QuestId)?.Name ?? UnknownName,
            Subtitle = objective?.Text ?? Extras.StepText(spot.QuestId, spot.ObjectiveId),
            QuestId = spot.QuestId,
            ObjectiveId = spot.ObjectiveId,
            ObjectiveType = objective?.Type,
            Mine = true,
        };
    }

    private GuideSpot AsSpot(StoredSpot spot) => new(
        spot.Id, spot.Map, spot.X, spot.Y, spot.Z,
        _data.Maps.Find(spot.Map) is { } map ? GuideBuilder.FloorName(map, spot.X, spot.Y, spot.Z) : null,
        true);

    // A quest the data does not know: its steps are what Tasks screenshots showed of it.
    private Guide FromScreens(string id)
    {
        var steps = ScreenSteps.For(id, ScreenReads, _log, _names).Select(step =>
        {
            // the newer of the player's tick and the screenshot's, as for a quest of the data
            var tick = _ticks.GetValueOrDefault((id, step.Id));
            return new GuideStep
            {
                ObjectiveId = step.Id,
                Type = "other",
                Text = step.Text,
                Done = tick is null || (step.SeenAt > tick.At && (step.Done || tick.Done)) ? step.Done : tick.Done,
                Spots = [.. SpotsOf(id, step.Id).Select(AsSpot)],
                Note = NoteOf(id, step.Id),
                Pictures = PicturesOf(id, step.Id),
                Source = GuideSource.Screenshot,
            };
        }).ToList();
        var likely = Extras.Likely(id);
        return Guide(id, steps, steps.Count == 0
            ? "tarkov.dev does not list this quest. Open it on the game's Tasks screen and take a screenshot, and its objectives show here."
                + (likely.Count == 0 ? "" : $" Going by what you have finished, it may be {string.Join(" or ", likely)}: "
                    + "give it its name on the Quests screen and the steps from player guides show here.")
            : "tarkov.dev does not list this quest: these steps were read from your Tasks screenshot, without places or items.");
    }

    // A quest the data does not have yet, in our words from player guides; what a Tasks screenshot showed of
    // it follows.
    private Guide FromGuides(string id, ExtraQuests.Quest extra)
    {
        var finished = _log.Quests.GetValueOrDefault(id)?.Status == QuestStatus.Complete;
        var read = FromScreens(id).Steps;
        var steps = extra.Steps.Select(step =>
        {
            var stepId = extra.StepId(step);
            return new GuideStep
            {
                ObjectiveId = stepId,
                Type = "other",
                Text = step.Text,
                Done = _ticks.TryGetValue((id, stepId), out var tick) ? tick.Done : finished,
                Maps = [.. step.Maps.Select(MapOf)],
                Spots = [.. SpotsOf(id, stepId).Select(AsSpot)],
                Note = NoteOf(id, stepId),
                Pictures = PicturesOf(id, stepId),
                Source = GuideSource.Guides,
                Confirmed = step.Confirmed,
            };
        }).Concat(read).ToList();
        var guide = Guide(id, steps, "tarkov.dev does not list this quest yet: these steps are in our own words, "
            + "from player guides, and the map has no pins for them."
            + (read.Count == 0 ? "" : " What your Tasks screenshot showed follows them."));
        return extra.Note is { } note ? guide with { Tips = [new Tip(note, extra.Confirmed), .. guide.Tips] } : guide;
    }

    private Guide Guide(string id, IReadOnlyList<GuideStep> steps, string? missing) =>
        new(id, steps, [], [], [], NoteOf(id, null), PicturesOf(id, null), missing) { Tips = GuideTips.For(id, null) };

    // a null step is the quest as a whole
    private string? NoteOf(string quest, string? objective) => Notes
        .Where(n => Kept(n.Mode, n.Account) && n.QuestId == quest && n.ObjectiveId == (objective ?? string.Empty))
        .OrderByDescending(n => n.Account.Length)
        .Select(n => n.Text)
        .FirstOrDefault();

    private IReadOnlyList<Picture> PicturesOf(string quest, string? objective) =>
    [
        .. Pictures.Where(p => Kept(p.Mode, p.Account) && p.QuestId == quest && p.ObjectiveId == (objective ?? string.Empty))
            .Select(p => new Picture(p.Id, PictureAddress.Kept(p.Id), p.TakenAt)),
    ];

    private GuideStep Step(Quest quest, QuestStatus status, GuideStepData data)
    {
        var state = State(quest, status, data.Objective, null);
        return new GuideStep
        {
            ObjectiveId = state.Id,
            Type = state.Type,
            Text = state.Text,
            Optional = state.Optional,
            Done = state.Done,
            Count = state.Count,
            Target = state.Target,
            FoundInRaid = state.FoundInRaid,
            Maps = data.Maps,
            Spots =
            [
                .. data.Places.Select(p => new GuideSpot(null, p.Map, p.X, p.Y, p.Z, p.Floor, false)),
                .. SpotsOf(quest.Id, state.Id).Select(AsSpot),
            ],
            Bring = data.Bring,
            Items = data.Items,
            AnyItem = state.AnyItem,
            Keys = data.Keys,
            KeyGroups = data.KeyGroups,
            Tips = GuideTips.For(quest.Id, state.Id),
            Conditions = state.Conditions,
            Build = state.Build,
            Note = NoteOf(quest.Id, state.Id),
            Pictures = PicturesOf(quest.Id, state.Id),
        };
    }
}
