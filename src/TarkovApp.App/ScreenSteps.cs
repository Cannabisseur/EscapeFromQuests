using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using TarkovApp.Core;

namespace TarkovApp.App;

/// <summary>An objective of a quest the data does not know, as Tasks screenshots showed it.</summary>
internal sealed record ScreenStep(string Id, string Text, bool Done, DateTimeOffset SeenAt);

/// <summary>
/// The steps of such a quest, put together from the applied screenshots that showed it opened. Text
/// recognition does not always read a line the same way, so readings that differ by a letter or two are
/// one step, and the step keeps the id of its first sighting: what the player keeps on it stays with it.
/// </summary>
internal static partial class ScreenSteps
{
    // The game server's clock, which times the logs, may differ a little from this PC's.
    private static readonly TimeSpan ClockSlack = TimeSpan.FromMinutes(2);

    private sealed class Entry(string id)
    {
        public string Id { get; } = id;

        public string Plain { get; set; } = "";

        public string Text { get; set; } = "";

        public bool Done { get; set; }

        public DateTimeOffset At { get; set; }
    }

    /// <summary>In the order of the newest screenshot; lines only older ones showed keep their place.</summary>
    public static IReadOnlyList<ScreenStep> For(
        string questId, IEnumerable<ScreenRead> reads, QuestLog log, IReadOnlyDictionary<string, string> names)
    {
        var state = log.Quests.GetValueOrDefault(questId);
        var sightings = reads
            .Where(r => r.Stored.State == ScreenRead.Applied
                && r.Stored.Mode == log.Mode
                && (r.Stored.Account.Length == 0 || log.Account is null || r.Stored.Account == log.Account)
                && (log.ResetAt is not { } reset || r.Stored.TakenAt >= reset)
                && (state is not { Source: QuestSource.Log } || r.Stored.TakenAt >= state.Since - ClockSlack))
            .OrderBy(r => r.Stored.TakenAt) // oldest first: ids come from the first sighting
            .Select(r => (r.Stored.TakenAt, Lines: r.Data.Rows
                .Where(row => (row.QuestId ?? ScreenProgress.Named(names, row.Name)) == questId)
                .SelectMany(row => row.Objectives)
                .ToList()));

        var known = new List<Entry>();
        var screens = new List<List<Entry>>();
        foreach (var (at, lines) in sightings)
        {
            var shown = new List<Entry>();
            foreach (var line in lines)
            {
                var plain = Plain(line.Text);
                if (plain.Length == 0)
                {
                    continue;
                }

                // two lines of one screenshot are never the same step
                var entry = known.FirstOrDefault(e => !shown.Contains(e) && Same(e, plain, line.Text));
                if (entry is null)
                {
                    var id = Id(plain);
                    entry = new Entry(known.Any(e => e.Id == id) ? $"{id}-{known.Count}" : id);
                    known.Add(entry);
                }

                (entry.Plain, entry.Text, entry.Done, entry.At) = (plain, line.Text.Trim(), line.Done, at);
                shown.Add(entry);
            }

            if (shown.Count > 0)
            {
                screens.Add(shown);
            }
        }

        if (screens.Count == 0)
        {
            return [];
        }

        var order = new List<Entry>(screens[^1]);
        for (var i = screens.Count - 2; i >= 0; i--)
        {
            var before = -1;
            foreach (var entry in screens[i])
            {
                var at = order.IndexOf(entry);
                if (at < 0)
                {
                    at = before + 1;
                    order.Insert(at, entry);
                }

                before = at;
            }
        }

        return [.. order.Select(e => new ScreenStep(e.Id, e.Text, e.Done, e.At))];
    }

    private static string Plain(string text) =>
        new([.. text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant)]);

    private static string Id(string plain) =>
        "screen:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(plain)).AsSpan(0, 8));

    // The same numbers, and the letters alike but for one in ten: "spot 1" and "spot 2" stay apart.
    private static bool Same(Entry entry, string plain, string text)
    {
        if (entry.Plain == plain)
        {
            return true;
        }

        if (!Numbers(entry.Text).SequenceEqual(Numbers(text)))
        {
            return false;
        }

        var allowed = Math.Min(entry.Plain.Length, plain.Length) / 10;
        return allowed > 0 && Math.Abs(entry.Plain.Length - plain.Length) <= allowed && Distance(entry.Plain, plain) <= allowed;
    }

    // A "1" read inside a word is a letter read wrongly, not a number.
    private static IEnumerable<string> Numbers(string text) => Number().Matches(text).Select(m => m.Value);

    // Letters to change, add or drop to make one text the other.
    private static int Distance(string one, string other)
    {
        var row = Enumerable.Range(0, other.Length + 1).ToArray();
        for (var i = 1; i <= one.Length; i++)
        {
            var diagonal = row[0];
            row[0] = i;
            for (var j = 1; j <= other.Length; j++)
            {
                var kept = diagonal + (one[i - 1] == other[j - 1] ? 0 : 1);
                diagonal = row[j];
                row[j] = Math.Min(kept, Math.Min(row[j], row[j - 1]) + 1);
            }
        }

        return row[other.Length];
    }

    [GeneratedRegex(@"\b[0-9]+\b", RegexOptions.CultureInvariant)]
    private static partial Regex Number();
}
