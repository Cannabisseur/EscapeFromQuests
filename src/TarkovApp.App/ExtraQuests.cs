using System.Text.Json;
using TarkovApp.Core;
using TarkovApp.Data;

namespace TarkovApp.App;

/// <summary>
/// Quests the quest data does not have yet (Guides\extra-quests.json), written in our own words from player
/// guides.
/// </summary>
internal static class ExtraQuests
{
    private const string Resource = "extra-quests.json";

    internal sealed record Source(string Group, string Url, string? Date);

    internal sealed record Step(string Id, string Text, IReadOnlyList<string> Sources, bool Confirmed)
    {
        public IReadOnlyList<string> Maps { get; init; } = [];
    }

    internal sealed record Quest(
        string Key, string Name, string Trader, IReadOnlyList<string> After,
        IReadOnlyList<string> Sources, bool Confirmed, IReadOnlyList<Step> Steps)
    {
        /// <summary>The game's id, where it is certain.</summary>
        public string? Id { get; init; }

        public IReadOnlyList<string> Aliases { get; init; } = [];

        /// <summary>A few words on the quest as a whole.</summary>
        public string? Note { get; init; }

        /// <summary>What finishing it gives, as the guides say.</summary>
        public string? Rewards { get; init; }

        /// <summary>The id the wiki lists it under while it is not in the logs.</summary>
        public string ListId => $"guide:{Key}";

        public bool IsCalled(string name) => Aliases.Prepend(Name).Any(own => Plain(own) == Plain(name));

        /// <summary>The id a step is ticked and marked under.</summary>
        public string StepId(Step step) => $"guide:{Key}:{step.Id}";
    }

    internal sealed record Document(IReadOnlyDictionary<string, Source> Sources, IReadOnlyList<Quest> Quests);

    public static Document Book { get; } = Load();

    private static Document Load()
    {
        using var stream = typeof(ExtraQuests).Assembly.GetManifestResourceStream(Resource)!;
        return JsonSerializer.Deserialize<Document>(stream, Messages.Json)!;
    }

    // names are told apart by their letters and digits alone
    private static string Plain(string name) =>
        new([.. name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant)]);
}

/// <summary>
/// The extra quests as they fit one log. One joins a quest of the logs that the data does not know: by the
/// game's id where the order of its line makes that certain, otherwise by the name the player or a screenshot
/// gave it and by its trader. A quest the data has is the data's.
/// </summary>
internal sealed class ExtraJoin
{
    private readonly Dictionary<string, ExtraQuests.Quest> _matched = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<string>> _likely = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _names;

    private ExtraJoin(IReadOnlyDictionary<string, string> names) => _names = new(names, StringComparer.Ordinal);

    public static ExtraJoin None { get; } = new(new Dictionary<string, string>());

    /// <summary>The names the player gave, and those of the quests joined by their id.</summary>
    public IReadOnlyDictionary<string, string> Names => _names;

    public ExtraQuests.Quest? For(string questId) => _matched.GetValueOrDefault(questId);

    /// <summary>The quests of the logs that have joined the extra quest of this key.</summary>
    public IEnumerable<string> Joined(string key) => _matched.Where(m => m.Value.Key == key).Select(m => m.Key);

    /// <summary>
    /// For a quest without a name: what it may be, going by its trader and the quests finished before it. The
    /// player says which.
    /// </summary>
    public IReadOnlyList<string> Likely(string questId) => _likely.GetValueOrDefault(questId) ?? [];

    public string? StepText(string questId, string objectiveId) =>
        For(questId) is { } quest ? quest.Steps.FirstOrDefault(s => quest.StepId(s) == objectiveId)?.Text : null;

    public static ExtraJoin From(TarkovData data, QuestLog log, IReadOnlyDictionary<string, string> names)
    {
        var join = new ExtraJoin(names);
        var unknown = log.Quests.Values.Where(s => data.Quests.Find(s.QuestId) is null).ToList();
        var finished = new Dictionary<string, QuestState>(StringComparer.Ordinal);
        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (var state in unknown)
        {
            var named = names.GetValueOrDefault(state.QuestId);
            var quest = ExtraQuests.Book.Quests.FirstOrDefault(q => q.Id == state.QuestId)
                ?? ExtraQuests.Book.Quests.FirstOrDefault(
                    q => named is not null && q.Trader == state.TraderId && q.IsCalled(named));
            if (quest is null)
            {
                continue;
            }

            join._matched[state.QuestId] = quest;
            join._names.TryAdd(state.QuestId, quest.Name);
            taken.Add(quest.Key);
            if (state.Status == QuestStatus.Complete)
            {
                finished[quest.Key] = state;
            }
        }

        foreach (var state in unknown.Where(s => !join._names.ContainsKey(s.QuestId)))
        {
            var likely = ExtraQuests.Book.Quests
                .Where(q => q.Id is null && q.Trader == state.TraderId && !taken.Contains(q.Key)
                    && q.After.Count > 0
                    // a status set by hand carries the time of the change, not of the quest
                    && q.After.All(key => finished.TryGetValue(key, out var before)
                        && (before.Source == QuestSource.Manual || before.Since <= state.Since))
                    && !data.Quests.All.Any(known => known.Trader.Id == q.Trader && q.IsCalled(known.Name)))
                .Select(q => q.Name)
                .ToList();
            if (likely.Count > 0)
            {
                join._likely[state.QuestId] = likely;
            }
        }

        return join;
    }
}
