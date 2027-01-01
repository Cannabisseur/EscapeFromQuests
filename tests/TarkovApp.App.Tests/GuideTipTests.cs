using System.Text.Json;
using System.Text.RegularExpressions;

namespace TarkovApp.App.Tests;

/// <summary>Needs the downloaded quest data; skipped without it.</summary>
public sealed class QuestDataFactAttribute : FactAttribute
{
    public QuestDataFactAttribute()
    {
        if (!File.Exists(Path.Combine(SavedData.Folder, "tasks_pve.json")))
        {
            Skip = "no quest data on this machine";
        }
    }
}

/// <summary>The tips of every file in Guides\tips, checked one by one.</summary>
public sealed partial class GuideTipTests
{
    [GeneratedRegex("^[0-9a-f]{24}$")]
    private static partial Regex Id();

    [GeneratedRegex(@"(^|\.)(fandom|wikia)\.(com|nocookie\.net)$", RegexOptions.IgnoreCase)]
    private static partial Regex Fandom();

    // Read from the files themselves: a missing mark would otherwise pass for "no".
    private static IEnumerable<(string Where, JsonElement Tip)> Tips()
    {
        foreach (var file in GuideTips.Files)
        {
            using var stream = GuideTips.Open(file);
            using var json = JsonDocument.Parse(stream);
            var number = 0;
            foreach (var tip in json.RootElement.GetProperty("tips").EnumerateArray())
            {
                yield return ($"{file}, tip {++number}", tip.Clone());
            }
        }
    }

    private static string? Text(JsonElement tip, string name) =>
        tip.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    [Fact]
    public void Every_tip_is_short_marked_and_sourced_and_none_comes_from_fandom()
    {
        var problems = new List<string>();
        var seen = new Dictionary<(string?, string?, string), string>();
        foreach (var (where, tip) in Tips())
        {
            void Check(bool ok, string problem)
            {
                if (!ok)
                {
                    problems.Add($"{where}: {problem}");
                }
            }

            var quest = Text(tip, "quest");
            var objective = Text(tip, "objective");
            var text = Text(tip, "text")?.Trim() ?? "";
            Check(quest is not null && Id().IsMatch(quest), "no quest id");
            Check(objective is null || Id().IsMatch(objective), $"not a step id: {objective}");
            Check(text.Length is >= 10 and <= 220, $"{text.Length} characters: {text}");
            Check(tip.TryGetProperty("checked", out var tried) && tried.ValueKind is JsonValueKind.True or JsonValueKind.False,
                "\"checked\" is not true or false");

            var sources = tip.TryGetProperty("sources", out var list) && list.ValueKind == JsonValueKind.Array
                ? list.EnumerateArray().Select(s => s.GetString() ?? "").ToList()
                : [];
            Check(sources.Count > 0, "no source");
            foreach (var source in sources)
            {
                // "fandom.com" anywhere also covers an archived copy of one of its pages
                Check(Uri.TryCreate(source, UriKind.Absolute, out var address) && address.Scheme == Uri.UriSchemeHttps
                    && !Fandom().IsMatch(address.Host) && !source.Contains("fandom.com", StringComparison.OrdinalIgnoreCase),
                    $"source {source}");
            }

            var words = string.Join(' ', text.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (!seen.TryAdd((quest, objective, words), where))
            {
                problems.Add($"{where}: the same text as {seen[(quest, objective, words)]}");
            }
        }

        Assert.Contains("missing-places.json", GuideTips.Files);
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [QuestDataFact]
    public void Every_tip_is_on_a_quest_and_step_the_data_has()
    {
        var steps = new Dictionary<string, HashSet<string>>();
        foreach (var file in Directory.EnumerateFiles(SavedData.Folder, "tasks_*.json")
            .Where(path => !Path.GetFileName(path).StartsWith("tasks_en", StringComparison.Ordinal)))
        {
            using var json = JsonDocument.Parse(File.ReadAllBytes(file));
            foreach (var task in json.RootElement.GetProperty("data").GetProperty("tasks").EnumerateObject())
            {
                if (!steps.TryGetValue(task.Name, out var own))
                {
                    steps[task.Name] = own = [];
                }

                own.UnionWith(task.Value.GetProperty("objectives").EnumerateArray().Select(o => o.GetProperty("id").GetString()!));
            }
        }

        var problems = new List<string>();
        foreach (var (where, tip) in Tips())
        {
            var quest = Text(tip, "quest") ?? "";
            var objective = Text(tip, "objective");
            if (!steps.TryGetValue(quest, out var own))
            {
                problems.Add($"{where}: no quest {quest}");
            }
            else if (objective is not null && !own.Contains(objective))
            {
                problems.Add($"{where}: quest {quest} has no step {objective}");
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void Tips_belong_to_a_step_or_to_the_whole_quest()
    {
        const string Vessel = "69e5583240c3e6c8ba0edbd5";
        var whole = GuideTips.Read("missing-places.json").Where(t => t.Quest == Vessel && t.Objective is null).ToList();

        Assert.Equal(2, whole.Count);
        Assert.All(whole, tip => Assert.Contains(GuideTips.For(Vessel, null), shown => shown.Text == tip.Text));
        Assert.Contains(GuideTips.For(Vessel, "69e5594c6dd4d9e12fa3de0d"), tip => tip.Text.Contains("pinboard"));
        Assert.DoesNotContain(GuideTips.For(Vessel, "69e5593e3f425636f1d762d9"), tip => whole.Any(w => w.Text == tip.Text));
        Assert.Empty(GuideTips.For(Q.Delivery, null));
    }
}
