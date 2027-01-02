using TarkovApp.Core;
using TarkovApp.Data;
using TarkovApp.TaskScreens;

namespace TarkovApp.App;

/// <summary>
/// What a screenshot's names are matched against: every quest of the mode, so that one that is merely
/// not open is not taken for an unknown one, and the quests the player or the list of old names has named.
/// A quest that is not open and shares its name with an open one is left out, or neither could be told.
/// </summary>
internal sealed class KnownScreenQuests
{
    private readonly HashSet<string> _open;
    private readonly HashSet<string> _gone; // taken to be gone from the game or over, and nothing says they are open

    private KnownScreenQuests(HashSet<string> open, HashSet<string> gone, IReadOnlyList<KnownQuest> quests)
    {
        _open = open;
        _gone = gone;
        Quests = quests;
    }

    public IReadOnlyList<KnownQuest> Quests { get; }

    public static KnownScreenQuests From(TarkovData data, QuestLog log, IReadOnlyDictionary<string, string> names)
    {
        var open = log.Quests.Values
            .Where(s => s.Status == QuestStatus.Active)
            .Select(s => s.QuestId)
            .ToHashSet(StringComparer.Ordinal);
        // an old quest whose name the data gives to another one is listed only while it is open: a new event's
        // quests take the names of the last year's
        var taken = data.Quests.All.Select(q => Plain(q.Name)).ToHashSet(StringComparer.Ordinal);
        var named = names.Where(n => data.Quests.Find(n.Key) is null
            && (open.Contains(n.Key) || !OldQuests.Known.ContainsKey(n.Key) || !taken.Contains(Plain(n.Value))));

        // our own words for the steps are not the game's: the lines read are kept as they are
        var all = data.Quests.All
            .Select(q => new KnownQuest(
                q.Id, q.Name, q.FromGuides ? [] : [.. q.Objectives.Select(o => new KnownObjective(o.Id, o.Text))]))
            .Concat(named.Select(n => new KnownQuest(n.Key, n.Value, [])))
            .ToList();
        var openNames = all.Where(q => open.Contains(q.Id)).Select(q => Plain(q.Name)).ToHashSet(StringComparer.Ordinal);
        var gone = data.Quests.All
            .Where(q => q.SetAside)
            .Select(q => q.Id)
            .Concat(names.Keys.Where(id => data.Quests.Find(id) is null && OldQuests.Known.ContainsKey(id)))
            .Where(id => log.Quests.GetValueOrDefault(id)?.Status is null or QuestStatus.Locked)
            .ToHashSet(StringComparer.Ordinal);
        return new KnownScreenQuests(
            open, gone, [.. all.Where(q => open.Contains(q.Id) || !openNames.Contains(Plain(q.Name)))]);
    }

    /// <summary>What of a reading can be used, and in plain words what cannot.</summary>
    public ScreenData Convert(TaskScreenResult result)
    {
        var skipped = result.Skipped.Select(s => new TaskScreenSkipped(s.Text ?? "", Words(s.Reason))).ToList();
        var rows = new List<ScreenRow>();
        foreach (var row in result.Rows)
        {
            var name = row.QuestName ?? row.Name;
            if (row.Match == TextMatch.Unclear)
            {
                skipped.Add(new TaskScreenSkipped(name, "The name could not be told for certain."));
                continue;
            }

            // the game showing a removed or past quest as open is taken at its word
            if (row.QuestId is { } id && !_open.Contains(id) && !(row.Status == ScreenRow.Open && _gone.Contains(id)))
            {
                skipped.Add(new TaskScreenSkipped(
                    name, "The app does not have this as an open quest. If it is one, mark it active on the Quests screen."));
                continue;
            }

            var objectives = new List<TaskScreenObjective>();
            foreach (var line in row.Objectives)
            {
                if (line.Match == TextMatch.Unclear)
                {
                    skipped.Add(new TaskScreenSkipped(line.Text, "It could not be tied to one objective for certain."));
                }
                else
                {
                    objectives.Add(new TaskScreenObjective(line.ObjectiveId, line.Text, line.Done));
                }
            }

            var picture = row.TraderPicture is { } likeness ? System.Convert.ToBase64String(likeness) : null;
            rows.Add(new ScreenRow(row.QuestId, name, row.Percent, objectives, picture, row.Status));
        }

        return new ScreenData(rows, skipped);
    }

    private static string Words(SkipReason reason) => reason switch
    {
        SkipReason.CutOff => "Only part of it was on screen.",
        SkipReason.TextNotRead => "Its text could not be read.",
        SkipReason.ProgressBarNotRead => "Its progress bar could not be measured.",
        SkipReason.TickUnclear => "It could not be told whether it is ticked.",
        SkipReason.QuestRowNotVisible => "The quest it belongs to was not on screen.",
        _ => "Its row could not be made out.",
    };

    private static string Plain(string name) =>
        new([.. name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant)]);
}
