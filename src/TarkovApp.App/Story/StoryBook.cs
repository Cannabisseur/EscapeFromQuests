using System.Text.Json;

namespace TarkovApp.App;

/// <summary>The main story as shipped with the app (Story\story.json): what each fact is and who says so.</summary>
internal sealed record StoryBook(
    string GameVersion,
    string Checked,
    IReadOnlyDictionary<string, StorySource> Sources,
    IReadOnlyList<StoryChapter> Chapters)
{
    private static readonly Lazy<StoryBook> Read = new(Load);

    public static StoryBook Shipped => Read.Value;

    public StoryChapter? Find(string id) => Chapters.FirstOrDefault(chapter => chapter.Id == id);

    private static StoryBook Load()
    {
        using var stream = typeof(StoryBook).Assembly.GetManifestResourceStream("story.json")
            ?? throw new InvalidOperationException("The story data is not in the app.");
        return JsonSerializer.Deserialize<StoryBook>(stream, JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("The story data is empty.");
    }
}

/// <summary>Sites of one group may copy each other or say that they use the same source.</summary>
internal sealed record StorySource(string Group, string Url, string? Date = null, string? Note = null);

/// <summary>A sentence of ours; confirmed when two groups of sources say it.</summary>
internal sealed record StoryFact(string Text, IReadOnlyList<string> Sources, bool Confirmed);

internal sealed record StoryChapter(
    string Id,
    string Name,
    bool Automatic,
    IReadOnlyList<StoryNeed> Requires,
    StoryFact HowToStart,
    IReadOnlyList<StoryKey> Keys,
    IReadOnlyList<StoryStart> Starts,
    IReadOnlyList<StoryStep> Steps);

/// <summary>An earlier chapter: <paramref name="When"/> says whether it has to be "started" or "done".</summary>
internal sealed record StoryNeed(string Id, string When);

/// <summary>A key or keycard by its tarkov.dev item id; the name is for whoever reads the file.</summary>
internal sealed record StoryKey(string Item, string Name, IReadOnlyList<string> Sources, bool Confirmed);

/// <summary>
/// A place where a chapter starts. No source gives coordinates: <paramref name="At"/> (x, y, z) is placed by hand
/// from what <paramref name="Anchor"/> names, to within <paramref name="Radius"/> metres. A place that cannot be
/// put within about 50 m has an <paramref name="Area"/> instead.
/// </summary>
internal sealed record StoryStart(
    string Id,
    string Map,
    string Title,
    string Text,
    IReadOnlyList<double>? At,
    double? Radius,
    string? Area,
    string? Floor,
    string Anchor,
    IReadOnlyList<string> Sources,
    bool Confirmed);

/// <summary>A step; <paramref name="Places"/> are where to go for it, as far as that is known.</summary>
internal sealed record StoryStep(
    string Id,
    string Text,
    string? Map,
    IReadOnlyList<string> Sources,
    bool Confirmed,
    IReadOnlyList<StoryPlace>? Places = null);

/// <summary>Where a step is done, put by hand as the start spots are.</summary>
internal sealed record StoryPlace(
    string Map, string Title, IReadOnlyList<double> At, double Radius, string Anchor, bool Confirmed);
