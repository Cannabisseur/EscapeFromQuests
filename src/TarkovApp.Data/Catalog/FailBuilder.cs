using TarkovApp.Data.Payloads;

namespace TarkovApp.Data.Catalog;

/// <summary>What fails a quest, in plain words, and which quests are lost by finishing it.</summary>
internal sealed class FailBuilder
{
    private static readonly (string Status, string Word)[] Endings =
    [
        ("ExpBonusSurvived", "extracting"),
        ("ExpBonusRunner", "a Run Through"),
        ("ExpBonusKilled", "dying"),
        ("ExpBonusMissingInAction", "going missing in action"),
        ("ExpBonusLeft", "leaving the raid"),
        ("marathon Name", "taking a transit"),
    ];

    private readonly RawData _raw;
    private readonly MapCatalog _maps;
    private readonly ItemCatalog _items;
    private readonly Dictionary<string, Trader> _traders;
    private readonly Dictionary<string, TaskDto> _tasks;
    private readonly Func<TaskDto, string> _name;

    // quest id -> the quests that fail when it is finished
    private readonly ILookup<string, string> _lost;

    public FailBuilder(
        RawData raw, MapCatalog maps, ItemCatalog items, Dictionary<string, Trader> traders,
        Dictionary<string, TaskDto> tasks, Func<TaskDto, string> name)
    {
        _raw = raw;
        _maps = maps;
        _items = items;
        _traders = traders;
        _tasks = tasks;
        _name = name;
        _lost = tasks.Values
            .SelectMany(task => ExcludedBy(task).Select(other => (Finished: other, Lost: task.Id!)))
            .ToLookup(pair => pair.Finished, pair => pair.Lost, StringComparer.Ordinal);
    }

    /// <summary>The quests whose completion fails this one.</summary>
    public static List<string> ExcludedBy(TaskDto task) => (task.FailConditions ?? [])
        .Where(condition => condition.Type == "taskStatus" && condition.Task is not null && condition.Task != task.Id)
        .Where(condition => condition.Status?.Contains("complete") == true)
        .Select(condition => condition.Task!)
        .Distinct(StringComparer.Ordinal)
        .ToList();

    public IReadOnlyList<string> Fails(TaskDto task)
    {
        var lines = new List<string>();
        var conditions = task.FailConditions ?? [];

        var excluded = ExcludedBy(task).Where(_tasks.ContainsKey).ToList();
        var mutual = excluded.Where(other => ExcludedBy(_tasks[other]).Contains(task.Id!)).ToList();
        if (mutual.Count > 0)
        {
            var names = mutual.Select(other => Quoted(other, task)).Distinct().ToList();
            lines.Add($"Only one of {ConditionBuilder.Join(["this quest", .. names], "and")} can be finished");
        }

        var oneWay = excluded.Except(mutual).ToList();
        if (oneWay.Count > 0)
        {
            lines.Add($"Finishing {Names(oneWay, task, "or")} fails it");
        }

        lines.AddRange(Raids(conditions.Where(c => c.Type == "extract").ToList()));
        lines.AddRange(conditions.Select(condition => Line(task, condition)).OfType<string>());
        return [.. lines.Distinct()];
    }

    /// <summary>Quests lost by finishing this one that do not fail it in turn (those read as "only one of").</summary>
    public IReadOnlyList<string> Closes(TaskDto task)
    {
        var excluded = ExcludedBy(task);
        return [.. _lost[task.Id!].Where(other => !excluded.Contains(other) && _tasks.ContainsKey(other))
            .Select(other => _name(_tasks[other]) == _name(task) ? $"the other quest named {_name(task)}" : _name(_tasks[other]))
            .Distinct()
            .Order(StringComparer.OrdinalIgnoreCase)];
    }

    private string Names(IEnumerable<string> ids, TaskDto self, string last) =>
        ConditionBuilder.Join(ids.Select(id => Quoted(id, self)).Distinct().ToList(), last);

    // quoted, because some names have commas of their own
    private string Quoted(string id, TaskDto self) =>
        _name(_tasks[id]) == _name(self) ? $"the other quest named \"{_name(self)}\"" : $"\"{_name(_tasks[id])}\"";

    // Ways for a raid to end that fail the quest; leaving by a particular exit is gathered into one line.
    private IEnumerable<string> Raids(List<FailConditionDto> conditions)
    {
        foreach (var group in conditions.GroupBy(c => (
            Statuses: string.Join('|', (c.ExitStatus ?? []).Order(StringComparer.Ordinal)),
            Maps: Where(c.Maps),
            Named: !string.IsNullOrWhiteSpace(c.ExitName))))
        {
            var statuses = group.First().ExitStatus ?? [];
            if (group.Key.Named)
            {
                var exits = group.Select(c => _maps.ExitName(c.ExitName, MapsOf(c.Maps)) ?? c.ExitName!.Trim())
                    .Distinct()
                    .ToList();
                var from = MapsOf(group.First().Maps).Select(map => _maps.Find(map)!.Name).ToList();
                var where = from.Count is > 0 and <= 3 ? " from " + ConditionBuilder.Join(from, "or") : "";
                yield return $"Extracting{where} through {ConditionBuilder.Join(exits, "or")}";
                continue;
            }

            var words = Endings.Where(ending => statuses.Contains(ending.Status)).Select(ending => ending.Word).ToList();
            var transit = statuses.Contains("marathon Name");
            var line = words.Count == 5 && !transit ? "Ending the raid any way but a transit before it is done"
                : words.Count == 0 ? "Ending the raid the wrong way"
                : Upper(ConditionBuilder.Join(words, "or"));
            yield return line + group.Key.Maps;
        }
    }

    private string? Line(TaskDto task, FailConditionDto condition) => condition.Type switch
    {
        "taskStatus" or "extract" => null, // said above
        "shoot" => $"{(condition.ShotType == "hit" ? "Hitting" : "Killing")} {Targets(condition)}{Where(condition.Maps)}",
        "traderStanding" => FormattableString.Invariant(
            $"Your {TraderName(condition.Trader)} standing falling to {condition.Value ?? 0} or lower"),
        "useItem" => $"Using {Used(condition)}{Where(condition.Maps)}",
        "plantItem" => $"Placing the {Listed(condition.Items)} in the wrong place{Where(condition.Maps)}",
        // the condition itself says nothing; the step that warns of it does
        "visit" => (task.Objectives ?? [])
            .Select(objective => Words.Find(_raw.TasksEn, objective.Description))
            .Where(text => text?.StartsWith("Failure Condition:", StringComparison.OrdinalIgnoreCase) == true)
            .Select(text => text!["Failure Condition:".Length..].Trim())
            .FirstOrDefault() ?? "Visiting a place the quest forbids",
        _ => "Something the app cannot read yet",
    };

    private string Targets(FailConditionDto condition)
    {
        var keys = condition.TargetNames ?? [];
        var names = keys
            .Select(key => key == "Savage" ? "Scav" : Words.Find(_raw.TasksEn, key) ?? Words.Prettify(key))
            .Distinct()
            .ToList();
        if (names.Count == 0)
        {
            return "anyone";
        }

        return keys.Contains("Savage") && names.Count > 4 ? "any Scav, Scav boss or guard" : ConditionBuilder.Join(names, "or");
    }

    private string Used(FailConditionDto condition)
    {
        var used = condition.UseAny ?? [];
        if (used.Count > 0 && used.All(id => _items.GroupsOf(id).Contains("Medication")))
        {
            return "any medicine or stimulant";
        }

        return used.Count is > 0 and <= 3 ? Listed(used) : $"any of {used.Count} listed items";
    }

    private string Listed(IReadOnlyList<string>? ids) =>
        ids is { Count: > 0 }
            ? ConditionBuilder.Join(ids.Select(id => ConditionBuilder.Named(_items.Get(id))).Distinct().ToList(), "or")
            : "item";

    private string TraderName(string? id) =>
        id is not null && _traders.TryGetValue(id, out var trader) ? trader.Name : "trader";

    private List<string> MapsOf(IReadOnlyList<string>? ids) =>
        [.. (ids ?? []).Select(_maps.BaseOf).OfType<string>().Distinct(StringComparer.Ordinal)];

    // " on Customs", or nothing where the condition holds on many maps.
    private string Where(IReadOnlyList<string>? ids)
    {
        var names = MapsOf(ids).Select(map => _maps.Find(map)!.Name).Order(StringComparer.Ordinal).ToList();
        if (names.Count is 0 or > 3)
        {
            return "";
        }

        var preposition = names[0].StartsWith("The ", StringComparison.Ordinal) ? "in" : "on";
        return $" {preposition} {ConditionBuilder.Join(names, "or")}";
    }

    private static string Upper(string text) => char.ToUpperInvariant(text[0]) + text[1..];
}
