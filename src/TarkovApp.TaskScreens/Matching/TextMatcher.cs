using System.Text;
using System.Text.RegularExpressions;

namespace TarkovApp.TaskScreens;

/// <summary>What a reading, or two readings of the same thing, could be tied to.</summary>
/// <param name="Text">The reading to report.</param>
/// <param name="Id">The known entry, when matched.</param>
internal sealed record TextResult(
    string Text,
    TextMatch Match,
    string? Id,
    IReadOnlyList<string> CandidateIds,
    double Confidence);

/// <summary>A known name or objective text, prepared for comparing.</summary>
internal sealed record Entry(string Id, string Text)
{
    public string Key { get; } = TextMatcher.Key(Text);
}

/// <summary>
/// Ties recognised text to known texts. Only the small slips text recognition makes are forgiven; a
/// different number is always a different quest, and anything in doubt is reported as unclear.
/// </summary>
internal static partial class TextMatcher
{
    /// <summary>Cost of swapping two characters that look alike.</summary>
    private const double LookAlike = 0.25;

    private static readonly HashSet<(char, char)> LookAlikes = Pairs("il", "i1", "l1", "ij", "o0", "s5", "b8", "z2", "g9", "gq", "uv", "ce", "co");

    /// <summary>
    /// The text reduced to what tells entries apart: lower case letters and digits, with letters read
    /// for digits put right where a number is expected.
    /// </summary>
    public static string Key(string text)
    {
        var key = new StringBuilder();
        var previous = "";
        foreach (var token in Separators().Split(text.Normalize(NormalizationForm.FormKC)))
        {
            var numeric = token.Any(char.IsDigit) || previous.Equals("part", StringComparison.OrdinalIgnoreCase);
            var fixedToken = numeric && (token.Any(char.IsDigit) || token.All(c => "lIi|!OoSsZzBG".Contains(c)))
                ? string.Concat(token.Select(AsDigit))
                : token;
            foreach (var c in fixedToken.Where(char.IsLetterOrDigit))
            {
                key.Append(char.ToLowerInvariant(c));
            }

            previous = token;
        }

        return key.ToString();
    }

    private static char AsDigit(char c) => c switch
    {
        'l' or 'I' or 'i' or '|' or '!' => '1',
        'O' or 'o' => '0',
        'S' or 's' => '5',
        'Z' or 'z' => '2',
        'B' => '8',
        'G' => '6',
        _ => c,
    };

    /// <summary>The numbers in a key, in order.</summary>
    public static string Numbers(string key) => string.Join(',', Digits().Matches(key).Select(m => m.Value));

    /// <summary>Edit distance, with look-alike characters counting for little.</summary>
    public static double Distance(string a, string b) => Math.Min(
        Plain(a, b),
        Plain(a.Replace("rn", "m").Replace("vv", "w"), b.Replace("rn", "m").Replace("vv", "w")));

    private static double Plain(string a, string b)
    {
        var row = new double[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
        {
            row[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            var diagonal = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var swap = a[i - 1] == b[j - 1] ? 0 : LookAlikes.Contains((a[i - 1], b[j - 1])) ? LookAlike : 1;
                var above = row[j];
                row[j] = Math.Min(diagonal + swap, Math.Min(above + 1, row[j - 1] + 1));
                diagonal = above;
            }
        }

        return row[b.Length];
    }

    private static HashSet<(char, char)> Pairs(params string[] pairs) =>
        pairs.SelectMany(p => new[] { (p[0], p[1]), (p[1], p[0]) }).ToHashSet();

    /// <summary>How far a reading may be from an entry of this length and still be it.</summary>
    private static double Allowed(int length) => length switch
    {
        < 6 => LookAlike,
        < 10 => 2 * LookAlike,
        _ => 1,
    };

    /// <summary>Matches one reading of a quest name.</summary>
    public static TextResult Match(string text, IReadOnlyList<Entry> known)
    {
        var key = Key(text);
        if (key.Length == 0)
        {
            return new TextResult(text, TextMatch.Unclear, null, [], 0);
        }

        var numbers = Numbers(key);
        var close = known
            .Where(e => e.Key.Length > 0 && Numbers(e.Key) == numbers)
            .Select(e => (Entry: e, Distance: Distance(key, e.Key)))
            .Where(c => c.Distance <= Math.Max(2, 0.2 * c.Entry.Key.Length) && c.Distance < c.Entry.Key.Length / 2.0)
            .OrderBy(c => c.Distance)
            .ToList();
        return Decide(text, close, distance => distance == 0);
    }

    /// <summary>
    /// Matches an objective line among the objectives of one quest. A few stray characters at either
    /// end are ignored: the icon before the text and the tick after it can be read as letters.
    /// </summary>
    public static TextResult MatchObjective(string text, IReadOnlyList<Entry> objectives)
    {
        var key = Key(Extras().Replace(text, ""));
        if (key.Length == 0)
        {
            return new TextResult(text, TextMatch.Unclear, null, [], 0);
        }

        var close = objectives
            .Select(e => (Entry: e, Key: Key(Extras().Replace(e.Text, ""))))
            .Where(e => e.Key.Length > 0)
            .Select(e => (e.Entry, Distance: Trimmed(key, e.Key)))
            .Where(c => c.Distance <= 0.25 * c.Entry.Key.Length)
            .OrderBy(c => c.Distance)
            .ToList();
        return Decide(text, close, distance => distance == 0);
    }

    private static double Trimmed(string read, string known)
    {
        var numbers = Numbers(known);
        var best = double.MaxValue;
        var slack = known.Length >= 8 ? 3 : 0;
        for (var start = 0; start <= Math.Min(slack, read.Length - 1); start++)
        {
            for (var end = 0; end <= Math.Min(slack, read.Length - start - 1); end++)
            {
                var part = read[start..^end];
                if (Numbers(part) == numbers)
                {
                    best = Math.Min(best, Distance(part, known));
                }
            }
        }

        return best;
    }

    private static TextResult Decide(string text, List<(Entry Entry, double Distance)> close, Func<double, bool> isExact)
    {
        if (close.Count == 0)
        {
            return new TextResult(text, TextMatch.Unknown, null, [], 0.8);
        }

        var best = close[0];
        var rivals = close.Skip(1).Where(c => c.Entry.Id != best.Entry.Id).ToList();
        var exact = isExact(best.Distance);
        var alone = rivals.Count == 0
            || (exact ? rivals[0].Distance > 0 : rivals[0].Distance >= best.Distance + 1);
        if (alone && best.Distance <= Allowed(best.Entry.Key.Length))
        {
            return new TextResult(text, TextMatch.Matched, best.Entry.Id, [], exact ? 0.99 : 0.8);
        }

        return new TextResult(
            text,
            TextMatch.Unclear,
            null,
            close.Where(c => c.Distance <= best.Distance + 1).Select(c => c.Entry.Id).Distinct().ToList(),
            0.3);
    }

    /// <summary>
    /// Settles on one result for two readings of the same name. Text recognition gives no confidence of
    /// its own, so a second look at the same pixels is the only way to notice a misreading.
    /// </summary>
    public static TextResult Combine(string first, string second, IReadOnlyList<Entry> known)
    {
        if (first.Length == 0 || second.Length == 0)
        {
            var only = Match(first.Length > 0 ? first : second, known);
            return only.Match == TextMatch.Matched
                ? only with { Confidence = only.Confidence * 0.85 }
                : Doubtful(only.Text, only);
        }

        var a = Match(first, known);
        var b = Match(second, known);
        var keyA = Key(first);
        var keyB = Key(second);
        if (keyA == keyB)
        {
            return a;
        }

        if (Numbers(keyA) != Numbers(keyB))
        {
            return Doubtful(first, a, b);
        }

        // The readings differ. They still agree on a quest when both lead to it, or when one is exactly
        // its name and the other is only slightly off.
        if (a.Match == TextMatch.Matched && b.Match == TextMatch.Matched)
        {
            return a.Id != b.Id
                ? Doubtful(first, a, b)
                : (a.Confidence >= b.Confidence ? a : b) with { Confidence = 0.9 };
        }

        var (matched, other) = a.Match == TextMatch.Matched ? (a, keyB) : (b, keyA);
        if (matched.Match == TextMatch.Matched
            && matched.Confidence > 0.9
            && Distance(Key(matched.Text), other) <= 2)
        {
            return matched with { Confidence = 0.9 };
        }

        return Doubtful(first, a, b);
    }

    private static TextResult Doubtful(string text, params TextResult[] readings) => new(
        text,
        TextMatch.Unclear,
        null,
        readings.SelectMany(r => r.Id is null ? r.CandidateIds : [r.Id]).Distinct().ToList(),
        0.3);

    [GeneratedRegex(@"[\s\-‐-―−]+")]
    private static partial Regex Separators();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    /// <summary>"(optional)" and counters such as "3/5", which the screen may add to an objective.</summary>
    [GeneratedRegex(@"\(\s*optional\s*\)|\(?\s*\b\d+\s*/\s*\d+\b\s*\)?", RegexOptions.IgnoreCase)]
    private static partial Regex Extras();
}
