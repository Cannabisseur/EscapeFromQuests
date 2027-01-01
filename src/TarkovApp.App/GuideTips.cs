using System.Text.Json;

namespace TarkovApp.App;

/// <summary>
/// The tips the app carries (Guides\tips.json): a few words of our own on a quest or one of its steps, each
/// marked checked or not, with the pages that support it.
/// </summary>
internal static class GuideTips
{
    internal sealed record Entry(string Quest, string? Objective, string Text, bool Checked, IReadOnlyList<string> Sources);

    internal sealed record Document(IReadOnlyList<Entry> Tips);

    private static readonly Lazy<ILookup<(string Quest, string? Objective), Tip>> All = new(() =>
        Load().Tips.ToLookup(t => (t.Quest, t.Objective), t => new Tip(t.Text, t.Checked)));

    internal static Document Load()
    {
        using var stream = typeof(GuideTips).Assembly.GetManifestResourceStream("guide-tips.json")!;
        return JsonSerializer.Deserialize<Document>(stream, Messages.Json)!;
    }

    /// <summary>The tips on a step, or with a null step those on the quest as a whole.</summary>
    public static IReadOnlyList<Tip> For(string questId, string? objectiveId) => [.. All.Value[(questId, objectiveId)]];
}
