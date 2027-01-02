namespace TarkovApp.Data;

/// <summary>
/// One open step that needs something taken into a raid on a map: to plant, to mark a place with or to use. Of
/// several <paramref name="Items"/> any will do. <paramref name="FindOn"/> is for a quest item not found yet: the
/// maps it lies on, empty when the data does not say; null when there is nothing to find first.
/// </summary>
public sealed record BringLine(
    string QuestId,
    string QuestName,
    string ObjectiveId,
    string Type,
    string Text,
    int Count,
    bool FoundInRaid,
    bool QuestItem,
    IReadOnlyList<string>? FindOn,
    bool AnyMap,
    IReadOnlyList<Item> Items);

/// <summary>
/// What the quests being done need on one map. The steps are those the map shows (<see cref="PinBuilder"/>); what
/// counts as taken along is as in <see cref="NeededBuilder"/>, and the quest items to be left somewhere besides.
/// A step that counts on more than one map is listed in full for each of them.
/// </summary>
public static class BringBuilder
{
    private const string PlantsQuestItem = "plantQuestItem";

    public static IReadOnlyList<BringLine> Lines(
        IEnumerable<Quest> quests, string map, Func<string, string, ObjectiveMark?> marks)
    {
        ArgumentNullException.ThrowIfNull(quests);
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(marks);

        var lines = new List<BringLine>();
        foreach (var quest in quests)
        {
            foreach (var step in quest.Objectives)
            {
                var questItem = step.Type == PlantsQuestItem;
                var anyMap = step.Maps.Count == 0;
                var left = NeededBuilder.Left(step, marks(quest.Id, step.Id));
                if (step.Optional || left <= 0
                    || !(questItem || NeededBuilder.TakenIntoRaid(step.Type))
                    || !(anyMap || step.Maps.Contains(map)))
                {
                    continue;
                }

                lines.Add(new BringLine(
                    quest.Id, quest.Name, step.Id, step.Type, step.Text, left, step.FoundInRaid, questItem,
                    questItem ? FindOn(quest, step, marks) : null, anyMap,
                    [.. step.Items.Select(item => item with { Count = left })]));
            }
        }

        return lines;
    }

    private static List<string>? FindOn(Quest quest, Objective step, Func<string, string, ObjectiveMark?> marks)
    {
        var items = step.Items.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var finds = quest.Objectives
            .Where(other => other.Type == "findQuestItem" && other.Items.Any(item => items.Contains(item.Id)))
            .Where(other => NeededBuilder.Left(other, marks(quest.Id, other.Id)) > 0)
            .ToList();
        return finds.Count == 0 ? null : [.. finds.SelectMany(find => find.Maps).Distinct(StringComparer.Ordinal)];
    }
}
