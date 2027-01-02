using TarkovApp.Data;

namespace TarkovApp.App;

/// <summary>The contract's Chapter (docs\CONTRACT.md, "Main story").</summary>
public sealed record Chapter(
    string Id,
    string Name,
    string Status,
    bool Automatic,
    string HowToStart,
    bool StartConfirmed,
    IReadOnlyList<ChapterNeed> Requires,
    IReadOnlyList<Item> Keys,
    IReadOnlyList<ChapterStart> Starts,
    IReadOnlyList<ChapterStep> Steps,
    string? WikiUrl);

/// <summary>An earlier chapter that has to be started, or done, before this one can be.</summary>
public sealed record ChapterNeed(string Id, string Name, bool Met);

/// <summary>
/// A place where a chapter starts; <paramref name="Id"/> is its pin's id in maps.get. A spot that is only
/// known as a named area has no pin, no coordinates and an
/// <paramref name="Area"/>; any other is approximate to within <paramref name="Radius"/> metres.
/// </summary>
public sealed record ChapterStart(
    string Id,
    string Map,
    string MapName,
    double? X,
    double? Y,
    double? Z,
    string Title,
    string Text,
    bool Approximate,
    double? Radius,
    string? Area,
    bool Confirmed);

public sealed record ChapterStep(
    string Id, string Text, string? Map, bool Done, bool Confirmed, IReadOnlyList<StepPlace> Places);

/// <summary>Where a step is done; <paramref name="Id"/> is its pin's id while the step is the chapter's next.</summary>
public sealed record StepPlace(string Id, string Map, string Title, double Radius, bool Confirmed);
