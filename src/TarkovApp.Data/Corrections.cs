using System.Text.Json;
using TarkovApp.Data.Catalog;
using TarkovApp.Data.Payloads;

namespace TarkovApp.Data;

/// <summary>
/// One mistake of the quest data, checked by hand. Field is "text", "exit", "maps", "places" or "keys".
/// Expected is the wrong value the data held when it was checked; the correction applies only while it still does.
/// Field "unlock" names no objective: it adds a requirement to the quest as a whole, which the data has no place
/// for (Value is its text), so it applies while the data has the quest.
/// </summary>
internal sealed record Correction(
    string Quest,
    string? Objective,
    string Field,
    JsonElement Expected,
    JsonElement Value,
    string Reason,
    IReadOnlyList<string> Sources,
    string Date,
    IReadOnlyList<string>? Modes = null,
    string? Name = null);

/// <summary>A place added by hand: a map by its normalized name, and how far off the spot may be, in metres.</summary>
internal sealed record PlacedByHand(
    string Map,
    double X,
    double Y,
    double Z,
    double Radius,
    double? Top = null,
    double? Bottom = null,
    IReadOnlyList<PlacedCorner>? Outline = null);

internal sealed record PlacedCorner(double X, double Z);

/// <summary>Puts right the known mistakes of corrections.json in a freshly read payload.</summary>
internal static class Corrections
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    public static IReadOnlyList<Correction> Known { get; } = Load();

    /// <summary>Changes the payload and returns the corrections that still fitted it.</summary>
    public static List<Correction> Apply(IEnumerable<Correction> corrections, GameMode mode, RawData raw)
    {
        var applied = new List<Correction>();
        foreach (var correction in corrections)
        {
            if (correction.Modes is { } modes && !modes.Contains(mode.ApiName()))
            {
                continue;
            }

            if (raw.Tasks.Tasks?.GetValueOrDefault(correction.Quest) is not { } task)
            {
                continue;
            }

            var done = correction.Field == "unlock"
                ? Unlock(task, correction)
                : task.Objectives?.FirstOrDefault(o => o.Id == correction.Objective) is { } objective && correction.Field switch
                {
                    "text" => Text(objective, correction, raw),
                    "exit" => Exit(objective, correction),
                    "maps" => Maps(objective, correction, raw),
                    "places" => Places(objective, correction, raw),
                    "keys" => Keys(objective, correction),
                    _ => throw new InvalidDataException($"corrections.json: unknown field '{correction.Field}'."),
                };
            if (done)
            {
                applied.Add(correction);
            }
        }

        return applied;
    }

    private static IReadOnlyList<Correction> Load()
    {
        using var stream = typeof(Corrections).Assembly.GetManifestResourceStream("TarkovApp.Data.corrections.json")
            ?? throw new InvalidOperationException("corrections.json is not built in.");
        return JsonSerializer.Deserialize<CorrectionFile>(stream, Web)?.Corrections ?? [];
    }

    private static bool Text(ObjectiveDto objective, Correction correction, RawData raw)
    {
        if (objective.Description is not { } key || Words.Find(raw.TasksEn, key) != correction.Expected.GetString())
        {
            return false;
        }

        raw.TasksEn[key] = correction.Value.GetString()!;
        return true;
    }

    private static bool Exit(ObjectiveDto objective, Correction correction)
    {
        var current = string.IsNullOrWhiteSpace(objective.ExitName) ? null : objective.ExitName.Trim();
        if (current != correction.Expected.GetString())
        {
            return false;
        }

        objective.ExitName = correction.Value.GetString();
        return true;
    }

    private static bool Maps(ObjectiveDto objective, Correction correction, RawData raw)
    {
        var expected = correction.Expected.Deserialize<List<string>>(Web)!;
        var wanted = correction.Value.Deserialize<List<string>>(Web)!;
        var ids = objective.Maps ?? [];
        if (!ids.Select(id => NameOf(raw, id)).ToHashSet().SetEquals(expected))
        {
            return false;
        }

        var dropped = expected.Except(wanted).ToHashSet();
        var added = wanted.Except(expected).Select(name => IdOf(raw, name));
        objective.Maps = [.. ids.Where(id => !dropped.Contains(NameOf(raw, id))), .. added];
        objective.Zones = objective.Zones?.Where(zone => !dropped.Contains(NameOf(raw, zone.Map))).ToList();
        objective.PossibleLocations = objective.PossibleLocations?.Where(at => !dropped.Contains(NameOf(raw, at.Map))).ToList();
        return true;
    }

    /// <summary>Only for a step the data gives no place at all.</summary>
    private static bool Places(ObjectiveDto objective, Correction correction, RawData raw)
    {
        if (objective.Zones is { Count: > 0 } || objective.PossibleLocations is { Count: > 0 })
        {
            return false;
        }

        objective.Zones =
        [
            .. correction.Value.Deserialize<List<PlacedByHand>>(Web)!.Select(place => new ZoneDto
            {
                Map = IdOf(raw, place.Map),
                Position = new PointDto { X = place.X, Y = place.Y, Z = place.Z },
                Top = place.Top,
                Bottom = place.Bottom,
                Outline = place.Outline?.Select(corner => new PointDto { X = corner.X, Y = place.Y, Z = corner.Z }).ToList(),
                HandRadius = place.Radius,
            }),
        ];
        return true;
    }

    private static bool Unlock(TaskDto task, Correction correction)
    {
        var text = correction.Value.GetString()!;
        if (task.AddedRequirements?.Contains(text) == true)
        {
            return false;
        }

        task.AddedRequirements = [.. task.AddedRequirements ?? [], text];
        return true;
    }

    /// <summary>The keys as the data has them: of each group one is needed.</summary>
    private static bool Keys(ObjectiveDto objective, Correction correction)
    {
        static string Flat(IEnumerable<IEnumerable<string>> groups) => string.Join(";", groups.Select(group => string.Join(",", group)));
        if (Flat(objective.RequiredKeys ?? []) != Flat(correction.Expected.Deserialize<List<List<string>>>(Web)!))
        {
            return false;
        }

        objective.RequiredKeys = correction.Value.Deserialize<List<List<string>>>(Web);
        return true;
    }

    private static string NameOf(RawData raw, string? id) =>
        id is null ? "" : raw.Maps.Maps?.GetValueOrDefault(id)?.NormalizedName ?? id;

    private static string IdOf(RawData raw, string name) =>
        raw.Maps.Maps?.Values.FirstOrDefault(map => map.NormalizedName == name)?.Id
        ?? throw new InvalidDataException($"corrections.json: unknown map '{name}'.");

    private sealed record CorrectionFile(IReadOnlyList<Correction> Corrections);
}
