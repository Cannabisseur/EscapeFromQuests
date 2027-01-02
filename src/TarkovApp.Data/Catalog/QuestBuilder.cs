using System.Globalization;
using TarkovApp.Data.Payloads;

namespace TarkovApp.Data.Catalog;

/// <summary>Turns the task payload into quests, with names, items and maps resolved.</summary>
internal sealed class QuestBuilder
{
    /// <summary>Objective types that are not done in a raid.</summary>
    private static readonly HashSet<string> OutOfRaid = new(StringComparer.Ordinal)
    {
        "giveItem", "giveQuestItem", "buildWeapon", "traderLevel", "taskStatus", "sellItem", "skill",
        "globalVariable", "traderStanding", "dialogue",
    };

    /// <summary>A sell objective may accept thousands of items; such a list is a rule, not something to show.</summary>
    private const int LongestSellList = 20;

    private readonly RawData _raw;
    private readonly MapCatalog _maps;
    private readonly ItemCatalog _items;
    private readonly Dictionary<string, Trader> _traders;
    private readonly Dictionary<string, TaskDto> _tasks;
    private readonly ConditionBuilder _conditions;
    private readonly FailBuilder _fails;

    public QuestBuilder(RawData raw, MapCatalog maps, ItemCatalog items, Dictionary<string, Trader> traders)
    {
        _raw = raw;
        _maps = maps;
        _items = items;
        _traders = traders;
        _tasks = (raw.Tasks.Tasks?.Values ?? Enumerable.Empty<TaskDto>())
            .Where(task => task.Id is not null && task.Trader is not null)
            .ToDictionary(task => task.Id!, StringComparer.Ordinal);
        _conditions = new ConditionBuilder(raw, items);
        _fails = new FailBuilder(raw, maps, items, traders, _tasks, QuestName);
    }

    /// <summary>Every trader of the payload, by id.</summary>
    public static Dictionary<string, Trader> Traders(RawData raw) => (raw.Traders?.Values ?? Enumerable.Empty<TraderDto>())
        .Where(trader => trader.Id is not null)
        .ToDictionary(
            trader => trader.Id!,
            trader => new Trader(
                trader.Id!,
                Words.Find(raw.TradersEn, trader.Name) ?? Words.Prettify(trader.NormalizedName),
                UrlPolicy.Image(trader.ImageLink)),
            StringComparer.Ordinal);

    public IEnumerable<Quest> All() => _tasks.Values.Select(Build);

    private Trader TraderOf(string? id) =>
        id is not null && _traders.TryGetValue(id, out var trader) ? trader : new Trader(id ?? "", "Unknown trader", null);

    private string QuestName(TaskDto task) =>
        Words.Find(_raw.TasksEn, task.Name) ?? Words.Prettify(task.NormalizedName);

    private Quest Build(TaskDto task)
    {
        var mainMap = _maps.BaseOf(task.Map);
        var added = _raw.Added.GetValueOrDefault(task.Id!);
        var objectives = (task.Objectives ?? [])
            .Where(objective => objective.Id is not null && objective.Type is not null)
            .Select(objective => Build(objective, mainMap))
            .Select(objective => added is null
                ? objective
                : objective with { Confirmed = added.Confirmed.GetValueOrDefault(objective.Id, true) })
            .ToList();

        var neededKeys = (task.NeededKeys ?? [])
            .Select(needed => (Map: _maps.BaseOf(needed.Map), needed.Keys))
            .Where(needed => needed.Map is not null && needed.Keys is { Count: > 0 })
            .GroupBy(needed => needed.Map!, StringComparer.Ordinal)
            .Select(group => new MapKeys(group.Key, group.SelectMany(needed => needed.Keys!).Distinct().ToList()))
            .ToList();

        var keys = (task.NeededKeys ?? [])
            .SelectMany(needed => needed.Keys ?? [])
            .Concat(objectives.SelectMany(objective => objective.RequiredKeys.SelectMany(group => group)))
            .Distinct(StringComparer.Ordinal)
            .Select(id => _items.Get(id))
            .ToList();

        var mapNames = new[] { mainMap }
            .Concat(objectives.SelectMany(objective => objective.Maps)
                .Distinct()
                .Order(StringComparer.Ordinal))
            .Where(map => map is not null)
            .Distinct(StringComparer.Ordinal)
            .Select(map => new MapRef(map!, _maps.Find(map)!.Name))
            .ToList();

        return new Quest
        {
            Id = task.Id!,
            Name = QuestName(task),
            OtherMode = _raw.Borrowed.GetValueOrDefault(task.Id!),
            Removed = RemovedQuests.Known.ContainsKey(task.Id!),
            FromGuides = added is not null,
            EventOverAsOf = added?.EventOverAsOf,
            EventEndUnknown = added is { EventEndUnknown: true },
            Note = added?.Note,
            NoteChecked = added?.NoteChecked == true,
            Trader = TraderOf(task.Trader),
            Type = TypeOf(objectives),
            LoyaltyLevel = (task.TraderRequirements ?? [])
                .Where(requirement => requirement.RequirementType == "level" && requirement.Trader == task.Trader)
                .Select(requirement => (int?)requirement.Value)
                .FirstOrDefault(),
            MinLevel = task.MinPlayerLevel > 0 ? (int)task.MinPlayerLevel.Value : null,
            Faction = task.FactionName ?? "Any",
            Maps = mapNames,
            MainMap = mainMap,
            ImageUrl = UrlPolicy.Image(task.TaskImageLink),
            WikiUrl = UrlPolicy.Wiki(task.WikiLink),
            Objectives = objectives,
            Rules = Rules(task),
            RequiredKeys = keys,
            NeededKeys = neededKeys,
            StartItems = (task.StartRewards?.Items ?? [])
                .Where(reward => reward.Item is not null)
                .Select(reward => _items.Get(reward.Item!, Whole(reward.Count) ?? 1))
                .ToList(),
            Rewards = Rewards(task),
            Experience = Whole(task.Experience) ?? 0,
            Restartable = task.Restartable,
            FailsWhenComplete = FailBuilder.ExcludedBy(task),
            Fails = _fails.Fails(task),
            Closes = _fails.Closes(task),
        };
    }

    private Objective Build(ObjectiveDto objective, string? mainMap)
    {
        var type = objective.Type!;
        var inRaid = !OutOfRaid.Contains(type);
        var positions = Positions(objective);
        var maps = (objective.Maps ?? [])
            .Select(_maps.BaseOf)
            .Concat(positions.Select(position => position.Map))
            .Where(map => map is not null)
            .Select(map => map!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (maps.Count == 0 && inRaid && mainMap is not null)
        {
            maps.Add(mainMap);
        }

        var count = Whole(objective.Count);
        var items = Items(objective, count ?? 1);
        var exitKey = string.IsNullOrWhiteSpace(objective.ExitName) ? null : objective.ExitName.Trim();
        // as the map shows it; the quests' own dictionary has codes for transits
        var exitName = exitKey is null
            ? null
            : _maps.ExitName(exitKey, maps) ?? Words.Find(_raw.TasksEn, objective.ExitName) ?? exitKey;
        var result = new Objective
        {
            Id = objective.Id!,
            Type = type,
            Text = Words.Find(_raw.TasksEn, objective.Description) ?? "(no description)",
            Optional = objective.Optional,
            Target = count ?? (type is "skill" or "traderLevel" ? Whole(objective.Level) : null),
            FoundInRaid = objective.FoundInRaid == true,
            Maps = maps,
            Items = items,
            AnyItem = items.Count > 1 && type is "findItem" or "giveItem" or "plantItem" or "useItem" or "sellItem",
            InRaid = inRaid,
            Positions = positions,
            TargetMobs = objective.TargetNames ?? [],
            ExitKey = exitKey,
            ExitName = exitName,
            RequiredKeys = (objective.RequiredKeys ?? []).Select(group => (IReadOnlyList<string>)group).ToList(),
        };
        return result with
        {
            Conditions = Conditions(objective, result),
            Checks = _conditions.Checks(objective, result.Text, exitName),
            Build = _conditions.Build(objective),
        };
    }

    private List<ObjectivePosition> Positions(ObjectiveDto objective)
    {
        var positions = new List<ObjectivePosition>();
        foreach (var zone in objective.Zones ?? [])
        {
            if (zone.Position is { } point && _maps.BaseOf(zone.Map) is { } map)
            {
                Add(new(map, point.X, point.Y, point.Z, zone.Top, zone.Bottom, MapCatalog.Outline(zone.Outline), zone.HandRadius));
            }
        }

        foreach (var location in objective.PossibleLocations ?? [])
        {
            if (_maps.BaseOf(location.Map) is not { } map)
            {
                continue;
            }

            foreach (var point in location.Positions ?? [])
            {
                Add(new(map, point.X, point.Y, point.Z));
            }
        }

        return positions;

        // The same spot is often listed once per variant of a map.
        void Add(ObjectivePosition candidate)
        {
            if (!positions.Any(other => other.Map == candidate.Map
                && Math.Abs(other.X - candidate.X) < 1.5
                && Math.Abs(other.Z - candidate.Z) < 1.5
                && Math.Abs(other.Y - candidate.Y) < 2))
            {
                positions.Add(candidate);
            }
        }
    }

    private List<Item> Items(ObjectiveDto objective, int count)
    {
        var fir = objective.FoundInRaid == true;
        IEnumerable<string?> ids = objective.Type switch
        {
            "findItem" or "giveItem" or "plantItem" => (IEnumerable<string?>)(objective.Items ?? []),
            "sellItem" => objective.Items is { Count: <= LongestSellList } few ? few : [],
            "findQuestItem" or "giveQuestItem" or "plantQuestItem" => [objective.QuestItem],
            "mark" => [objective.MarkerItem],
            "useItem" => objective.UseAny ?? [],
            "buildWeapon" => [objective.Item, .. objective.ContainsAll ?? []],
            _ => [],
        };
        return ids.Where(id => id is not null).Select(id => _items.Get(id!, count, fir)).ToList();
    }

    private string? Conditions(ObjectiveDto objective, Objective built)
    {
        var parts = new List<string>();
        switch (built.Type)
        {
            case "shoot":
                var targets = built.TargetMobs
                    .Select(mob => mob == "Any" ? "any target" : Words.Find(_raw.TasksEn, mob) ?? Words.Prettify(mob))
                    .Distinct()
                    .ToList();
                if (targets.Count > 0)
                {
                    parts.Add("Target: " + string.Join(" or ", targets));
                }

                var bodyParts = (objective.BodyParts ?? [])
                    .Select(part => Words.Find(_raw.TasksEn, part) ?? part[(part.LastIndexOf('/') + 1)..])
                    .Distinct()
                    .ToList();
                if (bodyParts.Count > 0)
                {
                    parts.Add("Hit: " + string.Join(", ", bodyParts).ToLowerInvariant());
                }

                if (objective.Distance is { Value: > 0 } distance)
                {
                    parts.Add(Number($"{(distance.CompareMethod == "<=" ? "Within" : "From at least")} {distance.Value} m"));
                }

                if (objective.UsingWeapon is { Count: 1 } single)
                {
                    parts.Add("With " + _items.Get(single[0]).ShortName);
                }
                else if (objective.UsingWeapon is { Count: > 1 } several)
                {
                    parts.Add(Number($"With one of {several.Count} weapons"));
                }

                if (objective.Wearing is { Count: > 0 } || objective.NotWearing is { Count: > 0 })
                {
                    parts.Add("With the listed gear");
                }

                break;

            case "extract":
                if (built.ExitName is not null)
                {
                    parts.Add("Exit: " + built.ExitName);
                }

                if (objective.ExitStatus?.Contains("ExpBonusSurvived") == true)
                {
                    parts.Add("Survive the raid");
                }

                break;

            case "findItem":
                parts.Add(built.FoundInRaid ? "Loot, found in raid" : "Loot");
                break;
        }

        if (objective.TimeFromHour is { } from && objective.TimeUntilHour is { } until && (from != 0 || until != 0))
        {
            parts.Add(Number($"Between {from:00}:00 and {until:00}:00"));
        }

        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    private static string TypeOf(IReadOnlyList<Objective> objectives)
    {
        var main = objectives.Where(objective => !objective.Optional).ToList();
        var types = (main.Count > 0 ? main : [.. objectives]).Select(objective => objective.Type).ToHashSet();
        bool Any(params string[] wanted) => wanted.Any(types.Contains);

        return Any("shoot") ? "elimination"
            : Any("buildWeapon") ? "weaponAssembly"
            : Any("plantItem", "plantQuestItem", "mark", "useItem") ? "placement"
            : Any("findQuestItem", "giveQuestItem") ? "pickup"
            : Any("visit") ? "exploration"
            : Any("extract") ? "extraction"
            : Any("findItem", "giveItem", "sellItem") ? "completion"
            : Any("skill", "experience") ? "skill"
            : Any("traderLevel", "traderStanding") ? "loyalty"
            : "other";
    }

    private List<UnlockRule> Rules(TaskDto task)
    {
        var rules = new List<UnlockRule>();
        if (task.FactionName is { } faction && faction != "Any")
        {
            rules.Add(new UnlockRule { Kind = "faction", Text = faction + " only", Faction = faction });
        }

        if (task.MinPlayerLevel > 0)
        {
            rules.Add(new UnlockRule
            {
                Kind = "level",
                Text = Number($"Reach level {task.MinPlayerLevel}"),
                Value = task.MinPlayerLevel.Value,
            });
        }

        foreach (var requirement in task.TaskRequirements ?? [])
        {
            if (requirement.Task is null)
            {
                continue;
            }

            var statuses = requirement.Status is { Count: > 0 } listed ? listed : ["complete"];
            var verbs = statuses.Select(status => status switch
            {
                "active" => "start",
                "failed" => "fail",
                _ => "complete",
            }).Distinct().ToList();
            var text = string.Join(" or ", verbs);
            var name = _tasks.TryGetValue(requirement.Task, out var earlier) ? QuestName(earlier) : "an earlier quest";
            rules.Add(new UnlockRule
            {
                Kind = "quest",
                Text = $"{char.ToUpperInvariant(text[0])}{text[1..]} {name}",
                QuestId = requirement.Task,
                Statuses = statuses,
            });
        }

        foreach (var requirement in task.TraderRequirements ?? [])
        {
            var trader = TraderOf(requirement.Trader).Name;
            var compare = requirement.CompareMethod ?? ">=";
            var value = requirement.Value ?? 0;
            var loyalty = requirement.RequirementType == "level";
            var amount = compare switch
            {
                ">=" => "at least",
                "<=" => "at most",
                "<" => "below",
                ">" => "above",
                _ => compare,
            };
            rules.Add(new UnlockRule
            {
                Kind = loyalty ? "loyalty" : "standing",
                Text = loyalty
                    ? Number($"{trader} loyalty level {value}")
                    : Number($"{trader} standing {amount} {value}"),
                TraderId = requirement.Trader,
                Compare = compare,
                Value = value,
            });
        }

        foreach (var requirement in task.OtherRequirements ?? [])
        {
            if (requirement.Type is "questPool" or "globalVariable")
            {
                // A count of completed quests of this trader at one loyalty level. The data names the game's
                // counter and, since 2027-01-01 (as "questPool"), the quests that count; the level comes from
                // quest-counters.json.
                var counted = requirement.Quests ?? [];
                var value = requirement.Value ?? 0;
                var counter = QuestCounters.Find(requirement.VariableId, task.Trader);
                rules.Add(new UnlockRule
                {
                    Kind = "questCount",
                    Text = QuestCounters.Text(value, TraderOf(task.Trader).Name, counter, counted.Count),
                    Counted = counted,
                    TraderId = task.Trader,
                    Compare = requirement.CompareMethod ?? ">=",
                    Value = value,
                });
            }
            else if (requirement.Type == "dialogue")
            {
                var traders = (requirement.Traders ?? []).Select(id => TraderOf(id).Name).ToList();
                rules.Add(new UnlockRule
                {
                    Kind = "dialogue",
                    Text = traders.Count > 0 ? "Talk to " + string.Join(" or ", traders) : "Talk to a trader",
                    TraderId = requirement.Traders?.FirstOrDefault(),
                });
            }
            else
            {
                // a kind tarkov.dev added later: said, so that the quest is not taken for open
                rules.Add(new UnlockRule { Kind = "other", Text = "Another condition, which this version of the app does not know" });
            }
        }

        if (task.AvailableDelaySecondsMin >= 60) // a wait of seconds is no wait
        {
            var shortest = TimeSpan.FromSeconds(task.AvailableDelaySecondsMin.Value).TotalHours;
            var longest = TimeSpan.FromSeconds(Math.Max(
                task.AvailableDelaySecondsMin.Value, task.AvailableDelaySecondsMax ?? 0)).TotalHours;
            rules.Add(new UnlockRule
            {
                Kind = "delay",
                Text = longest > shortest
                    ? Number($"Appears {shortest:0.#} to {longest:0.#} hours after its other requirements are met")
                    : Number($"Appears {shortest:0.#} hours after its other requirements are met"),
                Value = task.AvailableDelaySecondsMin.Value,
            });
        }

        // what the data has no place for, such as a game edition: the app cannot check it
        rules.AddRange((task.AddedRequirements ?? []).Select(text => new UnlockRule { Kind = "other", Text = text }));
        return rules;
    }

    private List<Reward> Rewards(TaskDto task)
    {
        var finish = task.FinishRewards;
        var rewards = new List<Reward>();
        if (task.Experience > 0)
        {
            rewards.Add(new Reward("experience", Number($"+{task.Experience:N0} XP")));
        }

        if (finish is null)
        {
            return rewards;
        }

        foreach (var standing in finish.TraderStanding ?? [])
        {
            var change = (standing.Standing ?? 0).ToString("+0.##;-0.##;0", CultureInfo.InvariantCulture);
            rewards.Add(new Reward("standing", $"{TraderOf(standing.Trader).Name} standing {change}"));
        }

        foreach (var reward in finish.Items ?? [])
        {
            if (reward.Item is not null)
            {
                var item = _items.Get(reward.Item, Whole(reward.Count) ?? 1);
                rewards.Add(new Reward("item", item.Count > 1 ? Number($"{item.Count:N0} × {item.Name}") : item.Name, item));
            }
        }

        foreach (var offer in finish.OfferUnlock ?? [])
        {
            if (offer.Item is not null)
            {
                var item = _items.Get(offer.Item);
                rewards.Add(new Reward(
                    "offerUnlock",
                    Number($"Unlocks buying {item.Name} from {TraderOf(offer.Trader).Name} at loyalty level {offer.Level}"),
                    item));
            }
        }

        foreach (var craft in finish.CraftUnlock ?? [])
        {
            if (craft.Item is not null)
            {
                var item = _items.Get(craft.Item, Whole(craft.Count) ?? 1);
                var station = craft.Station is not null && _raw.Hideout?.TryGetValue(craft.Station, out var found) == true
                    ? Words.Find(_raw.HideoutEn, found.Name) ?? Words.Prettify(found.NormalizedName)
                    : "the hideout";
                rewards.Add(new Reward(
                    "craftUnlock", Number($"Unlocks crafting {item.Name} in {station} level {craft.Level}"), item));
            }
        }

        foreach (var skill in finish.SkillLevelReward ?? [])
        {
            rewards.Add(new Reward("skill", Number($"{Words.Clean(skill.Skill ?? "Skill")} +{skill.Level}")));
        }

        foreach (var trader in finish.TraderUnlock ?? [])
        {
            rewards.Add(new Reward("traderUnlock", "Unlocks the trader " + TraderOf(trader).Name));
        }

        foreach (var trader in finish.TraderDialogueUnlock ?? [])
        {
            rewards.Add(new Reward("dialogue", "New dialogue with " + TraderOf(trader).Name));
        }

        foreach (var id in finish.Achievement ?? [])
        {
            var name = _raw.Tasks.Achievements?.GetValueOrDefault(id) is { } achievement
                ? Words.Find(_raw.TasksEn, achievement.Name)
                : null;
            rewards.Add(new Reward("achievement", "Achievement" + (name is null ? "" : ": " + name)));
        }

        foreach (var customization in finish.Customization ?? [])
        {
            // The dictionary has no names for these, so the kind of customization has to do.
            var name = Words.Find(_raw.TasksEn, customization.Name)
                ?? Words.Clean(customization.CustomizationType ?? "item");
            rewards.Add(new Reward("customization", "Customization: " + name));
        }

        if (finish.LocationUnlock is { Count: > 0 })
        {
            rewards.Add(new Reward("location", "Unlocks a location"));
        }

        return rewards;
    }

    private static int? Whole(double? value) => value is { } number ? (int)Math.Round(number) : null;

    private static string Number(FormattableString text) => FormattableString.Invariant(text);
}
