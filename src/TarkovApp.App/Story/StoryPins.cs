using System.Globalization;
using TarkovApp.Data;

namespace TarkovApp.App;

/// <summary>Start spots, and the places of the steps that come next, as map pins. They are placed by hand, so each has a circle of how far off it may be.</summary>
internal static class StoryPins
{
    public const string Kind = "story";

    private const int CirclePoints = 24;

    public static string Id(StoryStart start) => "story:" + start.Id;

    /// <summary>The pins on one map, without those of the chapters already begun.</summary>
    public static IEnumerable<Pin> On(StoryBook book, string map, IReadOnlySet<string> begun) =>
        from chapter in book.Chapters
        where !begun.Contains(chapter.Id)
        from start in chapter.Starts
        where start.Map == map && start.At is not null
        select Marker(chapter, start);

    public static string Id(StoryChapter chapter, StoryStep step, int place) => $"story-step:{chapter.Id}:{step.Id}:{place}";

    /// <summary>The first step not ticked of each chapter under way, where it is on this map.</summary>
    public static IEnumerable<Pin> Next(
        StoryBook book, string map, IReadOnlySet<string> active, IReadOnlySet<(string Chapter, string Step)> done) =>
        from chapter in book.Chapters
        where active.Contains(chapter.Id)
        let step = chapter.Steps.FirstOrDefault(step => !done.Contains((chapter.Id, step.Id)))
        where step?.Places is not null
        from spot in step!.Places!.Select((place, index) => (Place: place, Id: Id(chapter, step, index)))
        where spot.Place.Map == map
        select Marker(
            spot.Id, $"{chapter.Name}: next", $"{spot.Place.Title}. {step.Text}",
            spot.Place.At, spot.Place.Radius, spot.Place.Confirmed);

    private static Pin Marker(StoryChapter chapter, StoryStart start) => Marker(
        Id(start), $"{chapter.Name}: start", $"{start.Title}.", start.At!, start.Radius ?? 0, start.Confirmed);

    private static Pin Marker(
        string id, string title, string text, IReadOnlyList<double> at, double radius, bool confirmed)
    {
        var (x, y, z) = (at[0], at[1], at[2]);
        var within = string.Create(CultureInfo.InvariantCulture, $"Approximate: within about {radius:0} m.");
        return new Pin
        {
            Id = id,
            Kind = Kind,
            X = x,
            Y = y,
            Z = z,
            Outline = radius > 0 ? Circle(x, z, radius) : null,
            Title = title,
            Subtitle = $"{text} {within}" + (confirmed ? "" : " Not confirmed."),
        };
    }

    private static PinPoint[] Circle(double x, double z, double radius) =>
        [.. Enumerable.Range(0, CirclePoints).Select(step =>
        {
            var angle = 2 * Math.PI * step / CirclePoints;
            return new PinPoint(
                Math.Round(x + (radius * Math.Cos(angle)), 2),
                Math.Round(z + (radius * Math.Sin(angle)), 2));
        })];
}
