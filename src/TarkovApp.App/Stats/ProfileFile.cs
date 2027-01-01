using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TarkovApp.App;

/// <summary>The parts of a profile the app keeps. Nothing else of the file is stored.</summary>
internal sealed record ProfileData(
    long Experience,
    string? Side,
    int Prestige,
    long SecondsInGame,
    StatsSide Pmc,
    StatsSide Scav,
    IReadOnlyList<ProfileSkill> Skills,
    IReadOnlyList<ProfileAchievement> Achievements);

internal sealed record ProfileSkill(string Id, double Progress);

/// <param name="At">Unix time in seconds.</param>
internal sealed record ProfileAchievement(string Id, long At);

/// <summary>
/// Reads the file that "Save profile" on a tarkov.dev player page writes. Everything in it is untrusted: only
/// numbers and ids of a known shape are taken, and the nickname is not read at all. It does not say which game
/// mode it is from: tarkov.dev's page keeps that in its address, and "prestigeGameMode" in the file is not it.
/// </summary>
internal static partial class ProfileFile
{
    /// <summary>Far above any real profile file, which is some tens of kilobytes.</summary>
    public const int MaxBytes = 5 * 1024 * 1024;

    private const long MaxNumber = 1_000_000_000_000_000; // "updated" is in milliseconds
    private const int MaxSkills = 300;
    private const int MaxAchievements = 2000;
    private static readonly DateTimeOffset Earliest = new(2015, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private const string SaveAgain = " Open your own page with \"Open my tarkov.dev page\", press \"Save profile\" there and import the new file.";

    private const string NotAProfile = "That is not a tarkov.dev profile file." + SaveAgain;

    /// <summary>The account id of the file, when it was last updated and the parts to keep.</summary>
    /// <exception cref="ContractException">The file is not one, is damaged or is too large.</exception>
    public static (string AccountId, DateTimeOffset Updated, ProfileData Data) Parse(ReadOnlyMemory<byte> bytes, DateTimeOffset now)
    {
        if (bytes.Length > MaxBytes)
        {
            throw TooLarge();
        }

        // a byte order mark, which some editors add when a file is saved again
        if (bytes.Span.StartsWith(Encoding.UTF8.Preamble))
        {
            bytes = bytes[Encoding.UTF8.Preamble.Length..];
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 32 });
        }
        catch (JsonException)
        {
            throw new ContractException("That file is damaged or is not a profile file: it cannot be read." + SaveAgain);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || Whole(root, "aid") is not { } aid || aid <= 0
                || Child(root, "info") is not { } info
                || Whole(info, "experience") is not { } experience
                || Child(root, "pmcStats") is not { } pmc
                || Child(root, "scavStats") is not { } scav)
            {
                throw new ContractException(NotAProfile);
            }

            var pmcEft = Child(pmc, "eft");
            var scavEft = Child(scav, "eft");
            var pmcCounters = Counters(pmcEft);
            var scavCounters = Counters(scavEft);
            if (pmcCounters is null || scavCounters is null)
            {
                throw new ContractException("The profile file has no PMC and Scav statistics." + SaveAgain);
            }

            if (Whole(root, "updated") is not { } updated
                || updated < Earliest.ToUnixTimeMilliseconds()
                || updated > now.AddDays(2).ToUnixTimeMilliseconds())
            {
                throw new ContractException("The profile file does not say a sensible time for its numbers (check this PC's clock)." + SaveAgain);
            }

            // the same in both: it is the account's time, not one side's
            var seconds = (pmcEft is { } p ? Whole(p, "totalInGameTime") : null)
                ?? (scavEft is { } s ? Whole(s, "totalInGameTime") : null)
                ?? 0;

            var data = new ProfileData(
                experience,
                Text(info, "side") switch { "Usec" => "usec", "Bear" => "bear", _ => null },
                (int)Math.Min(Whole(info, "prestigeLevel") ?? 0, 100),
                seconds,
                pmcCounters,
                scavCounters,
                Skills(root),
                Achievements(root));
            return (aid.ToString(CultureInfo.InvariantCulture), DateTimeOffset.FromUnixTimeMilliseconds(updated), data);
        }
    }

    public static ContractException TooLarge() =>
        new("That file is too large to be a profile file (over 5 MB).");

    private static StatsSide? Counters(JsonElement? eft)
    {
        if (eft is not { } e || Child(e, "overAllCounters") is not { } counters
            || !counters.TryGetProperty("Items", out var items) || items.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        // each item is { "Key": ["ExitStatus", "Survived", "Pmc"], "Value": 12 }; a counter that is missing is 0
        var values = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object
                && item.TryGetProperty("Key", out var key) && key.ValueKind == JsonValueKind.Array
                && Whole(item, "Value") is { } value
                && key.EnumerateArray().All(part => part.ValueKind == JsonValueKind.String))
            {
                var name = string.Join('/', key.EnumerateArray().Select(part => part.GetString()).Where(part => part is not ("Pmc" or "Scav")));
                values.TryAdd(name, value);
            }
        }

        long Count(string name) => values.GetValueOrDefault(name);
        return new StatsSide(
            Count("Sessions"),
            Count("ExitStatus/Survived"),
            Count("ExitStatus/Killed"),
            Count("ExitStatus/Transit"),
            Count("ExitStatus/Runner"),
            Count("ExitStatus/Left") + Count("ExitStatus/MissingInAction"),
            Count("Kills"),
            Count("Deaths"),
            Count("KilledPmc"),
            Count("LongestWinStreak"));
    }

    private static List<ProfileSkill> Skills(JsonElement root)
    {
        var skills = new List<ProfileSkill>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (Child(root, "skills") is { } all && all.TryGetProperty("Common", out var common) && common.ValueKind == JsonValueKind.Array)
        {
            foreach (var skill in common.EnumerateArray())
            {
                if (skills.Count < MaxSkills
                    && skill.ValueKind == JsonValueKind.Object
                    && Text(skill, "Id") is { } id && SkillId().IsMatch(id)
                    && skill.TryGetProperty("Progress", out var progress) && progress.ValueKind == JsonValueKind.Number
                    && progress.TryGetDouble(out var points) && points is > 0 and <= 1_000_000
                    && seen.Add(id))
                {
                    skills.Add(new ProfileSkill(id, points));
                }
            }
        }

        return skills;
    }

    // { "<achievement id>": <unix seconds> }
    private static List<ProfileAchievement> Achievements(JsonElement root)
    {
        var achievements = new Dictionary<string, long>(StringComparer.Ordinal);
        if (Child(root, "achievements") is { } all)
        {
            foreach (var property in all.EnumerateObject())
            {
                if (achievements.Count < MaxAchievements
                    && AchievementId().IsMatch(property.Name)
                    && property.Value.ValueKind == JsonValueKind.Number
                    && property.Value.TryGetInt64(out var at) && at >= Earliest.ToUnixTimeSeconds() && at < 10_000_000_000)
                {
                    achievements[property.Name] = at;
                }
            }
        }

        return [.. achievements.Select(pair => new ProfileAchievement(pair.Key, pair.Value))];
    }

    private static JsonElement? Child(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object ? value : null;

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>A number from 0 up, without its fraction.</summary>
    private static long? Whole(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
        && value.TryGetDouble(out var number) && number is >= 0 and <= MaxNumber
            ? (long)number
            : null;

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]{0,47}\z", RegexOptions.CultureInvariant)]
    private static partial Regex SkillId();

    [GeneratedRegex(@"^[0-9a-f]{24}\z", RegexOptions.CultureInvariant)]
    private static partial Regex AchievementId();
}
