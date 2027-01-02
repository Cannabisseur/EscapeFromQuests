using System.Text.RegularExpressions;

namespace TarkovApp.Data;

/// <summary>A marked place of a step. The floor is named on maps that have several, otherwise null.</summary>
public sealed record GuidePlace(string Map, double X, double Y, double Z, string? Floor);

/// <summary>
/// What the data says about one step of a quest's guide. <paramref name="Bring"/> is carried into a raid for it;
/// <paramref name="Items"/> are what it finds or hands over. One key of each of <paramref name="KeyGroups"/> opens
/// the way.
/// </summary>
public sealed record GuideStepData(
    Objective Objective,
    IReadOnlyList<MapRef> Maps,
    IReadOnlyList<GuidePlace> Places,
    IReadOnlyList<Item> Bring,
    IReadOnlyList<Item> Items,
    IReadOnlyList<Item> Keys,
    IReadOnlyList<IReadOnlyList<Item>> KeyGroups);

/// <summary>"Any of these": <paramref name="List"/> is "bring" or "handIn".</summary>
public sealed record GuideChoice(string List, IReadOnlyList<Item> Items);

/// <summary>What is still to be got together for a quest.</summary>
public sealed record GuideKit(
    IReadOnlyList<Item> Bring,
    IReadOnlyList<Item> HandIn,
    IReadOnlyList<Item> Keys,
    IReadOnlyList<GuideChoice> Choices);

/// <summary>
/// A quest's objectives as the steps of a guide. The data gives no order of its own worth the name and no way
/// there: the steps keep its order, except that a step comes after the one that gets its item, steps that jump
/// between maps are taken one map at a time, and leaving a map comes after what has to be done there.
/// </summary>
public static class GuideBuilder
{
    // What is taken into a raid, as the ITEMS screen counts it (NeededBuilder).
    private static readonly HashSet<string> Brought = new(StringComparer.Ordinal) { "plantItem", "mark", "useItem" };

    // Steps that hand an item over or leave it somewhere: it has to be got first.
    private static readonly HashSet<string> Spends = new(StringComparer.Ordinal)
    {
        "giveItem", "giveQuestItem", "plantItem", "plantQuestItem",
    };

    // Steps that are at one place, which the data either marks or does not.
    private static readonly HashSet<string> Places = new(StringComparer.Ordinal)
    {
        "visit", "plantItem", "plantQuestItem", "mark", "findQuestItem", "useItem",
    };

    public static IReadOnlyList<GuideStepData> Steps(Quest quest, MapCatalog maps, ItemCatalog items)
    {
        ArgumentNullException.ThrowIfNull(quest);
        ArgumentNullException.ThrowIfNull(maps);
        ArgumentNullException.ThrowIfNull(items);
        return [.. Ordered(quest, maps).Select(objective => Step(objective, maps, items))];
    }

    public static IReadOnlyList<Objective> Ordered(Quest quest, MapCatalog maps)
    {
        ArgumentNullException.ThrowIfNull(quest);
        ArgumentNullException.ThrowIfNull(maps);
        var list = ByMap(quest.Objectives, maps);
        AfterGetting(list, quest.StartItems.Select(item => item.Id).ToHashSet(StringComparer.Ordinal));
        return list;
    }

    /// <summary>What the steps that are not done yet still ask to bring, hand in and unlock.</summary>
    public static GuideKit Kit(
        Quest quest, IReadOnlyList<GuideStepData> steps, Func<string, bool> done, ItemCatalog items)
    {
        ArgumentNullException.ThrowIfNull(quest);
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(done);
        ArgumentNullException.ThrowIfNull(items);

        var open = steps.Where(step => !done(step.Objective.Id)).ToList();
        var bring = new List<Item>();
        var handIn = new List<Item>();
        var choices = new List<GuideChoice>();
        foreach (var step in open.Where(step => !step.Objective.Optional))
        {
            var (list, wanted, name) = step.Objective.Type == "giveItem"
                ? (handIn, step.Items, "handIn")
                : (bring, step.Bring, "bring");
            if (wanted.Count == 1)
            {
                list.Add(wanted[0]);
            }
            else if (wanted.Count > 1)
            {
                choices.Add(new GuideChoice(name, wanted));
            }
        }

        var keys = open.SelectMany(step => step.Keys).ToList();

        // A key the quest asks for without tying it to a step.
        var named = quest.Objectives.SelectMany(o => o.RequiredKeys.SelectMany(group => group))
            .ToHashSet(StringComparer.Ordinal);
        if (open.Count > 0)
        {
            keys.AddRange(quest.NeededKeys.SelectMany(map => map.KeyIds)
                .Where(id => !named.Contains(id))
                .Select(id => items.Get(id)));
        }

        return new GuideKit(
            Summed(bring),
            Summed(handIn),
            [.. keys.DistinctBy(key => key.Id)],
            choices);
    }

    /// <summary>What is not known about the quest, in plain words; null when nothing worth saying is missing.</summary>
    /// <param name="saved">Whether the player has saved a spot for a step, which then is not unknown any more.</param>
    /// <param name="guides">The steps and places are of guides, not of the downloaded data.</param>
    public static string? Missing(
        IReadOnlyList<GuideStepData> steps, Func<string, bool> saved, MapCatalog maps, bool guides = false)
    {
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(saved);
        ArgumentNullException.ThrowIfNull(maps);
        if (steps.Count == 0)
        {
            return "The data lists no steps for this quest.";
        }

        var sentences = new List<string>();
        var (who, not, mark) = guides ? ("The guides", "do not", "mark") : ("The data", "does not", "marks");
        var places = steps.Where(step => Places.Contains(step.Objective.Type)).ToList();
        var unmarked = places.Count(step => step.Places.Count == 0 && !saved(step.Objective.Id));
        if (unmarked > 0)
        {
            sentences.Add(
                places.Count == 1 ? $"{who} {not} mark where the place is."
                : unmarked == places.Count ? $"{who} {mark} none of the {places.Count} places."
                : $"{who} {not} mark {unmarked} of the {places.Count} places.");
        }

        var blank = steps.SelectMany(step => step.Maps)
            .Distinct()
            .Where(map => maps.Find(map.Map) is { Drawable: false })
            .Select(map => map.Name)
            .ToList();
        if (blank.Count > 0)
        {
            sentences.Add($"There is no drawing of {string.Join(" or ", blank)} yet.");
        }

        return sentences.Count == 0 ? null : string.Join(' ', sentences);
    }

    // Stable: only steps that are at one map change places among themselves, when they jump back and forth or
    // when an extract or a transit would come before what has to be done on that map. Handing an item over stays
    // where the data has it.
    private static List<Objective> ByMap(IReadOnlyList<Objective> objectives, MapCatalog maps)
    {
        var result = objectives.ToList();
        var at = result.Select(o => o.Type is "giveItem" or "giveQuestItem" ? null : OrderMap(o, maps)).ToList();
        var slots = Enumerable.Range(0, result.Count).Where(i => at[i] is not null).ToList();
        var firstSeen = slots.Select(i => at[i]!).Distinct(StringComparer.Ordinal).ToList();
        var grouped = slots
            .OrderBy(i => firstSeen.IndexOf(at[i]!))
            .ThenBy(i => result[i].Type == "extract")
            .Select(i => result[i])
            .ToList();
        for (var k = 0; k < slots.Count; k++)
        {
            result[slots[k]] = grouped[k];
        }

        return result;
    }

    // The map a step is done on, as far as the order goes: the one the data names, or for a visit the data ties
    // to none, the one its own words name ("... on Streets of Tarkov"). It is not shown as the step's map.
    private static string? OrderMap(Objective objective, MapCatalog maps)
    {
        if (objective.Maps.Count > 0)
        {
            return objective is { InRaid: true, Maps.Count: 1 } ? objective.Maps[0] : null;
        }

        if (objective.Type != "visit")
        {
            return null; // a key found elsewhere must not move behind the door it opens
        }

        var named = maps.All
            .Where(map => Regex.IsMatch(
                objective.Text, $@"\b(?:on|in) {Regex.Escape(map.Name)}(?!\w)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            .ToList();
        return named.Count == 1 ? named[0].Map : null;
    }

    // A step that spends an item which only a later step gets moves to just after that one.
    private static void AfterGetting(List<Objective> list, HashSet<string> given)
    {
        for (var i = 0; i < list.Count; i++)
        {
            var step = list[i];
            if (!Spends.Contains(step.Type))
            {
                continue;
            }

            var wanted = step.Items.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
            bool Gets(Objective other) =>
                other.Type is "findItem" or "findQuestItem" && other.Items.Any(item => wanted.Contains(item.Id));
            if (wanted.Overlaps(given) || list.Take(i).Any(Gets))
            {
                continue;
            }

            var later = list.FindIndex(i + 1, Gets);
            if (later < 0)
            {
                continue;
            }

            list.RemoveAt(i);
            list.Insert(later, step); // the one that gets it is just before this place now
            i--;
        }
    }

    private static GuideStepData Step(Objective objective, MapCatalog maps, ItemCatalog items)
    {
        var carried = Brought.Contains(objective.Type);
        var groups = objective.RequiredKeys
            .Where(group => group.Count > 0)
            .Select(group => (IReadOnlyList<Item>)[.. group.Select(id => items.Get(id))])
            .ToList();
        return new GuideStepData(
            objective,
            [.. objective.Maps.Select(maps.Find).OfType<MapInfo>().Select(map => new MapRef(map.Map, map.Name))],
            Marked(objective, maps),
            carried ? objective.Items : [],
            carried ? [] : objective.Items,
            [.. groups.SelectMany(group => group).DistinctBy(key => key.Id)],
            groups);
    }

    // Where the data puts the step: its own positions, and the exit or transit it names.
    private static List<GuidePlace> Marked(Objective objective, MapCatalog maps)
    {
        var places = new List<GuidePlace>();

        void Add(MapInfo map, double x, double y, double z, double? top, double? bottom)
        {
            // the same rule as the map: a point far outside it is an error in the data
            if (MapProjection.OutsideBounds(map.Projection, x, z) <= PinBuilder.FarOutsideBounds
                && !places.Any(p => p.Map == map.Map && Math.Abs(p.X - x) < 1.5 && Math.Abs(p.Z - z) < 1.5))
            {
                places.Add(new GuidePlace(map.Map, x, y, z, FloorName(map, x, y, z, top, bottom)));
            }
        }

        foreach (var position in objective.Positions)
        {
            if (maps.Find(position.Map) is { } map)
            {
                Add(map, position.X, position.Y, position.Z, position.Top, position.Bottom);
            }
        }

        if (objective.ExitKey is { } exit)
        {
            foreach (var map in objective.Maps.Select(maps.Find).OfType<MapInfo>())
            {
                foreach (var extract in map.Extracts.Where(e => e.Key == exit))
                {
                    Add(map, extract.Position.X, extract.Position.Y, extract.Position.Z, extract.Top, extract.Bottom);
                }

                foreach (var transit in map.Transits.Where(t => t.Key == exit + "_DESC"))
                {
                    Add(map, transit.Position.X, transit.Position.Y, transit.Position.Z, transit.Top, transit.Bottom);
                }
            }
        }

        return places;
    }

    /// <summary>The floor a point is on, by name; null where the map has only one.</summary>
    public static string? FloorName(MapInfo map, double x, double y, double z, double? top = null, double? bottom = null)
    {
        ArgumentNullException.ThrowIfNull(map);
        if (map.Floors.Count < 2)
        {
            return null;
        }

        var upper = map.Floors.Skip(1)
            .Select(floor => (floor.Name, Match: MapFloors.Match(floor, x, y, z, top, bottom)))
            .Where(floor => floor.Match != FloorMatch.None)
            .OrderByDescending(floor => floor.Match)
            .Select(floor => floor.Name)
            .FirstOrDefault();
        return upper ?? map.Floors[0].Name;
    }

    private static List<Item> Summed(List<Item> items) =>
        [.. items.GroupBy(item => (item.Id, item.FoundInRaid))
            .Select(group => group.First() with { Count = group.Sum(item => item.Count) })];
}
