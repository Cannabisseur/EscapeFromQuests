using System.Globalization;
using TarkovApp.Data;

namespace TarkovApp.App;

/// <summary>Start spots as map pins. They are placed by hand, so each has a circle of how far off it may be.</summary>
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

    private static Pin Marker(StoryChapter chapter, StoryStart start)
    {
        var (x, y, z) = (start.At![0], start.At[1], start.At[2]);
        var radius = start.Radius ?? 0;
        var within = string.Create(CultureInfo.InvariantCulture, $"Approximate: within about {radius:0} m.");
        return new Pin
        {
            Id = Id(start),
            Kind = Kind,
            X = x,
            Y = y,
            Z = z,
            Outline = radius > 0 ? Circle(x, z, radius) : null,
            Title = $"{chapter.Name}: start",
            Subtitle = $"{start.Title}. {within}" + (start.Confirmed ? "" : " Not confirmed."),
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
