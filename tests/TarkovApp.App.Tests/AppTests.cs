using System.Text.Json;
using TarkovApp.Core.Tests;

namespace TarkovApp.App.Tests;

public sealed class AppTests
{
    [Fact]
    public async Task State_describes_the_app()
    {
        await using var app = await TestApp.StartAsync(game => Scenario.Quests(game));

        var state = await app.CallAsync("app.state");

        Assert.Equal(("pve", true, true, true), (state.Text("mode"), state.Flag("readLogs"), state.Flag("readScreenshots"), state.Flag("readTaskScreens")));
        Assert.Equal((app.Game.Folder, app.Screenshots.Path), (state.Text("gameFolder"), state.Text("screenshotFolder")));
        Assert.Equal(DateTimeOffset.Parse(FakeData.Updated, System.Globalization.CultureInfo.InvariantCulture), state.GetProperty("dataUpdated").GetDateTimeOffset());
        Assert.Equal(FakeGame.At("2026-06-01 10:32:00"), state.GetProperty("logsReadUntil").GetDateTimeOffset());
        Assert.True(state.IsNull("raid"));
        Assert.Empty(state.Texts("warnings"));
    }

    [Fact]
    public async Task State_changed_follows_what_happens()
    {
        await using var app = await TestApp.StartAsync();
        app.ClearEvents();

        var result = await app.CallAsync("settings.set", new { key = "readScreenshots", value = false });

        Assert.False(result.Flag("readScreenshots"));
        Assert.False(Assert.Single(app.Events("state.changed")).Flag("readScreenshots"));

        // nothing new, nothing to say
        app.ClearEvents();
        await app.CallAsync("settings.set", new { key = "readScreenshots", value = false });
        Assert.Empty(app.Events("state.changed"));
        Assert.Empty(app.Events("quests.changed"));
    }

    [Fact]
    public async Task Settings_last_and_are_checked()
    {
        await using var app = await TestApp.StartAsync();
        var other = Path.Combine(app.DataFolder.Path, "other game");

        await app.CallAsync("settings.set", new { key = "mode", value = "regular" });
        await app.CallAsync("settings.set", new { key = "readTaskScreens", value = false });
        await app.CallAsync("settings.set", new { key = "gameFolder", value = $" \"{other}\\\" " });
        await app.RestartAsync();
        var state = await app.CallAsync("app.state");

        Assert.Equal(("regular", false, other), (state.Text("mode"), state.Flag("readTaskScreens"), state.Text("gameFolder")));
        state = await app.CallAsync("settings.set", new { key = "gameFolder", value = "" });
        Assert.Equal(app.Game.Folder, state.Text("gameFolder")); // looked for again

        Assert.Equal("The mode is \"pve\" or \"regular\".", await app.ErrorAsync("settings.set", new { key = "mode", value = "arena" }));
        Assert.Equal("A switch is true or false.", await app.ErrorAsync("settings.set", new { key = "readLogs", value = "no" }));
        Assert.StartsWith("Give the full path", await app.ErrorAsync("settings.set", new { key = "screenshotFolder", value = @"pictures\shots" }), StringComparison.Ordinal);
        Assert.Equal("There is no setting \"theme\".", await app.ErrorAsync("settings.set", new { key = "theme", value = "dark" }));
    }

    [Fact]
    public async Task A_folder_is_picked_with_the_systems_dialog()
    {
        var asked = new List<string?>();
        string? choice = @"D:\Games\Tarkov";
        await using var app = await TestApp.StartAsync(configure: o => o with
        {
            PickFolder = (start, _, _) =>
            {
                asked.Add(start);
                return Task.FromResult<string?>(choice);
            },
        });

        Assert.Equal(choice, (await app.CallAsync("settings.pickFolder", new { key = "gameFolder" })).GetString());
        choice = null; // closed without choosing
        Assert.Equal(JsonValueKind.Null, (await app.CallAsync("settings.pickFolder", new { key = "screenshotFolder" })).ValueKind);
        Assert.Equal([app.Game.Folder, app.Screenshots.Path], asked); // it starts at the folder in use
        Assert.Equal(app.Game.Folder, (await app.CallAsync("app.state")).Text("gameFolder")); // picking saves nothing
        Assert.Equal("Only a folder setting can be picked.", await app.ErrorAsync("settings.pickFolder", new { key = "mode" }));
    }

    [Fact]
    public async Task Warnings_name_what_is_missing()
    {
        await using var app = await TestApp.StartAsync(configure: o => o with { FindGameFolder = () => null });

        var state = await app.CallAsync("app.state");
        Assert.Equal("", state.Text("gameFolder"));
        Assert.Contains("Escape from Tarkov was not found. Set the game folder in Settings.", state.Texts("warnings"));

        var missing = Path.Combine(app.DataFolder.Path, "missing");
        state = await app.CallAsync("settings.set", new { key = "gameFolder", value = missing });
        Assert.Contains($"The game folder does not exist: {missing}", state.Texts("warnings"));

        state = await app.CallAsync("settings.set", new { key = "gameFolder", value = app.Game.Folder });
        Assert.Contains($"No game logs were found in {app.Game.Folder}.", state.Texts("warnings"));

        state = await app.CallAsync("settings.set", new { key = "screenshotFolder", value = missing });
        Assert.Contains($"The screenshot folder does not exist: {missing}", state.Texts("warnings"));

        // Tasks screenshots need the folder without the logs too
        state = await app.CallAsync("settings.set", new { key = "readLogs", value = false });
        Assert.Contains($"The screenshot folder does not exist: {missing}", state.Texts("warnings"));

        state = await app.CallAsync("settings.set", new { key = "readTaskScreens", value = false });
        Assert.Equal(["Positions need the game logs too: turn on \"Read game logs\"."], state.Texts("warnings"));
    }

    [Fact]
    public async Task Each_mode_has_its_own_quests()
    {
        await using var app = await TestApp.StartAsync(game =>
        {
            Scenario.Quests(game);
            var session = game.Session("2026-06-01 11:00:00");
            session.Mode("11:00:01", "Regular");
            session.Select("11:00:02", profile: Ids.PvpPmc);
            session.Started("11:01:00", Q.PvpOnly);
        });
        app.ClearEvents();

        await app.CallAsync("settings.set", new { key = "mode", value = "regular" });
        var rows = (await app.CallAsync("quests.list")).EnumerateArray().ToList();

        var only = Assert.Single(rows);
        Assert.Equal((Q.PvpOnly, "Arena warmup", "active"), (only.Text("id"), only.Text("name"), only.Text("status")));
        Assert.NotEmpty(app.Events("quests.changed"));
        Assert.Equal("regular", app.Events("state.changed")[^1].Text("mode"));
    }

    [Fact]
    public async Task Only_requests_get_an_answer()
    {
        await using var app = await TestApp.StartAsync();

        Assert.Null(await app.App.HandleAsync("not json"));
        Assert.Null(await app.App.HandleAsync("[1, 2]"));
        Assert.Null(await app.App.HandleAsync("""{"method":"app.state"}"""));
        Assert.Null(await app.App.HandleAsync("""{"event":"raid.changed","data":null}"""));
        var text = await app.App.HandleAsync("""{"id":"a","method":"app.state"}""");
        Assert.StartsWith("""{"id":"a","result":{""", text, StringComparison.Ordinal);

        Assert.Equal("The app does not know \"quests.delete\".", await app.ErrorAsync("quests.delete"));
        Assert.Equal("The request needs \"id\".", await app.ErrorAsync("quests.get"));
        Assert.Equal("\"id\" must be text.", await app.ErrorAsync("quests.get", new { id = 5 }));
    }

    [Fact]
    public async Task Without_data_the_app_says_so_and_keeps_trying()
    {
        await using var app = new TestApp();
        app.Server.Offline = true;
        app.Configure = o => o with { DataWaitTimeout = TimeSpan.FromSeconds(1), DataRetryInterval = TimeSpan.FromMilliseconds(100) };
        Scenario.Quests(app.Game);
        await app.RestartAsync();

        var error = await app.ErrorAsync("quests.list");
        Assert.Equal("The quest data is not there yet. Check the internet connection.", error);
        var state = await app.CallAsync("app.state"); // answers without data
        Assert.True(state.IsNull("dataUpdated"));
        Assert.Contains(state.Texts("warnings"), w => w.StartsWith("Quest and map data could not be downloaded.", StringComparison.Ordinal));

        app.Server.Offline = false;
        var changed = await app.EventAsync("state.changed", s => !s.IsNull("dataUpdated") && s.Texts("warnings").Count == 0);

        Assert.Equal("pve", changed.Text("mode"));
        Assert.NotEmpty(app.Events("quests.changed"));
        Assert.Equal("active", (await app.QuestAsync(Q.Sabotage)).Text("status"));
    }

    [Fact]
    public async Task After_one_download_everything_works_offline()
    {
        await using var app = await TestApp.StartAsync(game => Scenario.Quests(game));
        app.Server.Offline = true;

        await app.RestartAsync();
        var warned = await app.EventAsync("state.changed", s => s.Texts("warnings").Count > 0);

        Assert.StartsWith("Quest and map data could not be updated; the copy of", warned.Texts("warnings")[0], StringComparison.Ordinal);
        Assert.Equal("active", (await app.QuestAsync(Q.Sabotage)).Text("status"));
        Assert.Equal("customs", (await app.CallAsync("maps.get", new { map = "customs" })).Text("map"));
    }

    [Fact]
    public async Task The_answers_and_events_are_contract_shaped_json()
    {
        await using var app = await TestApp.StartAsync(game => Scenario.InRaid(game));

        var reply = await app.App.HandleAsync("""{"id":7,"method":"app.state","params":{}}""");
        using var document = JsonDocument.Parse(reply!);
        var result = document.RootElement.GetProperty("result");

        Assert.Equal(
            ["mode", "readLogs", "readScreenshots", "readTaskScreens", "autoUpdate", "blockWikiAds", "gameFolder", "screenshotFolder", "dataUpdated", "logsReadUntil", "raid", "warnings"],
            result.EnumerateObject().Select(p => p.Name));
        Assert.Equal(["map", "side", "startedAt", "online"], result.GetProperty("raid").EnumerateObject().Select(p => p.Name));
    }
}
