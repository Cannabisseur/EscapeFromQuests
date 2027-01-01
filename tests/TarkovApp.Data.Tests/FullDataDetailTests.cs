using System.Text.RegularExpressions;

namespace TarkovApp.Data.Tests;

/// <summary>The wording of conditions, builds and fail conditions over the real data.</summary>
public sealed partial class FullDataTests
{
    [GeneratedRegex(@"[0-9a-f]{24}|_|[\r\n]|TRANSIT\d|Unknown item|  ")]
    private static partial Regex NotPlain();

    [FullDataFact]
    public void Every_detail_of_the_real_data_reads_as_plain_English()
    {
        var lines = new List<string>();
        foreach (var quest in Data.Quests.All)
        {
            var own = new List<string>();
            foreach (var objective in quest.Objectives)
            {
                foreach (var check in objective.Checks)
                {
                    own.Add($"  {check.Kind}: {check.Text}{Listed(check.Items)}  <<{objective.Text}>>");
                }

                if (objective.Build is { } build)
                {
                    own.Add($"  build: {build.Weapon.Name}; needs{Listed(build.Needs)}; one of each: {string.Join(", ", build.NeedsAnyOf)}; "
                        + string.Join(", ", build.Specs.Select(s => FormattableString.Invariant($"{s.Name} {s.Compare} {s.Value}"))));
                }
            }

            own.AddRange(quest.Fails.Select(line => "  fails: " + line));
            own.AddRange(quest.Closes.Select(name => "  closes: " + name));
            own.AddRange(quest.Rules.Where(r => r.Kind is not ("quest" or "level" or "faction")).Select(r => $"  {r.Kind}: {r.Text}"));
            if (own.Count > 0)
            {
                lines.Add(quest.Name);
                lines.AddRange(own);
            }
        }

        var objectives = Data.Quests.All.SelectMany(q => q.Objectives).ToList();
        Assert.Equal(30, objectives.Count(o => o.Build is not null));
        Assert.Equal(43, Data.Quests.All.Count(q => q.Fails.Count > 0));
        Assert.Equal(39, objectives.Count(o => o.Checks.Any(c => c.Kind == "exit" && c.Text.StartsWith("Exit: ", StringComparison.Ordinal)))); // 23 in the data, 16 from corrections.json
        Assert.DoesNotContain(objectives, o => o.Checks.Any(c => c.Kind == "distance")); // every text names its distance itself since 2027-01-01

        // what the player reads must be words: no ids, keys or broken names
        Assert.All(lines, line => Assert.DoesNotMatch(NotPlain(), line.Split("  <<")[0].Trim()));
        File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "details.txt"), lines);

        static string Listed(IReadOnlyList<Item> items) =>
            items.Count == 0 ? "" : $" [{items.Count}: {string.Join("; ", items.Take(6).Select(i => i.Name))}{(items.Count > 6 ? "; ..." : "")}]";
    }
}
