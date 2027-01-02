using TarkovApp.Core;
using TarkovApp.Data;

namespace TarkovApp.App;

/// <summary>
/// One mode's quests and maps as the contract shows them: the data joined with what the logs and the
/// player say. Built from a moment's state and never changed, so it needs no lock.
/// </summary>
internal sealed partial class QuestView
{
    private const string UnknownName = "Unknown quest";

    private readonly TarkovData _data;
    private readonly QuestLog _log;
    private readonly IReadOnlyDictionary<string, string> _names;
    private readonly ScreenProgress _screens;
    private readonly Dictionary<(string Quest, string Objective), Tick> _ticks;
    private readonly PlayerFacts _facts;
    private readonly int _levelAtLeast;
    private readonly List<string> _active;
    private readonly HashSet<string> _done;
    private readonly IReadOnlySet<string> _dismissed;

    public QuestView(
        TarkovData data,
        QuestLog log,
        IReadOnlyDictionary<string, string> names,
        ScreenProgress? screens = null,
        IReadOnlySet<string>? dismissed = null)
    {
        _dismissed = dismissed ?? new HashSet<string>();
        _data = data;
        _log = log;
        _names = names;
        _screens = screens ?? ScreenProgress.None;
        _ticks = Merge(log.Objectives, _screens);

        // What the logs prove about the player: the faction of the faction quests seen, and at least
        // the level of the quests started. Loyalty and standing are not in them.
        var seen = log.Quests.Values
            .Where(s => s.Source == QuestSource.Log)
            .Select(s => (s.Status, Quest: data.Quests.Find(s.QuestId)))
            .Where(s => s.Quest is not null)
            .ToList();
        var faction = seen.Select(s => s.Quest!.Faction)
            .Where(f => f is "BEAR" or "USEC")
            .GroupBy(f => f)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .FirstOrDefault();
        _levelAtLeast = seen
            .Where(s => s.Status is QuestStatus.Active or QuestStatus.Complete)
            .Select(s => s.Quest!.MinLevel ?? 1)
            .Append(1) // every character is at least level 1
            .Max();
        _facts = new PlayerFacts { Faction = faction, Quest = Progress };

        _active = [.. log.Quests.Values.Where(s => s.Status == QuestStatus.Active).Select(s => s.QuestId)];
        _done = [.. _ticks.Where(t => t.Value.Done).Select(t => t.Key.Objective)];
    }

    // What is known about one objective, and who said it.
    private sealed record Tick(bool Done, int? Count, string Source, DateTimeOffset At);

    /// <summary>
    /// The newer of the player's tick and the screenshot's wins. A screenshot's "not done" does not
    /// replace a partial count of the player: it agrees with it and says less.
    /// </summary>
    private static Dictionary<(string Quest, string Objective), Tick> Merge(
        IReadOnlyList<ManualObjective> manual, ScreenProgress screens)
    {
        var ticks = manual.ToDictionary(
            o => (o.QuestId, o.ObjectiveId), o => new Tick(o.Done, o.Count, "manual", o.ChangedAt));
        foreach (var (key, screen) in screens.Ticks)
        {
            if (!ticks.TryGetValue(key, out var own) || (screen.At > own.At && (screen.Done || own.Done)))
            {
                ticks[key] = new Tick(screen.Done, null, "screenshot", screen.At);
            }
        }

        return ticks;
    }

    /// <summary>The game's percentage, unless the player has ticked something of the quest since.</summary>
    private GameProgress? Seen(string questId, QuestStatus status) =>
        status == QuestStatus.Active
        && _screens.Percent(questId) is { } seen
        && !_log.Objectives.Any(o => o.QuestId == questId && o.ChangedAt > seen.At)
            ? new GameProgress(seen.Percent, seen.At)
            : null;

    /// <summary>Every quest of the data for this player, and those only the logs know.</summary>
    public IReadOnlyList<QuestRow> Rows()
    {
        var rows = _data.Quests.All
            .Where(Listed)
            .Select(Row)
            .ToList();
        rows.AddRange(_log.Quests.Values
            .Where(s => _data.Quests.Find(s.QuestId) is null)
            .OrderByDescending(s => s.Since)
            .Select(Unknown));
        return rows;
    }

    public QuestRow? Find(string id) =>
        _data.Quests.Find(id) is { } quest ? Row(quest)
        : _log.Quests.TryGetValue(id, out var state) ? Unknown(state)
        : null;

    public QuestDetail? Detail(string id)
    {
        if (_data.Quests.Find(id) is not { } quest)
        {
            return Find(id) is { } unknown
                // the data gives no address; an old quest had a page of its name
                ? new QuestDetail(unknown) { WikiUrl = unknown.OldName ? WikiPolicy.PageOf(unknown.Name) : null }
                : null;
        }

        var row = Row(quest);
        var pins = row.Status == QuestStatus.Active
            ? WithSpots(_data.Pins.ObjectivePinIds(quest.Id, _done), quest.Id)
            : new Dictionary<string, IReadOnlyList<string>>();
        return new QuestDetail(row)
        {
            Description = quest.Description,
            ImageUrl = quest.ImageUrl,
            WikiUrl = quest.WikiUrl,
            // in the order of the guide's steps, so that both number them alike
            Objectives = [.. GuideBuilder.Ordered(quest, _data.Maps).Select(o => State(quest, row.Status, o, pins.GetValueOrDefault(o.Id)))],
            Requirements = Requirements(quest),
            RequiredKeys = quest.RequiredKeys,
            StartItems = quest.StartItems,
            Rewards = [.. quest.Rewards.Select(Translate)],
            Unlocks = Unlocks(quest.Id),
            Fails = quest.Fails,
            Closes = quest.Closes,
            Restartable = quest.Restartable,
            OtherMode = quest.OtherMode,
        };
    }

    /// <summary>
    /// Quests that were probably finished although the logs hold no message about it: the logs show a
    /// quest that can only be taken after them, directly or further up its chain.
    /// </summary>
    public IReadOnlyList<Suggestion> Suggestions()
    {
        var found = new Dictionary<string, Suggestion>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<(Quest Quest, QuestState Proof, Quest ProofQuest, bool Direct)>();

        // newest first, so that the reason names the freshest proof
        foreach (var state in _log.Quests.Values.Where(s => s.Source == QuestSource.Log).OrderByDescending(s => s.Since))
        {
            if (_data.Quests.Find(state.QuestId) is { } quest)
            {
                queue.Enqueue((quest, state, quest, true));
            }
        }

        while (queue.TryDequeue(out var next))
        {
            // only a rule that asks for exactly "complete" proves it was finished
            foreach (var rule in next.Quest.Rules.Where(r => r.Kind == "quest" && r.Statuses is ["complete"]))
            {
                if (_data.Quests.Find(rule.QuestId) is not { } earlier || !visited.Add(earlier.Id))
                {
                    continue;
                }

                queue.Enqueue((earlier, next.Proof, next.ProofQuest, false));
                var known = _log.Quests.GetValueOrDefault(earlier.Id);
                if (earlier.SetAside
                    || known is { Source: QuestSource.Manual } or { Status: QuestStatus.Complete or QuestStatus.Failed })
                {
                    continue;
                }

                var happened = next.Proof.Status switch
                {
                    QuestStatus.Complete => "is already finished",
                    QuestStatus.Failed => "has already failed",
                    _ => "has already started",
                };
                found[earlier.Id] = new Suggestion(
                    earlier.Id,
                    earlier.Name,
                    next.Direct
                        ? $"\"{next.ProofQuest.Name}\" needs this one finished, and {happened}."
                        : $"It comes before \"{next.ProofQuest.Name}\", which {happened}.");
            }
        }

        return [.. found.Values.Where(s => !_dismissed.Contains(s.Id)).OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)];
    }

    public IReadOnlyList<MapRow> Maps() => WithSpots(_data.Pins.Rows(_active, _done));

    /// <summary>Null for a map the data does not have.</summary>
    public MapDetail? Map(string name) => WithSpots(_data.Pins.Detail(name, _active, _done));

    /// <summary>What the steps open on a map need taken there; null for a map the data does not have.</summary>
    public IReadOnlyList<BringLine>? Bring(string name) => _data.Maps.Find(name) is { } map
        ? BringBuilder.Lines(
            _active.Select(_data.Quests.Find).OfType<Quest>().OrderBy(quest => quest.Name, StringComparer.OrdinalIgnoreCase),
            map.Map, Mark)
        : null;

    private ObjectiveMark? Mark(string quest, string objective) =>
        _ticks.TryGetValue((quest, objective), out var tick) ? new ObjectiveMark(tick.Done, tick.Count) : null;

    private QuestRow Row(Quest quest)
    {
        var state = _log.Quests.GetValueOrDefault(quest.Id);
        // the contract has no "unknown": available is only claimed when every rule is met
        var status = state?.Status
            ?? (TarkovApp.Data.Requirements.Availability(Requirements(quest)) == QuestAvailability.Available
                ? QuestStatus.Available
                : QuestStatus.Locked);
        // a quest that is probably gone from the game is never offered, not even when set by hand
        if (quest.SetAside && status == QuestStatus.Available)
        {
            status = QuestStatus.Locked;
        }

        var main = quest.Objectives.Where(o => !o.Optional).ToList();
        return new QuestRow
        {
            Id = quest.Id,
            Name = quest.Name,
            Known = true,
            Group = quest.Group,
            Trader = quest.Trader,
            Type = TypeName(quest.Type),
            LoyaltyLevel = quest.LoyaltyLevel,
            MinLevel = quest.MinLevel,
            Maps = quest.Maps,
            Status = status,
            Source = state?.Source ?? QuestSource.None,
            Since = state?.Since,
            ObjectivesDone = main.Count(o => IsDone(quest.Id, status, o)),
            ObjectivesTotal = main.Count,
            PinCount = status == QuestStatus.Active ? _data.Pins.PinCount(quest.Id, _done) + OnMap(quest: quest.Id).Count() : 0,
            Removed = quest.Removed,
            EventOver = quest.EventOver && !Running(state),
            EventEndUnknown = quest.EventEndUnknown,
            FromGuides = quest.FromGuides,
            GameProgress = Seen(quest.Id, status),
        };
    }

    private QuestRow Unknown(QuestState state)
    {
        var old = OldQuests.Known.GetValueOrDefault(state.QuestId);
        var trader = state.TraderId ?? old?.Trader;
        return new QuestRow
        {
            Id = state.QuestId,
            Name = _names.GetValueOrDefault(state.QuestId) ?? old?.Name ?? UnknownName,
            Known = false,
            OldName = old is not null,
            Removed = old is { Event: false },
            EventOver = old is { Event: true } && !Running(state),
            Trader = _data.FindTrader(trader) ?? new Trader(trader ?? "", "Unknown trader", null),
            Status = state.Status,
            Source = state.Source,
            Since = state.Since,
            GameProgress = Seen(state.QuestId, state.Status),
        };
    }

    // A quest of a past event the game still runs for this player: ScreenProgress.Close leaves only those active
    // that no message or screenshot older than the event's end speaks of.
    private static bool Running(QuestState? state) =>
        state is { Status: QuestStatus.Active, Source: not QuestSource.Manual };

    private bool IsDone(string questId, QuestStatus status, Objective objective) =>
        _ticks.TryGetValue((questId, objective.Id), out var tick)
            ? tick.Done
            : status == QuestStatus.Complete && !objective.Optional;

    private ObjectiveState State(Quest quest, QuestStatus status, Objective objective, IReadOnlyList<string>? pinIds)
    {
        var tick = _ticks.GetValueOrDefault((quest.Id, objective.Id));
        var done = IsDone(quest.Id, status, objective);
        return new ObjectiveState
        {
            Id = objective.Id,
            Type = objective.Type,
            Text = objective.Text,
            Optional = objective.Optional,
            Done = done,
            DoneSource = tick?.Source,
            Count = tick?.Count ?? (done ? objective.Target : null),
            Target = objective.Target,
            FoundInRaid = objective.FoundInRaid,
            Maps = objective.Maps,
            Items = objective.Items,
            AnyItem = objective.AnyItem,
            PinIds = pinIds ?? [],
            Conditions = objective.Checks,
            Build = objective.Build,
        };
    }

    private List<Requirement> Requirements(Quest quest)
    {
        var result = TarkovApp.Data.Requirements.Evaluate(quest, _facts).ToList();
        for (var i = 0; i < result.Count; i++)
        {
            // the level is only known to be at least this: enough to meet a rule, never to fail one
            if (quest.Rules[i].Kind == "level" && quest.Rules[i].Value <= _levelAtLeast)
            {
                result[i] = result[i] with { Met = true };
            }

            if (quest.Rules[i].Counted is { Count: > 0 } counted)
            {
                result[i] = result[i] with
                {
                    Counted = [.. counted
                        .Select(_data.Quests.Find)
                        .OfType<Quest>()
                        .Where(q => !OtherFaction(q))
                        .Select(q => new CountedQuest(q.Id, q.Name, Progress(q.Id) == QuestProgress.Complete))],
                };
            }
        }

        return result;
    }

    private QuestProgress? Progress(string questId) => _log.Quests.GetValueOrDefault(questId)?.Status switch
    {
        QuestStatus.Active => QuestProgress.Active,
        QuestStatus.Complete => QuestProgress.Complete,
        QuestStatus.Failed => QuestProgress.Failed,
        // only the player can say this
        QuestStatus.Available or QuestStatus.Locked => QuestProgress.NotStarted,
        _ => null,
    };

    /// <summary>What the list of needed items has to know about this player.</summary>
    public NeededInput NeededInput(Func<string, int?> hideoutLevel) => new()
    {
        Quest = id => Progress(id) ?? QuestProgress.NotStarted,
        Objective = Mark,
        Faction = _facts.Faction,
        HideoutLevel = hideoutLevel,
    };

    private bool OtherFaction(Quest quest) =>
        quest.Faction != "Any" && _facts.Faction is { } mine && quest.Faction != mine;

    // The interface names these three differently; the contract does not list the values.
    private static string TypeName(string type) => type switch
    {
        "placement" => "plant",
        "extraction" => "extract",
        "completion" => "handover",
        _ => type,
    };

    // The interface marks a reward item as unlocked, not given, by this kind.
    private static Reward Translate(Reward reward) =>
        reward.Kind is "offerUnlock" or "craftUnlock" ? reward with { Kind = "unlock" } : reward;
}
