using System.Text.Json;
using TarkovApp.Core.Tests;
using TarkovApp.TaskScreens;

namespace TarkovApp.App.Tests;

/// <summary>Progress from Tasks screenshots, with a stand-in for the reading of the pictures.</summary>
public sealed class TaskScreenTests
{
    private const string Eleven = "2026-06-01 11:00:00";

    /// <summary>Delivery finished; Sabotage, Hunter and a quest nobody knows open.</summary>
    private static void Logs(FakeGame game)
    {
        var session = Scenario.Quests(game);
        session.Started("10:33:00", Q.Hunter);
    }

    private static Task<TestApp> Start(Func<AppOptions, AppOptions>? configure = null) =>
        TestApp.StartAsync(Logs, configure);

    private static ObjectiveLine Line(string id, bool done) => new(id, TextMatch.Matched, id, done, 0.99);

    private static TaskRow Row(string name, string? id, int? percent, params ObjectiveLine[] objectives) => new(
        name,
        id is null ? TextMatch.Unknown : TextMatch.Matched,
        id,
        id is null ? null : name,
        [],
        "Customs",
        "active!",
        percent,
        0.99,
        objectives.Length > 0,
        objectives);

    private static Func<TaskScreenResult> Screen(params TaskRow[] rows) => () => new TaskScreenResult(true, rows, []);

    private static Func<TaskScreenResult> Hunter(int percent, bool killed, bool looted) =>
        Screen(Row("Hunter", Q.Hunter, percent, Line(Q.Kill, killed), Line(Q.Loot, looted)));

    private static async Task<JsonElement> Read(TestApp app, string at, Func<TaskScreenResult> screen)
    {
        app.ClearEvents();
        app.TaskShot(at, screen);
        await app.App.SyncAsync();
        return Assert.Single(app.Events("taskscreen.read"));
    }

    private static async Task Apply(TestApp app, JsonElement read) =>
        await app.CallAsync("taskscreen.apply", new { id = read.Text("id") });

    private static async Task<JsonElement> Objective(TestApp app, string quest, string objective) =>
        (await app.CallAsync("quests.get", new { id = quest })).List("objectives").Single(o => o.Text("id") == objective);

    private static double? Percent(JsonElement quest) => quest.IsNull("gameProgress")
        ? null
        : quest.GetProperty("gameProgress").GetProperty("percent").GetDouble();

    [Fact]
    public async Task The_first_read_shows_what_it_read_and_waits_for_a_yes()
    {
        await using var app = await Start();

        var read = await Read(app, Eleven, () => new TaskScreenResult(
            true,
            [
                Row("Hunter", Q.Hunter, 40, Line(Q.Kill, true), Line(Q.Loot, false)),
                Row("Sabotage", Q.Sabotage, 0),
                Row("Delivery", Q.Delivery, 100),
                Row("Saboteur", Q.Supplies, 10) with { Match = TextMatch.Unclear, QuestId = null, QuestName = null },
            ],
            [new SkippedLine("The Punisher - Part 4", SkipReason.CutOff)]));

        Assert.Equal("pending", read.Text("state"));
        Assert.Equal(FakeGame.At(Eleven), read.GetProperty("takenAt").GetDateTimeOffset());
        Assert.Equal([Q.Hunter, Q.Sabotage], read.List("rows").Select(r => r.Text("questId")));
        Assert.Equal(["The Punisher - Part 4", "Delivery", "Saboteur"], read.List("skipped").Select(s => s.Text("text")));
        Assert.Contains("open quest", read.List("skipped")[1].Text("reason"));
        var pending = (await app.CallAsync("taskscreen.pending")).EnumerateArray().Single();
        Assert.Equal(read.Text("id"), pending.Text("id"));
        Assert.Null(Percent(await app.QuestAsync(Q.Hunter)));
        Assert.False((await Objective(app, Q.Hunter, Q.Kill)).Flag("done"));
        // every quest of the data, so that a quest which is only not open is not taken for an unknown one
        Assert.Contains(app.KnownQuests, q => q.Id == Q.Delivery);

        app.ClearEvents();
        var applied = await app.CallAsync("taskscreen.apply", new { id = read.Text("id") });

        Assert.Equal("applied", applied.Text("state"));
        Assert.Single(app.Events("quests.changed"));
        Assert.Empty((await app.CallAsync("taskscreen.pending")).EnumerateArray());
        var hunter = await app.QuestAsync(Q.Hunter);
        Assert.Equal((40, 1), (Percent(hunter), hunter.Number("objectivesDone")));
        Assert.Equal(FakeGame.At(Eleven), hunter.GetProperty("gameProgress").GetProperty("seenAt").GetDateTimeOffset());
        Assert.Equal(0, Percent(await app.QuestAsync(Q.Sabotage)));
        var kill = await Objective(app, Q.Hunter, Q.Kill);
        Assert.Equal((true, "screenshot", 3), (kill.Flag("done"), kill.Text("doneSource"), kill.Number("count")));
        var loot = await Objective(app, Q.Hunter, Q.Loot);
        Assert.Equal((false, "screenshot"), (loot.Flag("done"), loot.Text("doneSource")));
        Assert.Null(Percent(await app.QuestAsync(Q.Delivery))); // finished: the logs know better
    }

    [Fact]
    public async Task Later_reads_apply_themselves_and_can_be_undone()
    {
        await using var app = await Start();
        await Apply(app, await Read(app, Eleven, Hunter(40, killed: false, looted: false)));
        Assert.Equal(1, (await app.QuestAsync(Q.Sabotage)).Number("pinCount"));

        var read = await Read(app, "2026-06-01 11:10:00", Screen(Row("Sabotage", Q.Sabotage, 90, Line(Q.Plant, true))));

        Assert.Equal("applied", read.Text("state"));
        Assert.Equal(read.Text("id"), (await app.CallAsync("taskscreen.recent")).EnumerateArray().Single().Text("id"));
        var sabotage = await app.QuestAsync(Q.Sabotage);
        Assert.Equal((90, 0, 1), (Percent(sabotage), sabotage.Number("pinCount"), sabotage.Number("objectivesDone")));
        Assert.DoesNotContain(
            (await app.CallAsync("maps.get", new { map = "factory" })).List("pins"), p => p.Text("kind") == "objective");

        app.ClearEvents();
        Assert.Equal(JsonValueKind.Null, (await app.CallAsync("taskscreen.discard", new { id = read.Text("id") })).ValueKind);

        Assert.Single(app.Events("quests.changed"));
        Assert.Empty((await app.CallAsync("taskscreen.recent")).EnumerateArray());
        sabotage = await app.QuestAsync(Q.Sabotage);
        Assert.Equal((null, 1, 0), (Percent(sabotage), sabotage.Number("pinCount"), sabotage.Number("objectivesDone")));
        Assert.Equal(40, Percent(await app.QuestAsync(Q.Hunter))); // the earlier read holds
    }

    [Fact]
    public async Task The_newest_of_a_screenshot_and_a_tick_wins()
    {
        await using var app = await Start(); // the clock, which times the ticks, says 12:30
        await Apply(app, await Read(app, Eleven, Hunter(40, killed: true, looted: false)));
        await app.CallAsync("objectives.set", new { questId = Q.Hunter, objectiveId = Q.Kill, done = false, count = 2 });
        await app.CallAsync("objectives.set", new { questId = Q.Hunter, objectiveId = Q.Loot, done = true });

        var kill = await Objective(app, Q.Hunter, Q.Kill);
        Assert.Equal((false, "manual", 2), (kill.Flag("done"), kill.Text("doneSource"), kill.Number("count")));
        Assert.True((await Objective(app, Q.Hunter, Q.Loot)).Flag("done"));
        Assert.Null(Percent(await app.QuestAsync(Q.Hunter))); // older than the ticks

        await Read(app, "2026-06-01 12:45:00", Hunter(55, killed: false, looted: false));

        kill = await Objective(app, Q.Hunter, Q.Kill);
        Assert.Equal((false, "manual", 2), (kill.Flag("done"), kill.Text("doneSource"), kill.Number("count")));
        var loot = await Objective(app, Q.Hunter, Q.Loot);
        Assert.Equal((false, "screenshot"), (loot.Flag("done"), loot.Text("doneSource")));
        Assert.Equal(55, Percent(await app.QuestAsync(Q.Hunter)));
    }

    [Fact]
    public async Task A_quest_finished_after_the_screenshot_gets_nothing_from_it()
    {
        var session = (FakeSession?)null;
        await using var app = await TestApp.StartAsync(game =>
        {
            session = Scenario.Quests(game);
            session.Started("10:33:00", Q.Hunter);
        });
        await Apply(app, await Read(app, Eleven, Hunter(40, killed: false, looted: false)));

        session!.Finished("11:30:00", Q.Hunter);
        await app.App.SyncAsync();

        var hunter = await app.QuestAsync(Q.Hunter);
        Assert.Equal(("complete", null, 2), (hunter.Text("status"), Percent(hunter), hunter.Number("objectivesDone")));
        Assert.True((await Objective(app, Q.Hunter, Q.Kill)).Flag("done"));
    }

    [Fact]
    public async Task A_screenshot_of_the_other_mode_is_left_alone()
    {
        await using var app = await TestApp.StartAsync(game =>
        {
            Logs(game);
            var other = game.Session("2026-06-01 11:20:00");
            other.Mode("11:20:01", "Regular");
            other.Select("11:20:02");
        });

        var read = await Read(app, "2026-06-01 11:30:00", Hunter(40, killed: true, looted: true));

        Assert.Equal("discarded", read.Text("state"));
        Assert.Empty(read.List("rows"));
        Assert.Contains("PvP", read.List("skipped").Single().Text("reason"));
        Assert.Empty((await app.CallAsync("taskscreen.pending")).EnumerateArray());
        Assert.Null(Percent(await app.QuestAsync(Q.Hunter)));
    }

    [Fact]
    public async Task A_name_no_quest_has_is_offered_to_the_quest_without_a_name()
    {
        await using var app = await Start();

        var read = await Read(app, Eleven, Screen(Row("Honest Review", null, 80)));

        var choice = read.List("rows").Single().List("nameFor").Single();
        Assert.Equal((Q.Unknown, "Prapor"), (choice.Text("id"), choice.Text("trader")));
        await Apply(app, read);
        Assert.Null(Percent(await app.QuestAsync(Q.Unknown))); // not before the name is given

        await app.CallAsync("quests.name", new { id = Q.Unknown, name = "Honest Review" });

        var quest = await app.QuestAsync(Q.Unknown);
        Assert.Equal(("Honest Review", 80), (quest.Text("name"), Percent(quest)));
        await Read(app, "2026-06-01 11:05:00", Screen(Row("Sabotage", Q.Sabotage, 5)));
        Assert.Contains(app.KnownQuests, q => q.Id == Q.Unknown && q.Name == "Honest Review");
    }

    [Fact]
    public async Task A_name_no_quest_has_is_offered_only_to_a_quest_of_the_trader_in_the_picture()
    {
        await using var app = await Start();
        byte[] therapist = Picture(40), prapor = Picture(100), stranger = Picture(200);

        // The quest without a name is Prapor's. The offers for a new name in a row with this picture:
        async Task<int> Offers(string at, byte[] picture, params TaskRow[] others)
        {
            var read = await Read(app, at, Screen([.. others, Row("Honest Review", null, 80) with { TraderPicture = picture }]));
            return read.List("rows").Single(r => r.Text("name") == "Honest Review").List("nameFor").Count();
        }

        // No picture has been seen beside a known quest yet, so no trader can be ruled out.
        Assert.Equal(1, await Offers("2026-06-01 11:00:00", stranger));

        // Hunter is the Therapist's.
        Assert.Equal(0, await Offers("2026-06-01 11:05:00", therapist, Row("Hunter", Q.Hunter, 5) with { TraderPicture = therapist }));
        Assert.Equal(1, await Offers("2026-06-01 11:10:00", stranger));

        // Sabotage is Prapor's: from then on only a row with that picture can be Prapor's quest.
        Assert.Equal(1, await Offers("2026-06-01 11:15:00", prapor, Row("Sabotage", Q.Sabotage, 5) with { TraderPicture = prapor }));
        Assert.Equal(0, await Offers("2026-06-01 11:20:00", stranger));
    }

    private static byte[] Picture(byte shade) => [.. Enumerable.Repeat(shade, 432)];

    [Fact]
    public async Task Nothing_is_read_during_a_raid_and_nothing_taken_in_one()
    {
        var raid = (FakeSession?)null;
        await using var app = await TestApp.StartAsync(game =>
        {
            Logs(game);
            raid = Scenario.InRaid(game); // from 12:06
        });
        var before = app.TaskShot(Eleven, Hunter(40, killed: false, looted: false));
        app.TaskShot("2026-06-01 12:10:00", Hunter(80, killed: true, looted: true));

        await app.App.SyncAsync();
        Assert.Empty(app.ReadFiles);

        raid!.MatchOver("12:20:00", "bigmap", "SHORT1");
        await app.App.SyncAsync();

        Assert.Equal([before], app.ReadFiles);
        Assert.Single((await app.CallAsync("taskscreen.pending")).EnumerateArray());
    }

    [Fact]
    public async Task Older_screenshots_are_offered_once_and_read_when_wanted()
    {
        await using var app = new TestApp();
        Logs(app.Game);
        var month = app.TaskShot("2026-05-01 20:00:00", Hunter(10, killed: false, looted: false));
        var yesterday = app.TaskShot("2026-06-01 11:30:00", Hunter(60, killed: true, looted: false));
        var lastWeek = app.TaskShot("2026-05-28 20:00:00", Hunter(30, killed: false, looted: false));
        await app.RestartAsync();

        var offer = await app.CallAsync("taskscreen.existing");
        Assert.Equal((2, 14), (offer.Number("count"), offer.Number("days")));
        Assert.Empty(app.ReadFiles); // nothing is read without a yes
        var elsewhere = Directory.CreateDirectory(Path.Combine(app.DataFolder.Path, "elsewhere")).FullName;
        await app.CallAsync("settings.set", new { key = "screenshotFolder", value = elsewhere });
        Assert.Equal(JsonValueKind.Null, (await app.CallAsync("taskscreen.existing")).ValueKind); // not in this folder
        await app.CallAsync("settings.set", new { key = "screenshotFolder", value = "" });

        Assert.Equal(2, (await app.CallAsync("taskscreen.readExisting", new { read = true })).Number("count"));
        await app.App.SyncAsync();

        Assert.Equal([lastWeek, yesterday], app.ReadFiles);
        Assert.DoesNotContain(month, app.ReadFiles);
        Assert.Equal(2, (await app.CallAsync("taskscreen.pending")).GetArrayLength());
        Assert.Equal(JsonValueKind.Null, (await app.CallAsync("taskscreen.existing")).ValueKind);
    }

    [Fact]
    public async Task Reading_that_still_runs_on_the_folder_before_leaves_the_queued_ones_alone()
    {
        await using var app = new TestApp();
        Logs(app.Game);
        var first = app.TaskShot("2026-05-28 20:00:00", Hunter(30, killed: false, looted: false));
        var second = app.TaskShot("2026-06-01 11:30:00", Hunter(60, killed: true, looted: false));
        await app.RestartAsync();
        var elsewhere = Directory.CreateDirectory(Path.Combine(app.DataFolder.Path, "elsewhere")).FullName;
        await app.CallAsync("settings.set", new { key = "screenshotFolder", value = elsewhere });

        const string Slow = "2026-06-01[11-40] (9).png";
        using var reading = new ManualResetEventSlim();
        using var goOn = new ManualResetEventSlim();
        app.TaskScreens[Slow] = () =>
        {
            reading.Set();
            goOn.Wait(TimeSpan.FromSeconds(20));
            return Hunter(40, killed: false, looted: false)();
        };
        File.Copy(Path.Combine(app.Screenshots.Path, second), Path.Combine(elsewhere, Slow));
        var before = Task.Run(app.App.SyncAsync);
        Assert.True(reading.Wait(TimeSpan.FromSeconds(20)));

        await app.CallAsync("settings.set", new { key = "screenshotFolder", value = "" });
        Assert.Equal(2, (await app.CallAsync("taskscreen.readExisting", new { read = true })).Number("count"));
        goOn.Set();
        await before.ContinueWith(_ => { }, TaskScheduler.Default); // it may have been cancelled
        await app.App.SyncAsync();

        Assert.Equal([Slow, first, second], app.ReadFiles);
    }

    [Fact]
    public async Task A_declined_offer_reads_nothing_and_is_not_made_again()
    {
        await using var app = new TestApp();
        Logs(app.Game);
        app.TaskShot("2026-06-01 11:30:00", Hunter(60, killed: true, looted: false));
        await app.RestartAsync();

        await app.CallAsync("taskscreen.readExisting", new { read = false });
        await app.RestartAsync();
        await app.App.SyncAsync();

        Assert.Empty(app.ReadFiles);
        Assert.Equal(JsonValueKind.Null, (await app.CallAsync("taskscreen.existing")).ValueKind);
    }

    [Fact]
    public async Task A_restart_reads_what_was_taken_meanwhile_and_nothing_twice()
    {
        await using var app = await Start();
        var first = app.TaskShot(Eleven, Hunter(40, killed: false, looted: false));
        await app.App.SyncAsync();
        await app.App.DisposeAsync();
        var meanwhile = app.TaskShot("2026-06-01 11:45:00", Hunter(50, killed: false, looted: false));

        await app.RestartAsync();
        await app.App.SyncAsync();

        Assert.Equal([first, meanwhile], app.ReadFiles);
        Assert.Equal(2, (await app.CallAsync("taskscreen.pending")).GetArrayLength());
    }

    [Fact]
    public async Task What_is_taken_while_the_reading_is_off_is_not_read_later()
    {
        await using var app = await Start();
        await app.CallAsync("settings.set", new { key = "readTaskScreens", value = false });
        app.TaskShot(Eleven, Hunter(40, killed: false, looted: false));
        await app.App.SyncAsync();

        await app.CallAsync("settings.set", new { key = "readTaskScreens", value = true });
        var after = app.TaskShot("2026-06-01 11:45:00", Hunter(50, killed: false, looted: false));
        await app.App.SyncAsync();

        Assert.Equal([after], app.ReadFiles);
    }

    [Fact]
    public async Task A_half_written_file_is_tried_again()
    {
        await using var app = await Start(o => o with { TaskScreenRetries = [TimeSpan.Zero, TimeSpan.Zero] });
        var tries = 0;

        var read = await Read(app, Eleven, () => ++tries < 3
            ? throw new InvalidDataException("not all there")
            : Hunter(40, killed: false, looted: false)());

        Assert.Equal((3, "pending"), (tries, read.Text("state")));
        var broken = app.TaskShot("2026-06-01 11:10:00", () => throw new InvalidDataException("never there"));
        await app.App.SyncAsync();
        await app.App.SyncAsync();
        Assert.Equal(3, app.ReadFiles.Count(f => f == broken)); // one look with its two tries, then left alone
        Assert.Contains(app.Log, line => line.Contains(nameof(InvalidDataException)));
    }

    [Fact]
    public async Task No_text_recognition_is_said_once_and_the_file_is_kept_for_later()
    {
        await using var app = await Start();
        var shot = app.TaskShot(Eleven, () => throw new InvalidOperationException("no language"));

        await app.App.SyncAsync();
        await app.App.SyncAsync();

        Assert.Single(app.ReadFiles);
        var warnings = (await app.CallAsync("app.state")).Texts("warnings");
        Assert.Contains(warnings, w => w.Contains("text recognition"));
        app.TaskScreens[shot] = Hunter(40, killed: false, looted: false);
        await app.RestartAsync();
        await app.App.SyncAsync();
        Assert.Single((await app.CallAsync("taskscreen.pending")).EnumerateArray());
    }
}
