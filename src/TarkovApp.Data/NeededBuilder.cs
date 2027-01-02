namespace TarkovApp.Data;

public enum NeededScope
{
    /// <summary>Accepted quests and the next level of every hideout station.</summary>
    Active,

    /// <summary>Every quest that can still be done and every hideout level not yet built.</summary>
    All,
}

/// <summary>A tick set by hand on an objective: done, or how far it has come.</summary>
public sealed record ObjectiveMark(bool Done, int? Count);

/// <summary>What is known about the player, as far as the list of needed items cares.</summary>
public sealed record NeededInput
{
    /// <summary>The state of a quest; <see cref="QuestProgress.NotStarted"/> when nothing says otherwise.</summary>
    public required Func<string, QuestProgress> Quest { get; init; }

    public Func<string, string, ObjectiveMark?> Objective { get; init; } = (_, _) => null;

    /// <summary>"BEAR", "USEC", or null when it is not known.</summary>
    public string? Faction { get; init; }

    /// <summary>The built level of a station, or null when the player never said.</summary>
    public Func<string, int?> HideoutLevel { get; init; } = _ => null;
}

public sealed record QuestRef(string Id, string Name);

/// <summary>
/// One quest or hideout level that needs an item. Completing any quest of <paramref name="NotNeededIf"/> rules this
/// quest out.
/// </summary>
public sealed record NeededSource(
    string Kind, string Id, string Name, int Count, bool FoundInRaid, IReadOnlyList<QuestRef> NotNeededIf);

/// <summary>An item and how many are needed; <paramref name="NeedFir"/> of them must be found in raid.</summary>
public sealed record NeededRow(Item Item, int Need, int NeedFir, IReadOnlyList<NeededSource> Sources);

/// <summary>"Any of these" requirement. <paramref name="List"/> is "items", "intoRaid" or "keys".</summary>
public sealed record NeededChoice(
    string List, string Text, int Count, bool FoundInRaid, IReadOnlyList<Item> Items, NeededSource Source);

public sealed record NeededLists(
    IReadOnlyList<NeededRow> Items,
    IReadOnlyList<NeededChoice> Choices,
    IReadOnlyList<NeededRow> IntoRaid,
    IReadOnlyList<NeededRow> Keys,
    IReadOnlyList<NeededRow> Currency);

/// <summary>
/// What quests and hideout still ask for. Hand-ins count, the matching "find"
/// objectives do not; "any of these" requirements stay rows of their own; things to bring into a raid, keys and money
/// are separate lists. Weapon builds and sales are not counted, and quest items are not stash items.
/// <para>
/// Two quests that cannot both be finished are never added up: an item's need is what the hungriest set of quests
/// that can be done together asks for.
/// </para>
/// </summary>
public static class NeededBuilder
{
    private const string ItemsList = "items";
    private const string IntoRaidList = "intoRaid";
    private const string KeysList = "keys";
    private const string CurrencyList = "currency";
    private const string QuestKind = "quest";
    private const string HideoutKind = "hideout";

    private static readonly HashSet<string> Money = new(StringComparer.Ordinal)
    {
        "5449016a4bdc2d6f028b456f", // roubles
        "5696686a4bdc2da3298b456a", // dollars
        "569668774bdc2da2298b4568", // euros
    };

    public static NeededLists Build(
        IEnumerable<Quest> quests, IEnumerable<HideoutStation> hideout, NeededInput input, NeededScope scope)
    {
        ArgumentNullException.ThrowIfNull(quests);
        ArgumentNullException.ThrowIfNull(hideout);
        ArgumentNullException.ThrowIfNull(input);

        var all = quests.ToList();
        var byId = all.ToDictionary(quest => quest.Id, StringComparer.Ordinal);
        var dead = Unreachable(all, byId, input);
        var candidates = all
            .Where(quest => input.Quest(quest.Id) is QuestProgress.NotStarted or QuestProgress.Active)
            .Where(quest => !dead.Contains(quest.Id) && Mine(quest, input.Faction))
            .ToList();
        var open = scope == NeededScope.All
            ? candidates
            : candidates.Where(quest => input.Quest(quest.Id) == QuestProgress.Active).ToList();

        var entries = new List<Entry>();
        var choices = new List<NeededChoice>();
        foreach (var quest in open)
        {
            AddQuest(quest, input, Source(quest, candidates, input.Faction), entries, choices);
        }

        foreach (var station in hideout)
        {
            AddStation(station, input.HideoutLevel(station.Id) ?? station.StartLevel, scope, entries);
        }

        bool Clash(string first, string second) => Exclude(byId[first], byId[second], input.Faction);

        return new NeededLists(
            Rows(entries, ItemsList, Clash),
            [.. choices.OrderBy(choice => choice.Source.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(choice => choice.Source.Id, StringComparer.Ordinal)],
            Rows(entries, IntoRaidList, Clash),
            Rows(entries, KeysList, Clash),
            Rows(entries, CurrencyList, Clash));
    }

    /// <summary>Whether a step takes its item into a raid: to plant it, to mark a place with it or to use it.</summary>
    internal static bool TakenIntoRaid(string type) => type is "plantItem" or "mark" or "useItem";

    /// <summary>How many a step still asks for; 0 once it is done.</summary>
    internal static int Left(Objective step, ObjectiveMark? mark) =>
        mark?.Done == true ? 0 : Math.Max(0, (step.Target ?? 1) - (mark?.Count ?? 0));

    private static bool Mine(Quest quest, string? faction) =>
        faction is null || quest.Faction == "Any" || quest.Faction == faction;

    /// <summary>Quests not started that can no longer happen: the other side of a branch and what depends on it.</summary>
    private static HashSet<string> Unreachable(List<Quest> quests, Dictionary<string, Quest> byId, NeededInput input)
    {
        var dead = new HashSet<string>(StringComparer.Ordinal);
        bool Done(string id) => input.Quest(id) == QuestProgress.Complete;
        bool Lost(string id) => dead.Contains(id)
            || (input.Quest(id) == QuestProgress.Failed && byId.TryGetValue(id, out var quest) && !quest.Restartable);

        bool added;
        do
        {
            added = false;
            foreach (var quest in quests)
            {
                if (dead.Contains(quest.Id) || input.Quest(quest.Id) != QuestProgress.NotStarted)
                {
                    continue;
                }

                if (quest.FailsWhenComplete.Any(Done)
                    || quest.Rules.Any(rule => rule is { Kind: "quest", QuestId: { } other }
                        && ((rule.Statuses is ["failed"] && Done(other)) || (rule.Statuses is ["complete"] && Lost(other)))))
                {
                    added = dead.Add(quest.Id);
                }
            }
        }
        while (added);

        return dead;
    }

    private static bool NeedsFailed(Quest quest, string other) =>
        quest.Rules.Any(rule => rule.Kind == "quest" && rule.QuestId == other && rule.Statuses is ["failed"]);

    /// <summary>True when the two quests can never both be finished by one character.</summary>
    private static bool Exclude(Quest first, Quest second, string? faction) =>
        first.FailsWhenComplete.Contains(second.Id)
        || second.FailsWhenComplete.Contains(first.Id)
        || NeedsFailed(first, second.Id)
        || NeedsFailed(second, first.Id)
        || (faction is null && first.Faction != "Any" && second.Faction != "Any" && first.Faction != second.Faction);

    private static NeededSource Source(Quest quest, List<Quest> candidates, string? faction)
    {
        // With the faction unknown, both factions' versions of a quest are listed; say which is which.
        var name = faction is null && quest.Faction != "Any" ? $"{quest.Name} ({quest.Faction})" : quest.Name;
        var rivals = candidates
            .Where(other => other.Id != quest.Id
                && (quest.FailsWhenComplete.Contains(other.Id) || NeedsFailed(quest, other.Id)))
            .Select(other => new QuestRef(other.Id, other.Name))
            .OrderBy(other => other.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new NeededSource(QuestKind, quest.Id, name, 0, false, rivals);
    }

    private static void AddQuest(
        Quest quest, NeededInput input, NeededSource source, List<Entry> entries, List<NeededChoice> choices)
    {
        var keys = quest.RequiredKeys.ToDictionary(key => key.Id, StringComparer.Ordinal);
        Item Key(string id) => keys.TryGetValue(id, out var item) ? item : new Item(id, "Unknown item", "?", null);
        var keyChoices = new HashSet<string>(StringComparer.Ordinal);

        void WantKeys(IReadOnlyList<string> group, string text)
        {
            if (group.Count == 1)
            {
                entries.Add(new Entry(KeysList, Key(group[0]), source with { Count = 1 }));
            }
            else if (group.Count > 1 && keyChoices.Add(string.Join(' ', group.Order(StringComparer.Ordinal))))
            {
                choices.Add(new NeededChoice(
                    KeysList, text, 1, false, [.. group.Select(Key)], source with { Count = 1 }));
            }
        }

        foreach (var objective in quest.Objectives)
        {
            var mark = input.Objective(quest.Id, objective.Id);
            if (mark?.Done == true)
            {
                continue;
            }

            foreach (var group in objective.RequiredKeys)
            {
                WantKeys(group, objective.Text);
            }

            var left = Left(objective, mark);
            var list = objective.Type switch
            {
                "giveItem" => ItemsList,
                var type when TakenIntoRaid(type) => IntoRaidList,
                _ => null,
            };
            if (list is null || objective.Optional || left <= 0 || objective.Items.Count == 0)
            {
                continue;
            }

            var wanted = source with { Count = left, FoundInRaid = objective.FoundInRaid };
            if (objective.Items.Count == 1)
            {
                var item = objective.Items[0];
                entries.Add(list == ItemsList && Money.Contains(item.Id)
                    ? new Entry(CurrencyList, item, wanted with { FoundInRaid = false })
                    : new Entry(list, item, wanted));
            }
            else
            {
                choices.Add(new NeededChoice(
                    list, objective.Text, left, objective.FoundInRaid,
                    [.. objective.Items.Select(item => item with { Count = left })], wanted));
            }
        }

        // A key the quest asks for without tying it to an objective.
        var named = quest.Objectives.SelectMany(objective => objective.RequiredKeys.SelectMany(group => group))
            .ToHashSet(StringComparer.Ordinal);
        foreach (var id in quest.NeededKeys.SelectMany(map => map.KeyIds).Where(id => !named.Contains(id)))
        {
            WantKeys([id], "");
        }
    }

    private static void AddStation(HideoutStation station, int built, NeededScope scope, List<Entry> entries)
    {
        var next = station.Levels.Where(level => level.Level > built).OrderBy(level => level.Level);
        foreach (var level in scope == NeededScope.All ? next : next.Take(1))
        {
            foreach (var item in level.Items)
            {
                var money = Money.Contains(item.Id);
                entries.Add(new Entry(
                    money ? CurrencyList : ItemsList,
                    item,
                    new NeededSource(
                        HideoutKind, station.Id, $"{station.Name} level {level.Level}", item.Count,
                        !money && item.FoundInRaid, [])));
            }
        }
    }

    private static List<NeededRow> Rows(List<Entry> entries, string list, Func<string, string, bool> clash) =>
        [.. entries.Where(entry => entry.List == list)
            .GroupBy(entry => entry.Item.Id, StringComparer.Ordinal)
            .Select(group => Row(group.First().Item, list, [.. group.Select(entry => entry.Source)], clash))
            .OrderBy(row => row.Item.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.Item.Id, StringComparer.Ordinal)];

    private static NeededRow Row(Item item, string list, List<NeededSource> needed, Func<string, string, bool> clash)
    {
        // One line per quest or station level and kind of item (found in raid or not).
        var sources = needed
            .GroupBy(source => (source.Kind, source.Id, source.Name, source.FoundInRaid))
            .Select(group => group.First() with { Count = list == KeysList ? 1 : group.Sum(source => source.Count) })
            .OrderBy(source => source.Kind == QuestKind ? 0 : 1)
            .ThenBy(source => source.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(source => source.Id, StringComparer.Ordinal)
            .ToList();

        // A key is used, not handed over: one of each is enough, however many quests want it.
        var need = list == KeysList ? 1 : Total(sources, clash);
        var needFir = list == KeysList ? 0 : Total([.. sources.Where(source => source.FoundInRaid)], clash);
        return new NeededRow(item with { Count = need, FoundInRaid = needFir > 0 }, need, needFir, sources);
    }

    /// <summary>Hideout levels add up; quests add up only as far as they can all be done.</summary>
    private static int Total(List<NeededSource> sources, Func<string, string, bool> clash)
    {
        var quests = sources.Where(source => source.Kind == QuestKind)
            .GroupBy(source => source.Id, StringComparer.Ordinal)
            .Select(group => (Id: group.Key, Count: group.Sum(source => source.Count)))
            .ToList();
        return sources.Where(source => source.Kind != QuestKind).Sum(source => source.Count) + Best(quests, clash);
    }

    /// <summary>The largest sum over quests of which no two exclude each other.</summary>
    private static int Best(List<(string Id, int Count)> quests, Func<string, string, bool> clash)
    {
        if (quests.Count == 0)
        {
            return 0;
        }

        var head = quests[0];
        var rest = quests.GetRange(1, quests.Count - 1);
        var compatible = rest.Where(other => !clash(head.Id, other.Id)).ToList();
        var taken = head.Count + Best(compatible, clash);

        // Leaving the first one out can only pay when it shuts others out.
        return compatible.Count == rest.Count ? taken : Math.Max(taken, Best(rest, clash));
    }

    private sealed record Entry(string List, Item Item, NeededSource Source);
}
