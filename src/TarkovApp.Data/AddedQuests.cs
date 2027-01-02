using System.Globalization;
using System.Text.Json;
using TarkovApp.Data.Catalog;
using TarkovApp.Data.Payloads;

namespace TarkovApp.Data;

/// <summary>What the app keeps of an added quest besides what any quest of the data has.</summary>
/// <param name="Note">A few words on the quest as a whole.</param>
/// <param name="NoteChecked">The quest rests on more than one group of sources.</param>
/// <param name="EventOverAsOf">For an event quest whose event is over: when the list was checked.</param>
/// <param name="EventEndUnknown">For an event quest no source gives an end for: the event may still run.</param>
/// <param name="Confirmed">By objective id: false where a place rests on one source.</param>
internal sealed record AddedQuest(
    string? Note, bool NoteChecked, DateTimeOffset? EventOverAsOf, IReadOnlyDictionary<string, bool> Confirmed)
{
    public bool EventEndUnknown { get; init; }
}

/// <summary>
/// The quests of added-quests.json: in the game, but not in tarkov.dev's data. Each is written in tarkov.dev's own
/// shape, with the text itself where the data has a dictionary key, and a few properties more. One is added only
/// while the data lacks its id, so a quest tarkov.dev lists later gives way by itself; the step ids are the game's
/// where a source gives them, so what the player ticked stays.
/// </summary>
internal static class AddedQuests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static readonly Lazy<JsonElement> Book = new(Load);

    /// <summary>The data with the added quests it lacks, their texts, quest items and enemy names.</summary>
    public static RawData Apply(RawData raw)
    {
        if (raw.Tasks.Tasks is not { } tasks)
        {
            return raw; // no quests at all: nothing to add to
        }

        var book = Book.Value;
        var checkedOn = DateTimeOffset.Parse(
            book.GetProperty("checked").GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
        var groups = book.GetProperty("sources").EnumerateObject()
            .ToDictionary(source => source.Name, source => source.Value.GetProperty("group").GetString()!);
        var added = new Dictionary<string, AddedQuest>(StringComparer.Ordinal);
        foreach (var quest in book.GetProperty("quests").EnumerateArray())
        {
            var task = quest.Deserialize<TaskDto>(Web)!;
            if (!tasks.TryAdd(task.Id!, task))
            {
                continue;
            }

            var sources = Strings(quest, "sources")!.Select(key => groups[key]).Distinct().Count();
            var ofEvent = quest.TryGetProperty("event", out var happening);
            var endUnknown = ofEvent && happening.TryGetProperty("endUnknown", out _);
            added[task.Id!] = Complete(task, quest, raw.TasksEn) with
            {
                NoteChecked = sources > 1,
                EventOverAsOf = ofEvent && !endUnknown ? checkedOn : null,
                EventEndUnknown = endUnknown,
            };
        }

        var items = raw.Tasks.QuestItems ??= [];
        foreach (var item in book.GetProperty("questItems").EnumerateObject())
        {
            var (id, name) = (item.Name, item.Value.GetString()!);
            if (items.TryAdd(id, new QuestItemDto { Id = id, Name = id + " Name", ShortName = id + " ShortName" }))
            {
                raw.TasksEn.TryAdd(id + " Name", name);
                raw.TasksEn.TryAdd(id + " ShortName", name);
            }
        }

        foreach (var word in book.GetProperty("words").EnumerateObject())
        {
            raw.TasksEn.TryAdd(word.Name, word.Value.GetString()!);
        }

        return raw with { Added = added };
    }

    // The texts become dictionary entries, as the data has them, and the rest is kept beside the quest.
    private static AddedQuest Complete(TaskDto task, JsonElement quest, Dictionary<string, string> words)
    {
        words.TryAdd(task.Id + " name", task.Name!);
        // the data gives no page; a quest has one of its name on the game's wiki
        task.WikiLink ??= "https://escapefromtarkov.fandom.com/wiki/" + Uri.EscapeDataString(task.Name!.Replace(' ', '_'));
        task.Name = task.Id + " name";
        task.AddedRequirements = Strings(quest, "alsoNeeds");

        var confirmed = new Dictionary<string, bool>(StringComparer.Ordinal);
        var objectives = quest.GetProperty("objectives").EnumerateArray().ToList();
        foreach (var (objective, entry) in task.Objectives!.Zip(objectives))
        {
            words.TryAdd(objective.Id!, objective.Description!);
            objective.Description = objective.Id;
            confirmed[objective.Id!] = !entry.TryGetProperty("confirmed", out var sure) || sure.GetBoolean();

            // a place from a guide is about right only: it says so, as a place set by hand does
            if (entry.TryGetProperty("zones", out var zones))
            {
                foreach (var (zone, spot) in objective.Zones!.Zip(zones.EnumerateArray()))
                {
                    zone.HandRadius = spot.GetProperty("radius").GetDouble();
                }
            }
        }

        return new AddedQuest(quest.TryGetProperty("note", out var note) ? note.GetString() : null, false, null, confirmed);
    }

    private static List<string>? Strings(JsonElement quest, string property) =>
        quest.TryGetProperty(property, out var list) ? [.. list.EnumerateArray().Select(text => text.GetString()!)] : null;

    private static JsonElement Load()
    {
        using var stream = typeof(AddedQuests).Assembly.GetManifestResourceStream("TarkovApp.Data.added-quests.json")
            ?? throw new InvalidOperationException("added-quests.json is not built in.");
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.Clone();
    }
}
