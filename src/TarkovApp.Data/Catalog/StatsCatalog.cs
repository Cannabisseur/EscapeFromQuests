using TarkovApp.Data.Catalog;

namespace TarkovApp.Data;

/// <summary>An achievement's name and rarity ("common", "rare", "legendary", "seasonal"), as tarkov.dev gives them.</summary>
public sealed record AchievementInfo(string Name, string? Rarity);

/// <summary>A character level. <see cref="Progress"/> is the way to the next one, 0 to 1; null at the top level.</summary>
public sealed record LevelInfo(int Level, double? Progress);

/// <summary>The level table and the achievement and skill names, for an imported profile.</summary>
public sealed class StatsCatalog
{
    // _totals[i] is the experience that level i + 1 starts at
    private readonly long[] _totals;
    private readonly Dictionary<string, AchievementInfo> _achievements;
    private readonly Dictionary<string, string> _skills;

    private StatsCatalog(long[] totals, Dictionary<string, AchievementInfo> achievements, Dictionary<string, string> skills)
    {
        _totals = totals;
        _achievements = achievements;
        _skills = skills;
    }

    internal static StatsCatalog None { get; } = new([], [], []);

    /// <summary>Whether the data lists the skills; without it a profile's skill ids are all there is.</summary>
    public bool ListsSkills => _skills.Count > 0;

    /// <summary>Null without a level table.</summary>
    public LevelInfo? Level(long experience)
    {
        if (_totals.Length == 0)
        {
            return null;
        }

        var level = 1;
        while (level < _totals.Length && _totals[level] <= experience)
        {
            level++;
        }

        if (level == _totals.Length)
        {
            return new LevelInfo(level, null);
        }

        var from = _totals[level - 1];
        var span = _totals[level] - from;
        return new LevelInfo(level, span > 0 ? Math.Clamp((experience - from) / (double)span, 0, 1) : 0);
    }

    public AchievementInfo? Achievement(string id) => _achievements.GetValueOrDefault(id);

    public string? SkillName(string id) => _skills.GetValueOrDefault(id);

    internal static StatsCatalog Build(RawData raw)
    {
        // the table gives what each level asks for: the totals are their sums
        var totals = new List<long>();
        long total = 0;
        foreach (var row in (raw.Items?.PlayerLevels ?? []).Where(r => r is { Level: not null, Exp: >= 0 }).OrderBy(r => r.Level))
        {
            total += (long)row.Exp!.Value;
            totals.Add(total);
        }

        var achievements = new Dictionary<string, AchievementInfo>(StringComparer.Ordinal);
        foreach (var (id, achievement) in raw.Tasks.Achievements ?? [])
        {
            if (Words.Find(raw.TasksEn, achievement?.Name) is { } name)
            {
                achievements[id] = new AchievementInfo(name, achievement!.NormalizedRarity);
            }
        }

        var skills = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var skill in raw.Items?.Skills ?? [])
        {
            if (skill?.Id is { } id)
            {
                skills[id] = Words.Find(raw.ItemsEn, skill.Name) ?? Words.Prettify(id);
            }
        }

        return new StatsCatalog([.. totals], achievements, skills);
    }
}
