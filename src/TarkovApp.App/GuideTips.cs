using System.Text.Json;

namespace TarkovApp.App;

/// <summary>
/// The tips the app carries, from every file in Guides\tips: a few words of our own on a quest or one of its
/// steps, each marked checked or not, with the pages that support it. Any number of files, one shape.
/// </summary>
internal static class GuideTips
{
    private const string Prefix = "guide-tips.";

    internal sealed record Entry(string Quest, string? Objective, string Text, bool Checked, IReadOnlyList<string> Sources);

    internal sealed record Document(IReadOnlyList<Entry>? Tips);

    /// <summary>The files by name, in the order their tips are shown.</summary>
    internal static IReadOnlyList<string> Files { get; } = typeof(GuideTips).Assembly.GetManifestResourceNames()
        .Where(name => name.StartsWith(Prefix, StringComparison.Ordinal))
        .Select(name => name[Prefix.Length..])
        .Order(StringComparer.Ordinal)
        .ToList();

    private static readonly Lazy<ILookup<(string Quest, string? Objective), Tip>> All = new(() =>
        Files.SelectMany(Read)
            .DistinctBy(t => (t.Quest, t.Objective, t.Text))
            .ToLookup(t => (t.Quest, t.Objective), t => new Tip(t.Text, t.Checked)));

    internal static Stream Open(string file) => typeof(GuideTips).Assembly.GetManifestResourceStream(Prefix + file)!;

    internal static IReadOnlyList<Entry> Read(string file)
    {
        using var stream = Open(file);
        return JsonSerializer.Deserialize<Document>(stream, Messages.Json)?.Tips ?? [];
    }

    /// <summary>The tips on a step, or with a null step those on the quest as a whole.</summary>
    public static IReadOnlyList<Tip> For(string questId, string? objectiveId) => [.. All.Value[(questId, objectiveId)]];
}
