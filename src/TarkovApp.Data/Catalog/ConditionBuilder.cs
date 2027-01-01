using System.Text.Json;
using System.Text.RegularExpressions;
using TarkovApp.Data.Payloads;

namespace TarkovApp.Data.Catalog;

/// <summary>
/// What an objective asks for besides its text: weapons, gear, distance and the rest, and what a weapon build must
/// reach. A condition the step's text already states is left out; one the data gives differently is kept.
/// </summary>
internal sealed class ConditionBuilder(RawData raw, ItemCatalog items)
{
    // The handbook's names of item groups, said as they fit after "one of 5".
    private static readonly Dictionary<string, string> Nouns = new(StringComparer.Ordinal)
    {
        ["Body armor"] = "armor vests",
        ["Headgear"] = "helmets",
        ["Headwear"] = "hats",
        ["Facecovers"] = "face covers",
        ["Eyewear"] = "glasses",
        ["Throwables"] = "grenades",
        ["Special purpose sights"] = "night vision or thermal sights",
        ["Flashhiders & brakes"] = "muzzle devices",
        ["Muzzle adapters"] = "muzzle devices",
    };

    // The dictionary's short words for kinds of weapon parts.
    private static readonly Dictionary<string, string> PartKinds = new(StringComparer.Ordinal)
    {
        ["Silencer"] = "Suppressor",
        ["Comb. tact. device"] = "Combined tactical device",
    };

    // The numbers of a build in the order they are listed.
    private static readonly (string Key, string Name)[] Numbers =
    [
        ("durability", "Durability"),
        ("ergonomics", "Ergonomics"),
        ("recoil", "Total recoil"),
        ("weight", "Weight (kg)"),
        ("effectiveDistance", "Sighting range (m)"),
        ("magazineCapacity", "Magazine size"),
        ("muzzleVelocity", "Muzzle velocity (m/s)"),
        ("accuracy", "Accuracy (MOA)"),
        ("width", "Width (cells)"),
        ("height", "Height (cells)"),
    ];

    private static readonly (string Status, string Word)[] Endings =
    [
        ("ExpBonusSurvived", "Survived"),
        ("ExpBonusRunner", "Run Through"),
        ("marathon Name", "a transit"),
        ("ExpBonusKilled", "Killed"),
        ("ExpBonusMissingInAction", "Missing in action"),
        ("ExpBonusLeft", "left the raid"),
    ];

    /// <param name="text">The step's own text.</param>
    /// <param name="exit">The named extract or transit, as the map shows it.</param>
    public IReadOnlyList<Condition> Checks(ObjectiveDto objective, string text, string? exit)
    {
        var found = new List<Condition>();
        Weapon(found, objective, text);
        Parts(found, objective, text);
        Wear(found, objective, text);
        NotWear(found, objective);
        Distance(found, objective, text);
        Time(found, objective, text);
        Shot(found, objective, text);
        Effects(found, objective, text);
        Exit(found, objective, text, exit);
        if (objective.DogTagLevel > 0 && !Says(text, $"level {objective.DogTagLevel:0}"))
        {
            found.Add(new("dogTag", Invariant($"Dog tags of level {objective.DogTagLevel:0} or higher"), []));
        }

        Durability(found, objective);
        return found;
    }

    public WeaponBuild? Build(ObjectiveDto objective)
    {
        if (objective.Type != "buildWeapon" || objective.Item is null)
        {
            return null;
        }

        var specs = new List<BuildSpec>();
        if (objective.BuildAttributes is { ValueKind: JsonValueKind.Object } attributes)
        {
            var known = Numbers.Select(n => n.Key).ToList();
            foreach (var property in attributes.EnumerateObject().OrderBy(p => (uint)known.IndexOf(p.Name)))
            {
                if (property.Value.ValueKind != JsonValueKind.Object
                    || NumberOf(property.Value, "value") is not { } value)
                {
                    continue;
                }

                var compare = property.Value.TryGetProperty("compareMethod", out var method)
                    ? method.GetString() ?? ">="
                    : ">=";
                // "at least 0" and "durability at most 100" say nothing
                if ((value == 0 && compare == ">=") || (property.Name == "durability" && compare == "<=" && value >= 100))
                {
                    continue;
                }

                var name = Numbers.FirstOrDefault(n => n.Key == property.Name).Name ?? Words.Prettify(property.Name);
                specs.Add(new BuildSpec(name, compare, value));
            }
        }

        return new WeaponBuild(
            items.Get(objective.Item),
            Distinct(objective.ContainsAll ?? []),
            [.. (objective.ContainsCategory ?? [])
                .Select(id => Words.Find(raw.ItemsEn, id + " Name"))
                .OfType<string>()
                .Select(name => PartKinds.GetValueOrDefault(name, name))
                .Distinct()],
            specs);
    }

    private void Weapon(List<Condition> found, ObjectiveDto objective, string text)
    {
        var weapons = Distinct(objective.UsingWeapon ?? []);
        if (weapons.Count > 0 && !AllSaid(text, weapons))
        {
            found.Add(OneOf("weapon", "Weapon", weapons, "weapons"));
        }
    }

    // Groups of parts: one group is enough, and all of a group's parts belong on the weapon.
    private void Parts(List<Condition> found, ObjectiveDto objective, string text)
    {
        var groups = (objective.UsingWeaponMods ?? [])
            .Where(group => group.Count > 0)
            .DistinctBy(group => string.Join(',', group.Order(StringComparer.Ordinal)))
            .Select(Distinct)
            .ToList();
        // a part may be named like its weapon ("AK-12"): the weapon's own mention does not count for it
        var said = Distinct(objective.UsingWeapon ?? []).Aggregate(
            text, (left, weapon) => Word(weapon.ShortName).Replace(left, " ", 1));
        var all = groups.SelectMany(group => group).DistinctBy(item => item.Id).ToList();
        if (all.Count == 0 || AllSaid(said, all))
        {
            return;
        }

        if (groups.All(group => group.Count == 1))
        {
            found.Add(OneOf("mods", "Weapon part", all, "parts"));
            return;
        }

        for (var i = 0; i < groups.Count; i++)
        {
            var names = Join(groups[i].Select(item => item.ShortName).ToList(), "and");
            var lead = groups.Count == 1 ? "Weapon parts, all of them" : $"Weapon parts, set {i + 1} of {groups.Count}";
            found.Add(new("mods", $"{lead}: {names}", groups[i]));
        }
    }

    // Each list entry is a set worn together. Sets for the same places on the body are choices; sets for
    // different places are all needed.
    private void Wear(List<Condition> found, ObjectiveDto objective, string text)
    {
        var sets = (objective.Wearing ?? [])
            .Select(element => element.ValueKind == JsonValueKind.Array
                ? element.EnumerateArray().Select(IdOf).OfType<string>().ToList()
                : IdOf(element) is { } single ? [single] : [])
            .Where(set => set.Count > 0)
            .DistinctBy(set => string.Join(',', set.Order(StringComparer.Ordinal)))
            .Select(Distinct)
            .ToList();
        var all = sets.SelectMany(set => set).DistinctBy(item => item.Id).ToList();
        if (all.Count == 0 || AllSaid(text, all))
        {
            return;
        }

        if (all.Any(item => Place(item) is null))
        {
            // without the item groups there is no telling choices from parts of one outfit
            found.Add(new("wear", sets.Count == 1 ? "Wear: all of these" : "Wear gear from this list, as the step says", all));
            return;
        }

        var buckets = sets
            .GroupBy(set => string.Join('+', set.Select(item => Place(item)!).Distinct().Order(StringComparer.Ordinal)))
            .Select(group => (Places: group.Key.Split('+'), Sets: group.ToList()))
            .ToList();
        var places = buckets.SelectMany(bucket => bucket.Places).ToList();
        if (places.Count != places.Distinct().Count())
        {
            Outfits(found, sets);
            return;
        }

        foreach (var bucket in buckets)
        {
            if (bucket.Sets.All(set => set.Count == 1))
            {
                found.Add(OneOf("wear", "Wear", [.. bucket.Sets.Select(set => set[0]).DistinctBy(item => item.Id)], "pieces"));
                continue;
            }

            // every pairing of the choices for each place: then the places can be listed one by one
            var choices = bucket.Places
                .Select(place => bucket.Sets.SelectMany(set => set).Where(item => Place(item) == place)
                    .DistinctBy(item => item.Id).ToList())
                .ToList();
            if (bucket.Sets.All(set => set.Count == bucket.Places.Length)
                && choices.Aggregate(1, (product, choice) => product * choice.Count) == bucket.Sets.Count)
            {
                found.AddRange(choices.Select(choice => OneOf("wear", "Wear", choice, "pieces")));
            }
            else
            {
                Outfits(found, bucket.Sets);
            }
        }
    }

    private static void Outfits(List<Condition> found, List<List<Item>> sets)
    {
        for (var i = 0; i < sets.Count; i++)
        {
            var lead = sets.Count == 1 ? "Wear: all of these" : $"Wear, outfit {i + 1} of {sets.Count}: all of these";
            found.Add(new("wear", lead, sets[i]));
        }
    }

    private void NotWear(List<Condition> found, ObjectiveDto objective)
    {
        var banned = Distinct((objective.NotWearing ?? []).Select(IdOf).OfType<string>().ToList());
        if (banned.Count == 0)
        {
            return;
        }

        if (banned.Count == 1)
        {
            found.Add(new("notWear", "Do not wear: " + Named(banned[0]), banned));
            return;
        }

        // a few entries of the data are in no group: then the list is named by the commonest ones
        var nouns = NounsOf(banned.Where(item => items.GroupsOf(item.Id).Count > 0).ToList());
        var all = banned.All(item => items.GroupsOf(item.Id).Count > 0);
        var what = all && nouns.Count is > 0 and <= 3 ? Join(nouns, "or")
            : nouns.Count == 0 ? "pieces of gear"
            : $"pieces of gear ({string.Join(", ", nouns.Take(3))} and more)";
        found.Add(new("notWear", $"Do not wear: any of {banned.Count} {what}", banned));
    }

    private static void Distance(List<Condition> found, ObjectiveDto objective, string text)
    {
        if (objective.Distance is not { Value: > 0 } distance
            || Regex.IsMatch(text, Invariant($@"(?<![\d.]){distance.Value}\s*(m\b|met(er|re)s?\b)"), RegexOptions.IgnoreCase))
        {
            return;
        }

        var words = distance.CompareMethod switch
        {
            "<=" => Invariant($"{distance.Value} m or closer"),
            "<" => Invariant($"closer than {distance.Value} m"),
            ">" => Invariant($"more than {distance.Value} m"),
            _ => Invariant($"{distance.Value} m or more"),
        };
        found.Add(new("distance", "Distance: " + words, []));
    }

    private static void Time(List<Condition> found, ObjectiveDto objective, string text)
    {
        if (objective.TimeFromHour is not { } from || objective.TimeUntilHour is not { } until || (from == 0 && until == 0))
        {
            return;
        }

        bool Written(double hour) => Regex.IsMatch(text, Invariant($@"(?<!\d){(hour < 10 ? "0?" : "")}{hour:0}:00"));
        if (!Written(from) || !Written(until))
        {
            found.Add(new("time", Invariant($"Time: {from:00}:00 to {until:00}:00 by the raid's clock"), []));
        }
    }

    // Where the shot has to land, and whether it has to kill.
    private void Shot(List<Condition> found, ObjectiveDto objective, string text)
    {
        if (objective.Type != "shoot")
        {
            return;
        }

        var parts = (objective.BodyParts ?? []).Distinct().ToList();
        if (parts.Count is > 0 and < 7) // all seven is no condition
        {
            var names = parts.Select(part => (Words.Find(raw.TasksEn, part) ?? Words.Prettify(part[(part.LastIndexOf('/') + 1)..]))
                .ToLowerInvariant()).ToList();
            Pair(names, "left arm", "right arm", "arms");
            Pair(names, "left leg", "right leg", "legs");
            if (!names.All(name => BodyWord(name).IsMatch(text)))
            {
                found.Add(new("bodyPart", "Hit: " + Join(names, "or"), []));
            }
        }

        if (objective.ShotType == "hit")
        {
            found.Add(new("bodyPart", "A hit is enough, it need not kill", []));
        }

        static void Pair(List<string> names, string left, string right, string both)
        {
            if (names.Contains(left) && names.Contains(right))
            {
                names[names.IndexOf(left)] = both;
                names.Remove(right);
            }
        }

        static Regex BodyWord(string part) => new(
            part switch
            {
                "head" => @"\bhead(s|shots?)?\b",
                "thorax" => @"\b(thorax|chest)\b",
                "arms" => @"\barms?\b",
                "legs" => @"\blegs?\b",
                _ => $@"\b{Regex.Escape(part)}\b",
            },
            RegexOptions.IgnoreCase);
    }

    private void Effects(List<Condition> found, ObjectiveDto objective, string text)
    {
        Add("You need", objective.PlayerHealthEffect);
        Add("You need", objective.HealthEffect);
        Add("The enemy needs", objective.EnemyHealthEffect);

        void Add(string who, JsonElement? effect)
        {
            if (effect is not { ValueKind: JsonValueKind.Object } value
                || !value.TryGetProperty("effects", out var effects) || effects.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            var seconds = value.TryGetProperty("time", out var time) && time.ValueKind == JsonValueKind.Object
                ? NumberOf(time, "value") ?? 0
                : 0;
            var minutes = Math.Round(seconds / 60);
            var timed = seconds > 0 && !Says(text, Invariant($"{minutes} minutes"));
            var unsaid = new List<string>();
            foreach (var key in effects.EnumerateArray().Select(e => e.GetString()).OfType<string>())
            {
                var name = Words.Find(raw.TasksEn, key) ?? Words.Find(raw.ItemsEn, key) ?? Words.Prettify(key);
                if (timed || !(text.Contains(name, StringComparison.OrdinalIgnoreCase)
                    || text.Contains(key, StringComparison.OrdinalIgnoreCase)))
                {
                    unsaid.Add(name);
                }
            }

            if (unsaid.Count > 0)
            {
                var length = seconds > 0 ? Invariant($" for {minutes} minutes") : "";
                found.Add(new("effect", $"{who} the {Join(unsaid, "and")} effect{length}", []));
            }
        }
    }

    // The named way out and how the raid has to end. The exit is listed even when the text names it: the
    // interface links it to the map.
    private static void Exit(List<Condition> found, ObjectiveDto objective, string text, string? exit)
    {
        var counted = Counted(objective.ExitStatus ?? [], text);
        var words = exit is null
            ? counted is null or "any way out of the raid" ? (counted is null ? null : "Any way out of the raid counts")
                : "Exit status: " + counted
            : counted is null ? "Exit: " + exit
            : $"Exit: {exit} ({counted})";
        if (words is not null)
        {
            found.Add(new("exit", words, []));
        }
    }

    private static string? Counted(IReadOnlyList<string> statuses, string text)
    {
        var words = Endings.Where(ending => statuses.Contains(ending.Status)).Select(ending => ending.Word).ToList();
        if (words.Count == 0)
        {
            return null;
        }

        if (words.Count >= 5 && !words.Contains("a transit") || words.Count == Endings.Length)
        {
            return "any way out of the raid";
        }

        return words switch
        {
            ["a transit"] => text.Contains("transit", StringComparison.OrdinalIgnoreCase) ? null : "a transit to another map",
            ["Survived"] => text.Contains("\"Survived\"", StringComparison.Ordinal) ? null : "Survived only, not Run Through",
            _ => Join(words, "or"),
        };
    }

    private static void Durability(List<Condition> found, ObjectiveDto objective)
    {
        var least = NumberOf(objective.MinDurability) ?? 0;
        var most = NumberOf(objective.MaxDurability) ?? 100;
        var words = (least > 0, most < 100) switch
        {
            (true, true) => Invariant($"{least} to {most}"),
            (true, false) => Invariant($"{least} or more"),
            (false, true) => Invariant($"{most} or less"),
            _ => null,
        };
        if (words is not null)
        {
            found.Add(new("durability", "Durability: " + words, []));
        }
    }

    // A name short enough to read in a line is given in full.
    internal static string Named(Item item) => item.Name.Length <= 40 ? item.Name : item.ShortName;

    // "Weapon: one of 11 bolt-action rifles", or the one thing by name.
    private Condition OneOf(string kind, string lead, List<Item> list, string things) =>
        new(kind,
            list.Count == 1 ? $"{lead}: {Named(list[0])}"
            : $"{lead}: one of {list.Count} {(NounsOf(list) is { Count: > 0 and <= 3 } nouns ? Join(nouns, "or") : things)}",
            list);

    // The groups the items are in, the commonest first; none when one of them is in no known group.
    private List<string> NounsOf(IReadOnlyList<Item> list)
    {
        var nouns = list.Select(item => items.GroupsOf(item.Id) is [var group, ..]
            ? Nouns.GetValueOrDefault(group) ?? group.ToLowerInvariant()
            : null).ToList();
        if (nouns.Contains(null))
        {
            return [];
        }

        if (nouns.Contains("armored rigs") && nouns.Contains("tactical rigs"))
        {
            nouns = [.. nouns.Select(noun => noun is "armored rigs" or "tactical rigs" ? "rigs" : noun)];
        }

        return [.. nouns.GroupBy(noun => noun!).OrderByDescending(group => group.Count()).Select(group => group.Key)];
    }

    // Where on the body an item is worn, as far as its group tells.
    private string? Place(Item item) => items.GroupsOf(item.Id) is [var group, ..]
        ? group switch
        {
            "Body armor" => "torso",
            "Armored rigs" or "Tactical rigs" => "rig",
            "Headgear" or "Headwear" => "head",
            _ => group,
        }
        : null;

    // Variants of one item have names of their own (colours); the same name twice is listed once.
    private List<Item> Distinct(IReadOnlyList<string> ids) =>
        [.. ids.Select(id => items.Get(id)).DistinctBy(item => item.Name)];

    private static bool AllSaid(string text, IReadOnlyList<Item> list) =>
        list.All(item => Says(text, item.ShortName) || Says(text, item.Name));

    // As a word of its own: "MP5" is not in "MP5SD".
    private static bool Says(string text, string words) => words.Length > 1 && Word(words).IsMatch(text);

    private static Regex Word(string words) =>
        new($@"(?<![\p{{L}}\p{{Nd}}]){Regex.Escape(words)}(?![\p{{L}}\p{{Nd}}])", RegexOptions.IgnoreCase);

    internal static string Join(IReadOnlyList<string> words, string last) => words.Count switch
    {
        0 => "",
        1 => words[0],
        _ => $"{string.Join(", ", words.Take(words.Count - 1))} {last} {words[^1]}",
    };

    private static string? IdOf(JsonElement element) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty("id", out var id) ? id.GetString()
        : element.ValueKind == JsonValueKind.String ? element.GetString()
        : null;

    private static double? NumberOf(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) ? NumberOf(value) : null;

    // some numbers of the data are written as strings
    private static double? NumberOf(JsonElement? value) => value switch
    {
        { ValueKind: JsonValueKind.Number } number => number.GetDouble(),
        { ValueKind: JsonValueKind.String } text when double.TryParse(
            text.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => null,
    };

    private static string Invariant(FormattableString text) => FormattableString.Invariant(text);
}
