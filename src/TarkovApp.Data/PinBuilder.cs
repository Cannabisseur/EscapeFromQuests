namespace TarkovApp.Data;

/// <summary>
/// Pins and unplaced objectives for a set of quests, leaving out finished objectives.
/// <para>
/// A pin of kind "objective" is an exact position from the data. Extracts, transits and the BTR's stops are always drawn; an extract
/// that an objective names is linked to it. Boss spawn areas and key doors are added as help for objectives that
/// have no exact position, and those objectives stay in the unplaced list. An exit, door or boss area that several
/// quests need has a pin for each of them.
/// </para>
/// <para>
/// Unplaced holds in-raid objectives only: first those tied to the map, then those that can be done on any map
/// (their hint starts with "Any map"; they do not count towards a map's active objectives).
/// </para>
/// </summary>
public sealed class PinBuilder
{
    /// <summary>A point farther than this outside a map's bounds is an error in the data and is not drawn.</summary>
    public const double FarOutsideBounds = 50;

    private readonly QuestCatalog _quests;
    private readonly MapCatalog _maps;
    private readonly ItemCatalog _items;

    internal PinBuilder(QuestCatalog quests, MapCatalog maps, ItemCatalog items)
    {
        _quests = quests;
        _maps = maps;
        _items = items;
    }

    /// <summary>Pins and unplaced objectives of one map. Empty for an unknown map.</summary>
    public MapPins Build(string map, IEnumerable<string> questIds, IEnumerable<string>? doneObjectiveIds = null)
    {
        if (_maps.Find(map) is not { } info)
        {
            return new MapPins([], []);
        }

        var result = Collect(info, Selected(questIds), Done(doneObjectiveIds));
        return new MapPins(result.Pins, result.Unplaced);
    }

    /// <summary>The contract's MapDetail, or null for an unknown map. A variant name gives its base map.</summary>
    public MapDetail? Detail(string map, IEnumerable<string> questIds, IEnumerable<string>? doneObjectiveIds = null)
    {
        if (_maps.Find(map) is not { } info)
        {
            return null;
        }

        var result = Collect(info, Selected(questIds), Done(doneObjectiveIds));
        return new MapDetail(info.Map, info.Name, info.Projection, info.Floors, info.Labels, result.Pins, result.Unplaced);
    }

    /// <summary>One row per map: unfinished in-raid objectives tied to it and pins that belong to a quest.</summary>
    public IReadOnlyList<MapRow> Rows(IEnumerable<string> questIds, IEnumerable<string>? doneObjectiveIds = null)
    {
        var quests = Selected(questIds);
        var done = Done(doneObjectiveIds);
        return _maps.All
            .Select(map =>
            {
                var result = Collect(map, quests, done);
                return new MapRow(
                    map.Map, map.Name, map.Drawable, result.Active, result.Pins.Count(pin => pin.QuestId is not null));
            })
            .ToList();
    }

    /// <summary>The pin ids of each objective of a quest, over all maps (the contract's Objective.pinIds).</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> ObjectivePinIds(
        string questId, IEnumerable<string>? doneObjectiveIds = null)
    {
        var quests = Selected([questId]);
        var done = Done(doneObjectiveIds);
        var all = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var map in _maps.All)
        {
            foreach (var (objective, ids) in Collect(map, quests, done).ObjectivePins)
            {
                if (!all.TryGetValue(objective, out var list))
                {
                    all[objective] = list = [];
                }

                list.AddRange(ids);
            }
        }

        return all.ToDictionary(entry => entry.Key, entry => (IReadOnlyList<string>)entry.Value, StringComparer.Ordinal);
    }

    /// <summary>How many pins a quest has over all maps (the contract's QuestRow.pinCount).</summary>
    public int PinCount(string questId, IEnumerable<string>? doneObjectiveIds = null)
    {
        var quests = Selected([questId]);
        var done = Done(doneObjectiveIds);
        return _maps.All.Sum(map => Collect(map, quests, done).Pins.Count(pin => pin.QuestId is not null));
    }

    private static HashSet<string> Done(IEnumerable<string>? objectiveIds) =>
        new(objectiveIds ?? [], StringComparer.Ordinal);

    private List<Quest> Selected(IEnumerable<string> questIds) => questIds
        .Distinct(StringComparer.Ordinal)
        .Select(_quests.Find)
        .OfType<Quest>()
        .OrderBy(quest => quest.Name, StringComparer.OrdinalIgnoreCase)
        .ThenBy(quest => quest.Id, StringComparer.Ordinal)
        .ToList();

    private static bool Visible(MapInfo map, double x, double z) =>
        MapProjection.OutsideBounds(map.Projection, x, z) <= FarOutsideBounds;

    private Result Collect(MapInfo map, List<Quest> quests, HashSet<string> done)
    {
        var pins = new PinSet();
        var unplaced = new List<UnplacedObjective>();
        var anywhere = new List<UnplacedObjective>();
        var objectivePins = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var active = 0;

        if (map.Drawable)
        {
            foreach (var extract in map.Extracts.Where(e => Visible(map, e.Position.X, e.Position.Z)))
            {
                pins.Add(ExtractPin(map, extract));
            }

            foreach (var transit in map.Transits.Where(t => Visible(map, t.Position.X, t.Position.Z)))
            {
                pins.Add(TransitPin(map, transit));
            }

            foreach (var (stop, index) in map.BtrStops.Select((stop, index) => (stop, index)))
            {
                if (Visible(map, stop.Position.X, stop.Position.Z))
                {
                    pins.Add(StopPin(map, stop, index));
                }
            }
        }

        foreach (var quest in quests)
        {
            var onThisMap = new List<string>();
            foreach (var objective in quest.Objectives)
            {
                if (!objective.InRaid || done.Contains(objective.Id))
                {
                    continue;
                }

                var anyMap = objective.Maps.Count == 0;
                var here = objective.Maps.Contains(map.Map);
                if (!here && !anyMap)
                {
                    continue;
                }

                if (here)
                {
                    onThisMap.Add(objective.Id);
                    active++;
                }

                var ids = new List<string>();
                bool exact = false, named = false, boss = false, door = false;
                if (map.Drawable)
                {
                    var index = 0;
                    foreach (var position in objective.Positions.Where(p => p.Map == map.Map && Visible(map, p.X, p.Z)))
                    {
                        var id = $"objective:{map.Map}:{objective.Id}:{index++}";
                        pins.Add(ObjectivePin(id, quest, objective, position));
                        ids.Add(id);
                        exact = true;
                    }

                    if (here && objective.ExitKey is { } exit)
                    {
                        foreach (var id in ExitPinIds(map, exit).Where(pins.Contains))
                        {
                            ids.Add(pins.Use(id, quest, objective));
                            named = true;
                        }
                    }

                    if (objective.Type == "shoot")
                    {
                        for (var number = 0; number < map.Bosses.Count; number++)
                        {
                            var area = map.Bosses[number];
                            if (objective.TargetMobs.Contains(area.Mob) && Visible(map, area.Center.X, area.Center.Z))
                            {
                                var id = $"boss:{map.Map}:{area.Mob}:{number}";
                                pins.Add(BossPin(id, area));
                                ids.Add(pins.Use(id, quest, objective));
                                boss = true;
                            }
                        }
                    }

                    if (here)
                    {
                        foreach (var id in KeyDoors(map, objective.RequiredKeys.SelectMany(group => group), pins))
                        {
                            ids.Add(pins.Use(id, quest, objective));
                            door = true;
                        }
                    }
                }

                if (ids.Count > 0)
                {
                    objectivePins[objective.Id] = ids;
                }

                if (!exact && !named)
                {
                    (anyMap ? anywhere : unplaced).Add(new UnplacedObjective(
                        quest.Id, quest.Name, objective.Id, objective.Text, objective.Type,
                        Hint(map, objective, anyMap, boss, door), anyMap));
                }
            }

            // Keys the quest as a whole needs here, while it still has something to do on this map. Their
            // doors are among the pins of each of those objectives.
            if (map.Drawable && onThisMap.Count > 0)
            {
                var keys = quest.NeededKeys.Where(needed => needed.Map == map.Map).SelectMany(needed => needed.KeyIds);
                foreach (var id in KeyDoors(map, keys, pins))
                {
                    var own = pins.Use(id, quest, null);
                    foreach (var objective in onThisMap)
                    {
                        if (!objectivePins.TryGetValue(objective, out var list))
                        {
                            objectivePins[objective] = list = [];
                        }

                        if (!list.Contains(own))
                        {
                            list.Add(own);
                        }
                    }
                }
            }
        }

        unplaced.AddRange(anywhere);
        return new Result(pins.Finish(), unplaced, objectivePins, active);
    }

    private string Hint(MapInfo map, Objective objective, bool anyMap, bool boss, bool door)
    {
        var parts = new List<string>();
        if (anyMap)
        {
            parts.Add("Any map");
        }

        if (!map.Drawable)
        {
            parts.Add("This map has no drawing");
        }
        else
        {
            var elsewhere = objective.Positions.Select(p => p.Map).Where(name => name != map.Map).Distinct().ToList();
            if (elsewhere.Count > 0)
            {
                parts.Add("Marked on " + string.Join(", ", elsewhere.Select(name => _maps.Find(name)!.Name)));
            }
        }

        if (objective.Conditions is not null)
        {
            parts.Add(objective.Conditions);
        }

        if (boss)
        {
            parts.Add("Boss spawn areas are marked");
        }

        if (door)
        {
            parts.Add("The locked door is marked");
        }

        return parts.Count > 0 ? string.Join(" · ", parts) : "No position in the data";
    }

    /// <summary>The data gives a PMC and a scav exit of one name the same id, so the faction is part of the pin's.</summary>
    private static string ExtractPinId(MapInfo map, MapExtract extract) =>
        extract.Faction is null ? $"extract:{map.Map}:{extract.Id}" : $"extract:{map.Map}:{extract.Id}:{extract.Faction}";

    private static IEnumerable<string> ExitPinIds(MapInfo map, string exit) =>
        map.Extracts.Where(extract => extract.Key == exit).Select(extract => ExtractPinId(map, extract))
            .Concat(map.Transits.Where(transit => transit.Key == exit + "_DESC")
                .Select(transit => $"transit:{map.Map}:{transit.Id}"));

    /// <summary>Adds a pin for every locked door on the map that one of the keys opens, and returns their ids.</summary>
    private List<string> KeyDoors(MapInfo map, IEnumerable<string> keys, PinSet pins)
    {
        var wanted = keys.ToHashSet(StringComparer.Ordinal);
        var ids = new List<string>();
        foreach (var door in map.Locks.Where(l => wanted.Contains(l.KeyId) && Visible(map, l.Position.X, l.Position.Z)))
        {
            var id = $"key:{map.Map}:{door.Id}";
            ids.Add(id);
            pins.Add(new Pin
            {
                Id = id,
                Kind = "key",
                X = door.Position.X,
                Y = door.Position.Y,
                Z = door.Position.Z,
                Title = _items.Get(door.KeyId).Name,
                Subtitle = (door.LockType == "trunk" ? "Locked trunk" : "Locked door")
                    + (door.NeedsPower ? " · needs power" : ""),
            });
        }

        return ids;
    }

    private static Pin ObjectivePin(string id, Quest quest, Objective objective, ObjectivePosition position) => new()
    {
        Id = id,
        Kind = "objective",
        X = position.X,
        Y = position.Y,
        Z = position.Z,
        Top = position.Top,
        Bottom = position.Bottom,
        Outline = position.Outline,
        Title = quest.Name,
        Subtitle = (objective.Optional ? objective.Text + " (optional)" : objective.Text)
            + (position.Radius is { } radius ? $" · Placed by hand, within about {radius:0} m" : ""),
        QuestId = quest.Id,
        ObjectiveId = objective.Id,
        ObjectiveType = objective.Type,
    };

    private static Pin ExtractPin(MapInfo map, MapExtract extract)
    {
        var parts = new List<string>
        {
            extract.Faction switch
            {
                "pmc" => "PMC extract",
                "scav" => "Scav extract",
                "shared" => "Shared extract",
                _ => "Extract",
            },
        };
        if (extract.NeedsSwitch)
        {
            parts.Add("needs a switch");
        }

        if (extract.TransferItem is { } item)
        {
            parts.Add(FormattableString.Invariant($"needs {item.Count} × {item.Name}"));
        }

        return new Pin
        {
            Id = ExtractPinId(map, extract),
            Kind = "extract",
            X = extract.Position.X,
            Y = extract.Position.Y,
            Z = extract.Position.Z,
            Top = extract.Top,
            Bottom = extract.Bottom,
            Outline = extract.Outline,
            Title = extract.Name,
            Subtitle = string.Join(" · ", parts),
            Faction = extract.Faction,
        };
    }

    private static Pin TransitPin(MapInfo map, MapTransit transit) => new()
    {
        Id = $"transit:{map.Map}:{transit.Id}",
        Kind = "transit",
        X = transit.Position.X,
        Y = transit.Position.Y,
        Z = transit.Position.Z,
        Top = transit.Top,
        Bottom = transit.Bottom,
        Outline = transit.Outline,
        Title = transit.Name,
        Subtitle = "Transit",
    };

    private static Pin StopPin(MapInfo map, MapStop stop, int index) => new()
    {
        Id = $"btr:{map.Map}:{index}",
        Kind = "btr",
        X = stop.Position.X,
        Y = stop.Position.Y,
        Z = stop.Position.Z,
        Title = stop.Name,
        Subtitle = "BTR stop",
    };

    private static Pin BossPin(string id, MapBossArea area)
    {
        var text = FormattableString.Invariant($"Spawn area: {area.ZoneName} · {area.Chance:P0} boss chance");
        return new Pin
        {
            Id = id,
            Kind = "boss",
            X = area.Center.X,
            Y = area.Center.Y,
            Z = area.Center.Z,
            Outline = area.Outline,
            Title = area.BossName,
            Subtitle = area.OnlyOn is null ? text : $"{text} · {area.OnlyOn} only",
        };
    }

    private sealed record Result(
        IReadOnlyList<Pin> Pins,
        IReadOnlyList<UnplacedObjective> Unplaced,
        Dictionary<string, List<string>> ObjectivePins,
        int Active);

    /// <summary>
    /// Pins in the order they were added. A place that quests need (an exit, a door, a boss area) comes out
    /// once for each of those quests, so that every quest has its own pin to list and show.
    /// </summary>
    private sealed class PinSet
    {
        private readonly List<Pin> _pins = [];
        private readonly HashSet<string> _ids = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<PinUse>> _uses = new(StringComparer.Ordinal);

        public bool Contains(string id) => _ids.Contains(id);

        /// <summary>Adds a pin unless its id is taken: odd data may cost a pin, never the whole map.</summary>
        public void Add(Pin pin)
        {
            if (_ids.Add(pin.Id))
            {
                _pins.Add(pin);
            }
        }

        /// <summary>
        /// Notes that a quest (and, if known, an objective) needs a place, and returns the id of that quest's
        /// pin there. The id does not depend on which other quests were asked for.
        /// </summary>
        public string Use(string id, Quest quest, Objective? objective)
        {
            if (!_uses.TryGetValue(id, out var uses))
            {
                _uses[id] = uses = [];
            }

            var use = uses.Find(known => known.QuestId == quest.Id);
            if (use is null)
            {
                uses.Add(use = new PinUse(quest.Id, quest.Name));
            }

            use.ObjectiveId ??= objective?.Id;
            use.ObjectiveType ??= objective?.Type;
            return OwnId(id, quest.Id);
        }

        /// <summary>The pins, with a needed place repeated for each quest and naming it.</summary>
        public IReadOnlyList<Pin> Finish()
        {
            var all = new List<Pin>(_pins.Count);
            foreach (var pin in _pins)
            {
                if (!_uses.TryGetValue(pin.Id, out var uses))
                {
                    all.Add(pin);
                    continue;
                }

                all.AddRange(uses.Select(use => pin with
                {
                    Id = OwnId(pin.Id, use.QuestId),
                    QuestId = use.QuestId,
                    ObjectiveId = use.ObjectiveId,
                    ObjectiveType = use.ObjectiveType,
                    Subtitle = pin.Subtitle is null ? $"For {use.QuestName}" : $"{pin.Subtitle} · For {use.QuestName}",
                }));
            }

            return all;
        }

        private static string OwnId(string placeId, string questId) => $"{placeId}:{questId}";

        private sealed class PinUse(string questId, string questName)
        {
            public string QuestId { get; } = questId;
            public string QuestName { get; } = questName;
            public string? ObjectiveId { get; set; }
            public string? ObjectiveType { get; set; }
        }
    }
}
