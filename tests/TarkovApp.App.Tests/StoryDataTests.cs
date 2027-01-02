using System.Text.Json;
using TarkovApp.Data;
using Xunit.Abstractions;

namespace TarkovApp.App.Tests;

/// <summary>The story data that ships with the app holds to its own rules.</summary>
public sealed class StoryDataTests
{
    private static readonly StoryBook Book = StoryBook.Shipped;

    [Fact]
    public void The_ten_chapters_are_there_in_order()
    {
        Assert.Equal(
            [
                "Tour", "Falling Skies", "The Ticket", "Batya", "They Are Already Here", "Blue Fire", "The Unheard",
                "Accidental Witness", "The Labyrinth", "Boreas",
            ],
            Book.Chapters.Select(chapter => chapter.Name));
        Assert.Equal(Book.Chapters.Count, Book.Chapters.Select(chapter => chapter.Id).Distinct().Count());
        Assert.Equal(["tour"], Book.Chapters.Where(chapter => chapter.Automatic).Select(chapter => chapter.Id));
    }

    [Fact]
    public void What_comes_before_is_an_earlier_chapter()
    {
        var seen = new List<string>();
        foreach (var chapter in Book.Chapters)
        {
            foreach (var need in chapter.Requires)
            {
                Assert.Contains(need.Id, seen);
                Assert.Contains(need.When, new[] { "started", "done" });
            }

            seen.Add(chapter.Id);
        }
    }

    [Fact]
    public void Nothing_is_called_confirmed_on_the_word_of_one_group_of_sources()
    {
        var facts = Book.Chapters.SelectMany(chapter =>
            new[] { (Where: chapter.Id, chapter.HowToStart.Sources, chapter.HowToStart.Confirmed) }
                .Concat(chapter.Keys.Select(key => (Where: $"{chapter.Id} {key.Name}", key.Sources, key.Confirmed)))
                .Concat(chapter.Starts.Select(start => (Where: start.Id, start.Sources, start.Confirmed)))
                .Concat(chapter.Steps.Select(step => (Where: $"{chapter.Id}/{step.Id}", step.Sources, step.Confirmed))));

        var used = new HashSet<string>();
        foreach (var (where, sources, confirmed) in facts)
        {
            Assert.NotEmpty(sources);
            foreach (var source in sources)
            {
                Assert.True(Book.Sources.ContainsKey(source), $"{where} names an unknown source: {source}");
                used.Add(source);
            }

            if (confirmed)
            {
                Assert.True(
                    sources.Select(source => Book.Sources[source].Group).Distinct().Count() >= 2,
                    $"{where} is confirmed by one group only");
            }
        }

        Assert.Empty(Book.Sources.Keys.Except(used));
    }

    [Fact]
    public void Every_source_is_an_address_and_any_date_is_a_date()
    {
        foreach (var (id, source) in Book.Sources)
        {
            Assert.True(
                (Uri.TryCreate(source.Url, UriKind.Absolute, out var address) && address.Scheme == Uri.UriSchemeHttps
                        && !source.Url.Contains(' ') && !source.Url.Contains(',')),
                $"{id} has no usable address: {source.Url}");
            Assert.True(source.Date is null || DateOnly.TryParseExact(source.Date, "yyyy-MM-dd", out _), $"{id} has no date in {source.Date}");
        }
    }

    [Fact]
    public void The_Ticket_starts_through_Mr_Kerman_after_Falling_Skies()
    {
        var ticket = Book.Find("the-ticket")!;
        Assert.Equal(["falling-skies done"], ticket.Requires.Select(need => need.Id + " " + need.When));
        Assert.True(ticket.HowToStart.Confirmed);
        Assert.Contains("Mr. Kerman", ticket.HowToStart.Text);
    }

    [Fact]
    public void A_key_is_only_listed_when_it_is_confirmed()
    {
        // an Item has no place to say that it is unsure
        Assert.All(Book.Chapters.SelectMany(chapter => chapter.Keys), key => Assert.True(key.Confirmed, key.Name));
    }

    [Fact]
    public void A_start_has_either_a_spot_with_a_radius_and_an_anchor_or_a_named_area()
    {
        var starts = Book.Chapters.SelectMany(chapter => chapter.Starts).ToList();
        Assert.Equal(starts.Count, starts.Select(start => start.Id).Distinct().Count());
        Assert.All(starts, start =>
        {
            Assert.NotEmpty(start.Anchor);
            if (start.At is null)
            {
                Assert.NotNull(start.Area);
                Assert.Null(start.Radius);
            }
            else
            {
                Assert.Null(start.Area);
                Assert.Equal(3, start.At.Count);
                Assert.InRange(start.Radius!.Value, 1, 50);
                Assert.NotNull(start.Floor);
            }
        });
        Assert.All(Book.Chapters, chapter =>
            Assert.Equal(chapter.Steps.Count, chapter.Steps.Select(step => step.Id).Distinct().Count()));
    }

    [Fact]
    public void The_places_of_a_step_say_where_from_and_include_the_map_it_names()
    {
        var steps = Book.Chapters.SelectMany(chapter => chapter.Steps).Where(step => step.Places is not null).ToList();
        Assert.True(steps.Count >= 50, $"{steps.Count} steps with places");
        Assert.All(steps, step =>
        {
            Assert.NotEmpty(step.Places!);
            Assert.True(step.Map is null || step.Places!.Any(place => place.Map == step.Map), step.Text);
            Assert.All(step.Places!, place =>
            {
                Assert.NotEmpty(place.Title);
                Assert.NotEmpty(place.Anchor);
                Assert.Equal(3, place.At.Count);
                Assert.InRange(place.Radius, 1, 80);
            });
        });
    }

    [Fact]
    public void A_pin_carries_a_circle_and_says_how_sure_it_is()
    {
        var pins = StoryPins.On(Book, "shoreline", new HashSet<string>()).ToList();
        var labyrinth = Assert.Single(pins, pin => pin.Id == "story:labyrinth-shoreline");
        Assert.Equal(("story", "The Labyrinth: start"), (labyrinth.Kind, labyrinth.Title));
        Assert.Contains("within about 8 m", labyrinth.Subtitle);
        Assert.DoesNotContain("Not confirmed", labyrinth.Subtitle);
        Assert.Null(labyrinth.QuestId);
        Assert.All(labyrinth.Outline!, point =>
            Assert.Equal(8, Math.Sqrt(Math.Pow(point.X - labyrinth.X, 2) + Math.Pow(point.Z - labyrinth.Z, 2)), 1.0));
        var circle = Assert.Single(pins, pin => pin.Id == "story:taah-shoreline-circle");
        Assert.Contains("Not confirmed", circle.Subtitle);

        // the chapters already begun have no pins
        Assert.DoesNotContain(
            StoryPins.On(Book, "shoreline", new HashSet<string> { "the-labyrinth" }), pin => pin.Id == labyrinth.Id);
    }
}

/// <summary>Needs the downloaded tarkov.dev data; skipped without it.</summary>
public sealed class SavedDataFactAttribute : FactAttribute
{
    public SavedDataFactAttribute()
    {
        if (!File.Exists(Path.Combine(SavedData.Folder, "maps.json")))
        {
            Skip = "no map data on this machine";
        }
    }
}

/// <summary>Every start spot, against the real maps.</summary>
public sealed class StorySpotTests(ITestOutputHelper output)
{
    [SavedDataFact]
    public async Task Every_start_spot_is_on_its_map_and_on_the_floor_meant()
    {
        await using var app = await SavedData.StartAsync();
        var spots = StoryBook.Shipped.Chapters
            .SelectMany(chapter => chapter.Starts.Select(start => (Chapter: chapter, Start: start)))
            .ToList();
        var maps = spots.Select(spot => spot.Start.Map)
            .Concat(StoryBook.Shipped.Chapters.SelectMany(c => c.Steps).SelectMany(s => s.Places ?? []).Select(p => p.Map))
            .Distinct();
        foreach (var group in maps.Select(map => (Key: map, Spots: spots.Where(spot => spot.Start.Map == map).ToList())))
        {
            var map = await app.CallAsync("maps.get", new { map = group.Key });
            Assert.NotEqual("none", map.GetProperty("projection").Text("kind"));
            var bounds = map.GetProperty("projection").GetProperty("bounds").Deserialize<double[][]>()!;
            var floors = map.GetProperty("floors").Deserialize<MapFloor[]>(JsonSerializerOptions.Web)!;
            foreach (var (chapter, start) in group.Spots.Where(spot => spot.Start.At is not null))
            {
                var (x, y, z) = (start.At![0], start.At[1], start.At[2]);
                Assert.InRange(x, Math.Min(bounds[0][0], bounds[1][0]), Math.Max(bounds[0][0], bounds[1][0]));
                Assert.InRange(z, Math.Min(bounds[0][1], bounds[1][1]), Math.Max(bounds[0][1], bounds[1][1]));

                var on = floors
                    .Where(floor => floor.Id != MapFloors.BaseId && MapFloors.Match(floor, x, y, z) != FloorMatch.None)
                    .Select(floor => floor.Name)
                    .ToList();
                if (start.Floor == "base")
                {
                    Assert.True(on.Count == 0, $"{start.Id} is on {string.Join(", ", on)}");
                }
                else
                {
                    Assert.True(on.Contains(start.Floor!), $"{start.Id} is on {string.Join(", ", on)}, not {start.Floor}");
                }

                var pin = map.List("pins").Single(p => p.Text("id") == "story:" + start.Id);
                Assert.Equal("story", pin.Text("kind"));
                Assert.Equal(x, pin.GetProperty("x").GetDouble());
                output.WriteLine($"{chapter.Name}: {start.Title} on {group.Key} ({x}, {y}, {z}), {start.Radius} m");
            }

            foreach (var (chapter, step, place) in StoryBook.Shipped.Chapters
                .SelectMany(c => c.Steps.SelectMany(s => (s.Places ?? []).Select(p => (c, s, p))))
                .Where(entry => entry.p.Map == group.Key))
            {
                var (x, y, z) = (place.At[0], place.At[1], place.At[2]);
                Assert.InRange(x, Math.Min(bounds[0][0], bounds[1][0]), Math.Max(bounds[0][0], bounds[1][0]));
                Assert.InRange(z, Math.Min(bounds[0][1], bounds[1][1]), Math.Max(bounds[0][1], bounds[1][1]));
                var on = floors.Where(floor => floor.Id != MapFloors.BaseId && MapFloors.Match(floor, x, y, z) != FloorMatch.None);
                output.WriteLine($"STEP {group.Key}: {chapter.Name}/{step.Id}: {place.Title} [{string.Join(", ", on.Select(f => f.Name))}] {place.Radius} m");
            }

            // a named area has no pin
            Assert.DoesNotContain(
                map.List("pins"),
                pin => group.Spots.Any(spot => spot.Start.At is null && pin.Text("id") == "story:" + spot.Start.Id));
        }
    }
}
