using System.Text.Json;
using TarkovApp.Core.Tests;

namespace TarkovApp.App.Tests;

public sealed class StoryTests
{
    private static Task<TestApp> StartAsync() => TestApp.StartAsync(game => Scenario.Menu(game));

    private static async Task<JsonElement> ChapterAsync(TestApp app, string id) =>
        Pick(await app.CallAsync("story.list"), id);

    private static JsonElement Pick(JsonElement chapters, string id) =>
        chapters.EnumerateArray().Single(chapter => chapter.Text("id") == id);

    private static async Task<List<string?>> StoryPinsAsync(TestApp app, string map) =>
        [.. (await app.CallAsync("maps.get", new { map })).List("pins")
            .Where(pin => pin.Text("kind") == "story")
            .Select(pin => pin.Text("id"))];

    private static bool Met(JsonElement chapter) => chapter.List("requires").Single().Flag("met");

    [Fact]
    public async Task The_chapters_come_in_story_order_and_only_Tour_is_under_way_from_the_start()
    {
        await using var app = await StartAsync();

        var chapters = (await app.CallAsync("story.list")).EnumerateArray().ToList();
        Assert.Equal(StoryBook.Shipped.Chapters.Select(c => c.Id), chapters.Select(c => c.Text("id")));
        Assert.Equal(["active", .. Enumerable.Repeat("open", 9)], chapters.Select(c => c.Text("status")));
        Assert.All(chapters, chapter => Assert.True(chapter.IsNull("wikiUrl")));

        var falling = chapters[1];
        var need = Assert.Single(falling.List("requires"));
        Assert.Equal(("tour", "Tour", true), (need.Text("id"), need.Text("name"), need.Flag("met")));
        Assert.False(Met(chapters[2]));
        Assert.True(chapters[2].Flag("startConfirmed"));

        // this data knows none of the keys, and the area of a spot that cannot be placed is said
        var labyrinth = chapters.Single(c => c.Text("id") == "the-labyrinth");
        Assert.Equal("Unknown item", labyrinth.List("keys")[0].Text("name"));
        var tent = chapters.Single(c => c.Text("id") == "blue-fire").List("starts")
            .Single(s => s.Text("id") == "story:bluefire-highway");
        Assert.True(tent.IsNull("x") && tent.IsNull("y") && tent.IsNull("z") && tent.IsNull("radius"));
        Assert.Equal("On the highway", tent.Text("area"));
        var dorms = chapters.Single(c => c.Text("id") == "accidental-witness").List("starts").Single();
        Assert.Equal(("customs", "Customs"), (dorms.Text("map"), dorms.Text("mapName")));
        Assert.True(dorms.Flag("approximate"));
        Assert.True(dorms.IsNull("area"));
    }

    [Fact]
    public async Task A_status_set_by_hand_is_kept_and_says_what_can_be_started_next()
    {
        await using var app = await StartAsync();
        app.ClearEvents();

        var chapters = await app.CallAsync("story.set", new { id = "falling-skies", status = "done" });
        Assert.Equal("done", Pick(chapters, "falling-skies").Text("status"));
        Assert.True(Met(Pick(chapters, "the-ticket")));
        Assert.Single(app.Events("story.changed"));

        // Tour can be set back, though it starts by itself
        chapters = await app.CallAsync("story.set", new { id = "tour", status = "open" });
        Assert.False(Met(Pick(chapters, "falling-skies")));

        await app.RestartAsync();
        Assert.Equal("done", (await ChapterAsync(app, "falling-skies")).Text("status"));
        Assert.Equal("open", (await ChapterAsync(app, "tour")).Text("status"));
    }

    [Fact]
    public async Task Steps_are_ticked_by_hand_and_ticking_one_begins_the_chapter()
    {
        await using var app = await StartAsync();
        static bool Done(JsonElement chapter, string step) =>
            chapter.List("steps").Single(s => s.Text("id") == step).Flag("done");

        var chapters = await app.CallAsync("story.setStep", new { id = "batya", stepId = "patch", done = true });
        Assert.True(Done(Pick(chapters, "batya"), "patch"));
        Assert.False(Done(Pick(chapters, "batya"), "jaeger"));
        Assert.Equal("active", Pick(chapters, "batya").Text("status"));

        // unticking does not take the chapter back, and a finished chapter stays finished
        chapters = await app.CallAsync("story.setStep", new { id = "batya", stepId = "patch", done = false });
        Assert.False(Done(Pick(chapters, "batya"), "patch"));
        Assert.Equal("active", Pick(chapters, "batya").Text("status"));
        await app.CallAsync("story.set", new { id = "boreas", status = "done" });
        chapters = await app.CallAsync("story.setStep", new { id = "boreas", stepId = "tower", done = true });
        Assert.Equal("done", Pick(chapters, "boreas").Text("status"));

        await app.RestartAsync();
        Assert.True(Done(await ChapterAsync(app, "boreas"), "tower"));
    }

    [Fact]
    public async Task Each_mode_has_its_own_story()
    {
        await using var app = await StartAsync();
        await app.CallAsync("story.set", new { id = "batya", status = "done" });
        await app.CallAsync("story.setStep", new { id = "tour", stepId = "streets", done = true });

        await app.CallAsync("settings.set", new { key = "mode", value = "regular" });
        var batya = await ChapterAsync(app, "batya");
        Assert.Equal("open", batya.Text("status"));
        Assert.DoesNotContain(true, (await ChapterAsync(app, "tour")).List("steps").Select(s => s.Flag("done")));
        await app.CallAsync("story.set", new { id = "batya", status = "active" });

        await app.CallAsync("settings.set", new { key = "mode", value = "pve" });
        Assert.Equal("done", (await ChapterAsync(app, "batya")).Text("status"));
    }

    [Fact]
    public async Task A_new_character_starts_the_story_again()
    {
        await using var app = await StartAsync();
        await app.CallAsync("story.set", new { id = "batya", status = "done" });
        await app.CallAsync("story.setStep", new { id = "tour", stepId = "streets", done = true });

        var later = app.Game.Session("2026-06-01 13:00:00");
        later.Mode("13:00:01", "Pve");
        later.Create("13:00:02");
        later.Select("13:00:05");
        await app.App.SyncAsync();

        Assert.Equal("open", (await ChapterAsync(app, "batya")).Text("status"));
        Assert.DoesNotContain(true, (await ChapterAsync(app, "tour")).List("steps").Select(s => s.Flag("done")));

        // a tick made now holds for the new character
        await app.CallAsync("story.set", new { id = "batya", status = "active" });
        Assert.Equal("active", (await ChapterAsync(app, "batya")).Text("status"));
    }

    [Fact]
    public async Task A_start_spot_is_pinned_until_its_chapter_is_begun()
    {
        await using var app = await StartAsync();
        var pinned = await StoryPinsAsync(app, "customs");
        Assert.Equal(
            ["story:batya-customs", "story:taah-customs", "story:witness-customs"], pinned);

        await app.CallAsync("story.set", new { id = "batya", status = "active" });
        await app.CallAsync("story.set", new { id = "accidental-witness", status = "done" });
        Assert.Equal(["story:taah-customs", "story-step:batya:patch:2"], await StoryPinsAsync(app, "customs"));

        await app.CallAsync("story.set", new { id = "batya", status = "open" });
        Assert.Equal(["story:batya-customs", "story:taah-customs"], await StoryPinsAsync(app, "customs"));

        // story pins are no quest's and are not counted as pins of the quests
        var map = (await app.CallAsync("maps.list")).EnumerateArray().Single(m => m.Text("map") == "customs");
        var before = map.Number("pinCount");
        await app.CallAsync("story.set", new { id = "they-are-already-here", status = "done" });
        Assert.Equal(before, (await app.CallAsync("maps.list")).EnumerateArray()
            .Single(m => m.Text("map") == "customs").Number("pinCount"));
    }

    [Fact]
    public async Task The_map_shows_where_the_next_step_of_a_chapter_is()
    {
        await using var app = await StartAsync();
        async Task<List<string?>> NextAsync() =>
            [.. (await StoryPinsAsync(app, "customs")).Where(id => id!.StartsWith("story-step:", StringComparison.Ordinal))];
        Task TickAsync(string step, bool done = true) =>
            app.CallAsync("story.setStep", new { id = "accidental-witness", stepId = step, done });

        Assert.Empty(await NextAsync()); // not begun: its start is shown instead

        await app.CallAsync("story.set", new { id = "accidental-witness", status = "active" });
        Assert.Equal(["story-step:accidental-witness:room-110:0"], await NextAsync());
        var pin = (await app.CallAsync("maps.get", new { map = "customs" })).List("pins")
            .Single(p => p.Text("id") == "story-step:accidental-witness:room-110:0");
        Assert.Equal("Accidental Witness: next", pin.Text("title"));
        Assert.StartsWith("Dorm room 110. ", pin.Text("subtitle"), StringComparison.Ordinal);
        Assert.Contains("Approximate: within about 5 m.", pin.Text("subtitle"), StringComparison.Ordinal);
        var place = (await ChapterAsync(app, "accidental-witness")).List("steps")[0].List("places").Single();
        Assert.Equal((pin.Text("id"), "customs", "Dorm room 110"), (place.Text("id"), place.Text("map"), place.Text("title")));

        await TickAsync("room-110");
        Assert.Empty(await NextAsync()); // Skier is next, who is on no map
        foreach (var step in new[] { "skier", "zmeisky", "traders", "mailbox" })
        {
            await TickAsync(step);
        }

        Assert.Equal(["story-step:accidental-witness:bicycle:0"], await NextAsync());
        await TickAsync("room-110", done: false);
        Assert.Equal(["story-step:accidental-witness:room-110:0"], await NextAsync());
        await app.CallAsync("story.set", new { id = "accidental-witness", status = "done" });
        Assert.Empty(await NextAsync());
    }

    [Fact]
    public async Task What_is_not_there_is_said()
    {
        await using var app = await StartAsync();
        Assert.Equal("There is no such chapter.", await app.ErrorAsync("story.set", new { id = "nope", status = "done" }));
        Assert.Equal("There is no such status.", await app.ErrorAsync("story.set", new { id = "batya", status = "later" }));
        Assert.Equal("The request needs \"status\".", await app.ErrorAsync("story.set", new { id = "batya" }));
        Assert.Equal(
            "The chapter has no such step.",
            await app.ErrorAsync("story.setStep", new { id = "batya", stepId = "nope", done = true }));
        Assert.Equal(
            "There is no such chapter.",
            await app.ErrorAsync("story.setStep", new { id = "nope", stepId = "patch", done = true }));
    }
}
