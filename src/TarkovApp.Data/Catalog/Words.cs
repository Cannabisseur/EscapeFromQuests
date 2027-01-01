using System.Text.RegularExpressions;

namespace TarkovApp.Data.Catalog;

/// <summary>Translation lookup and name cleaning.</summary>
internal static partial class Words
{
    /// <summary>
    /// The English text for a translation key, or null when it is missing, blank, or just the key again
    /// (some dictionaries map an internal name such as "tr_woods_eol_01_DESC" to itself).
    /// </summary>
    public static string? Find(IReadOnlyDictionary<string, string>? dictionary, string? key) =>
        key is not null && dictionary is not null && dictionary.TryGetValue(key, out var text)
        && !string.IsNullOrWhiteSpace(text) && !(text == key && IsInternalName(key))
            ? Clean(text)
            : null;

    /// <summary>Some names hold line breaks ("Black\nDivision").</summary>
    public static string Clean(string text) => Spaces().Replace(text, " ").Trim();

    /// <summary>"btr-driver" to "BTR Driver" and "followerGluharSnipe" to "Follower Gluhar Snipe".</summary>
    public static string Prettify(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Unknown";
        }

        var words = CamelHumps().Replace(name, " ").Split(['-', '_', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Select(word => word is "btr" or "pmc" or "usec"
                ? word.ToUpperInvariant()
                : char.ToUpperInvariant(word[0]) + word[1..]);
        return string.Join(' ', words);
    }

    private static bool IsInternalName(string key) =>
        !key.Any(char.IsWhiteSpace)
        && (key.Contains('_') || (char.IsAsciiLetterLower(key[0]) && key.Any(char.IsAsciiLetterUpper)));

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex("(?<=[a-z])(?=[A-Z])")]
    private static partial Regex CamelHumps();
}
