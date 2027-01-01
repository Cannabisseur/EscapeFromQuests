using TarkovApp.Core;
using TarkovApp.Data;

namespace TarkovApp.App;

/// <summary>
/// The quests from player guides that are not in the logs yet. Only the wiki shows them: they are in no list,
/// count or map, and nothing of them can be ticked or kept, which is why <see cref="Find"/> and
/// <see cref="Guide(string)"/> do not know them. Each gives way once a quest of the logs joins it or the data
/// lists it.
/// </summary>
internal sealed partial class QuestView
{
    public NotSeenQuests NotSeen()
    {
        var quests = new List<QuestRow>();
        var replaced = new List<Replaced>();
        foreach (var extra in ExtraQuests.Book.Quests)
        {
            if (Replacement(extra) is { } id)
            {
                replaced.Add(new Replaced(extra.ListId, id));
            }
            else
            {
                quests.Add(NotSeenRow(extra));
            }
        }

        return new NotSeenQuests(quests, replaced);
    }

    /// <summary>The id the wiki shows an extra quest under now.</summary>
    public string ShownAs(ExtraQuests.Quest extra) => Replacement(extra) ?? extra.ListId;

    /// <summary>"quests.get": a "guide:" id answers with the quest that has taken its place, if one has.</summary>
    public QuestDetail? DetailToRead(string id) =>
        Entry(id) is not { } extra ? Detail(id)
        : Replacement(extra) is { } now ? Detail(now)
        : NotSeenDetail(extra);

    /// <summary>"guide.get", likewise. What writes asks <see cref="Guide(string)"/>.</summary>
    public Guide? GuideToRead(string id) =>
        Entry(id) is not { } extra ? Guide(id)
        : Replacement(extra) is { } now ? Guide(now)
        : NotSeenGuide(extra);

    private static ExtraQuests.Quest? Entry(string id) => ExtraQuests.Book.Quests.FirstOrDefault(q => q.ListId == id);

    // The quest in this entry's place: the player's own (an active one before any other), or one the data
    // lists under its name. A quest of the data that is not listed here would leave nothing in its place.
    private string? Replacement(ExtraQuests.Quest extra) =>
        Extras.Joined(extra.Key)
            .OrderByDescending(id => _log.Quests[id].Status == QuestStatus.Active)
            .ThenByDescending(id => _log.Quests[id].Since)
            .FirstOrDefault()
        ?? _data.Quests.All.FirstOrDefault(
            q => (q.Id == extra.Id || (q.Trader.Id == extra.Trader && extra.IsCalled(q.Name))) && Listed(q))?.Id;

    private Trader TraderOf(ExtraQuests.Quest extra) =>
        _data.FindTrader(extra.Trader) ?? new Trader(extra.Trader, "Unknown trader", null);

    private QuestRow NotSeenRow(ExtraQuests.Quest extra) => new()
    {
        Id = extra.ListId,
        Name = extra.Name,
        FromGuides = true,
        Trader = TraderOf(extra),
        Maps = MapsOf(extra),
        Status = QuestStatus.NotSeen,
    };

    private QuestDetail NotSeenDetail(ExtraQuests.Quest extra) => new(NotSeenRow(extra))
    {
        WikiUrl = WikiPolicy.PageOf(extra.Name),
        Requirements = [.. extra.After.Select(Before)],
        Unlocks = [.. ExtraQuests.Book.Quests.Where(q => q.After.Contains(extra.Key)).Select(q => new QuestRef(ShownAs(q), q.Name))],
        Rewards = extra.Rewards is { } rewards ? [new Reward("other", rewards)] : [],
    };

    // the quest before it in its line: met only when the logs or the player say it is finished
    private Requirement Before(string key)
    {
        var earlier = ExtraQuests.Book.Quests.First(q => q.Key == key);
        var id = ShownAs(earlier);
        return new Requirement(
            "quest", $"Complete {earlier.Name}",
            Progress(id) is { } progress ? progress == QuestProgress.Complete : null, id);
    }

    private Guide NotSeenGuide(ExtraQuests.Quest extra)
    {
        var steps = extra.Steps.Select(step => new GuideStep
        {
            ObjectiveId = extra.StepId(step),
            Type = "other",
            Text = step.Text,
            Maps = [.. step.Maps.Select(MapOf)],
            Source = GuideSource.Guides,
            Confirmed = step.Confirmed,
        }).ToList();
        // only a quest with a certain id can be told apart without the player's word
        var joins = extra.Id is not null
            ? "It joins your quest by itself once your logs show it."
            : $"To join it once you have it, choose \"Name it\" on the unknown quest from {TraderOf(extra).Name} and give it this name.";
        return new Guide(extra.ListId, steps, [], [], [], null, [],
            $"From player guides, in our own words. It is not in your logs, so there is nothing to tick. {joins}")
        {
            Tips = extra.Note is { } note ? [new Tip(note, extra.Confirmed)] : [],
        };
    }
}
