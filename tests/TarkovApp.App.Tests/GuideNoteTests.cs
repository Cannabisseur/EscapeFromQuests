using System.Text.Json;
using TarkovApp.Core.Tests;
using TarkovApp.Data.Tests;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace TarkovApp.App.Tests;

public sealed class GuideNoteTests
{
    private const string Pictures = "https://pictures.tarkov-companion.example";

    private static async Task<JsonElement> GuideAsync(TestApp app, string id) => await app.CallAsync("guide.get", new { id });

    private static JsonElement Step(JsonElement guide, string objective) =>
        guide.List("steps").Single(s => s.Text("objectiveId") == objective);

    private static async Task<byte[]> PngAsync(uint width, uint height)
    {
        using var output = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
        var pixels = new byte[width * height * 4];
        Array.Fill(pixels, (byte)120);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, width, height, 96, 96, pixels);
        await encoder.FlushAsync();
        var bytes = new byte[output.Size];
        output.Seek(0);
        await output.AsStreamForRead().ReadExactlyAsync(bytes);
        return bytes;
    }

    private static async Task<(uint Width, uint Height)> SizeAsync(byte[]? picture)
    {
        Assert.NotNull(picture);
        Assert.Equal((0xFF, 0xD8), (picture[0], picture[1])); // a JPEG
        using var memory = new MemoryStream(picture);
        using var input = memory.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(input);
        return (decoder.PixelWidth, decoder.PixelHeight);
    }

    [Fact]
    public async Task Notes_stay_with_their_quest_step_and_mode()
    {
        // both modes know the same quests here, so that only the notes can differ
        var app = new TestApp();
        using (var http = new HttpClient(app.Server, disposeHandler: false))
        {
            var tasks = await http.GetStringAsync("https://json.tarkov.dev/pve/tasks");
            app.Server.Serve("https://json.tarkov.dev/regular/tasks", tasks, "W/\"same\"");
        }

        await using var running = app;
        Scenario.Quests(app.Game);
        await app.RestartAsync();
        app.ClearEvents();

        var guide = await app.CallAsync(
            "guide.setNote", new { questId = Q.Sabotage, objectiveId = (string?)null, text = "  Take the\r\nmarker\u0007  " });
        Assert.Equal("Take the\nmarker", guide.Text("note"));
        Assert.Equal(Q.Sabotage, app.Events("guide.changed").Single().Text("questId"));
        await app.CallAsync("guide.setNote", new { questId = Q.Sabotage, objectiveId = Q.Plant, text = "behind the crane" });
        await app.CallAsync("guide.setNote", new { questId = Q.Unknown, objectiveId = (string?)null, text = "ask around" });

        await app.CallAsync("settings.set", new { key = "mode", value = "regular" });
        var other = await GuideAsync(app, Q.Sabotage);
        Assert.True(other.IsNull("note"));
        Assert.True(Step(other, Q.Plant).IsNull("note"));
        await app.CallAsync("guide.setNote", new { questId = Q.Sabotage, objectiveId = (string?)null, text = "in PvP" });
        await app.CallAsync("settings.set", new { key = "mode", value = "pve" });

        await app.RestartAsync();
        var again = await GuideAsync(app, Q.Sabotage);
        Assert.Equal("Take the\nmarker", again.Text("note"));
        Assert.Equal("behind the crane", Step(again, Q.Plant).Text("note"));
        Assert.Equal("ask around", (await GuideAsync(app, Q.Unknown)).Text("note"));

        var removed = await app.CallAsync("guide.setNote", new { questId = Q.Sabotage, objectiveId = Q.Plant, text = " " });
        Assert.True(Step(removed, Q.Plant).IsNull("note"));
        Assert.Equal("Take the\nmarker", removed.Text("note"));

        Task<string> Error(string quest, string? objective, object? text) =>
            app.ErrorAsync("guide.setNote", new { questId = quest, objectiveId = objective, text });

        Assert.Equal("A note can be 2000 characters at most.", await Error(Q.Sabotage, null, new string('a', 2001)));
        Assert.Equal("\"text\" must be text.", await Error(Q.Sabotage, null, 5));
        Assert.Equal("The quest has no such step.", await Error(Q.Sabotage, Q.Scout, "x"));
        Assert.Equal("There is no such quest.", await Error("000000000000000000000000", null, "x"));
    }

    [Fact]
    public async Task A_screenshot_becomes_a_smaller_picture_of_the_apps_own_until_it_is_removed()
    {
        await using var app = await TestApp.StartAsync(game => Scenario.Quests(game));
        var path = Path.Combine(app.Screenshots.Path, "2026-06-01[12-10] (1).png");
        File.WriteAllBytes(path, await PngAsync(3000, 1500));
        File.SetLastWriteTimeUtc(path, FakeGame.At("2026-06-01 12:10:00").UtcDateTime);

        var listed = (await app.CallAsync("guide.screenshots")).EnumerateArray().Single();
        var id = listed.Text("id")!;
        Assert.Equal($"{Pictures}/s/{id}.jpg", listed.Text("url"));
        Assert.Equal((360u, 180u), await SizeAsync(await app.App.PictureAsync(listed.Text("url")!)));

        var guide = await app.CallAsync("guide.addPicture", new { questId = Q.Sabotage, objectiveId = Q.Plant, screenshot = id });
        var picture = Assert.Single(Step(guide, Q.Plant).List("pictures"));
        var url = picture.Text("url")!;
        Assert.Equal($"{Pictures}/p/{picture.Text("id")}.jpg", url);
        Assert.False(picture.IsNull("takenAt"));
        Assert.Empty(guide.List("pictures"));
        Assert.Equal((1600u, 800u), await SizeAsync(await app.App.PictureAsync(url)));
        var file = Path.Combine(app.DataFolder.Path, "guide-pictures", picture.Text("id") + ".jpg");
        Assert.True(File.Exists(file));

        await app.RestartAsync();
        Assert.Single(Step(await GuideAsync(app, Q.Sabotage), Q.Plant).List("pictures"));

        var without = await app.CallAsync("guide.removePicture", new { id = picture.Text("id") });
        Assert.Empty(Step(without, Q.Plant).List("pictures"));
        Assert.False(File.Exists(file));
        Assert.Null(await app.App.PictureAsync(url));
        Assert.Equal("There is no such picture.", await app.ErrorAsync("guide.removePicture", new { id = picture.Text("id") }));

        // the previews stop with the switch
        await app.CallAsync("settings.set", new { key = "readScreenshots", value = false });
        Assert.StartsWith("Reading screenshots is off", await app.ErrorAsync("guide.screenshots"));
        Assert.StartsWith(
            "Reading screenshots is off",
            await app.ErrorAsync("guide.addPicture", new { questId = Q.Sabotage, objectiveId = Q.Plant, screenshot = id }));
    }

    [Fact]
    public async Task Only_real_pictures_are_taken_from_the_file_dialog()
    {
        using var folder = new TestFolder();
        string? chosen = null;
        await using var app = await TestApp.StartAsync(
            game => Scenario.Quests(game), o => o with { PickPicture = (_, _) => Task.FromResult(chosen) });
        var ask = new { questId = Q.Sabotage, objectiveId = (string?)null, screenshot = (string?)null };

        // a closed dialog changes nothing
        Assert.Empty((await app.CallAsync("guide.addPicture", ask)).List("pictures"));

        chosen = Path.Combine(folder.Path, "notes.png");
        File.WriteAllText(chosen, "not a picture");
        Assert.Equal("Only PNG and JPEG pictures can be added.", await app.ErrorAsync("guide.addPicture", ask));

        File.WriteAllBytes(chosen, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3]);
        Assert.Equal("That file is not a picture that can be read.", await app.ErrorAsync("guide.addPicture", ask));

        using (var large = File.Create(chosen))
        {
            large.SetLength((40 * 1024 * 1024) + 1);
        }

        Assert.Equal("The picture file is too large: 40 MB at most.", await app.ErrorAsync("guide.addPicture", ask));

        File.WriteAllBytes(chosen, await PngAsync(40, 30));
        var picture = Assert.Single((await app.CallAsync("guide.addPicture", ask)).List("pictures"));
        Assert.True(picture.IsNull("takenAt"));
        Assert.Equal((40u, 30u), await SizeAsync(await app.App.PictureAsync(picture.Text("url")!))); // never enlarged

        chosen = Path.Combine(folder.Path, "gone.png");
        Assert.Equal("The file could not be read.", await app.ErrorAsync("guide.addPicture", ask));
    }

    [Fact]
    public async Task The_pictures_host_answers_for_nothing_else()
    {
        await using var app = await TestApp.StartAsync(game => Scenario.Quests(game));
        var id = new string('0', 32);

        foreach (var url in new[]
        {
            $"{Pictures}/p/{id}.jpg", $"{Pictures}/s/{id}.jpg", $"{Pictures}/p/../app.db", $"{Pictures}/app.db",
            $"{Pictures}/p/{id}.png", $"http://pictures.tarkov-companion.example/p/{id}.jpg",
            $"https://tarkov-companion.example/p/{id}.jpg", "nonsense",
        })
        {
            Assert.Null(await app.App.PictureAsync(url));
        }
    }
}
