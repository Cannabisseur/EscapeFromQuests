using TarkovApp.Core.Tests;

namespace TarkovApp.App.Tests;

public sealed class QuestTests
{
    private static Task<TestApp> WithQuests() => TestApp.StartAsync(game => Scenario.Quests(game));

    [Fact]
    public async Task List_joins_the_data_with_what_the_logs_say()
    {
        await using var app = await WithQuests();

        var rows = (await app.CallAsync("quests.list")).EnumerateArray().ToDictionary(r => r.Text("id")!);

        Assert.Equal(("complete", "log"), (rows[Q.Delivery].Text("status"), rows[Q.Delivery].Text("source")));
        Assert.Equal(FakeGame.At("2026-06-01 10:30:00"), rows[Q.Delivery].GetProperty("since").GetDateTimeOffset());
        Assert.Equal((2, 2, 0), (rows[Q.Delivery].Number("objectivesDone"), rows[Q.Delivery].Number("objectivesTotal"), rows[Q.Delivery].Number("pinCount")));
        Assert.Equal(("Delivery", "Prapor", "pickup", "side"), (rows[Q.Delivery].Text("name"), rows[Q.Delivery].GetProperty("trader").Text("name"), rows[Q.Delivery].Text("type"), rows[Q.Delivery].Text("group")));
        Assert.True(rows[Q.Delivery].Flag("known"));
        Assert.True(rows[Q.Delivery].IsNull("gameProgress"));

        Assert.Equal(("active", "plant", 1), (rows[Q.Sabotage].Text("status"), rows[Q.Sabotage].Text("type"), rows[Q.Sabotage].Number("pinCount")));
        Assert.Equal(["factory"], rows[Q.Sabotage].List("maps").Select(m => m.Text("map")));

        // the level is only known to be at least 5, so a level 10 rule cannot be called met
        Assert.Equal(("locked", "none"), (rows[Q.Hunter].Text("status"), rows[Q.Hunter].Text("source")));
        Assert.Equal("elimination", rows[Q.Hunter].Text("type"));
        Assert.Equal("available", rows[Q.Supplies].Text("status"));
        Assert.Equal("locked", rows[Q.LastStop].Text("status"));
        Assert.Equal("locked", rows[Q.Checkup].Text("status")); // loyalty is not in the logs

        var unknown = rows[Q.Unknown];
        Assert.False(unknown.Flag("known"));
        Assert.Equal(("Unknown quest", "Prapor", "active", "log"), (unknown.Text("name"), unknown.GetProperty("trader").Text("name"), unknown.Text("status"), unknown.Text("source")));
    }

    [Fact]
    public async Task The_other_factions_quests_are_left_out_once_the_logs_show_one()
    {
        await using var app = await TestApp.StartAsync(game =>
        {
            var session = Scenario.Quests(game);
            session.Started("10:40:00", Q.Usec);
        });

        var ids = (await app.CallAsync("quests.list")).EnumerateArray().Select(r => r.Text("id")).ToList();

        Assert.Contains(Q.Usec, ids);
        Assert.DoesNotContain(Q.Bear, ids);
    }

    [Fact]
    public async Task Get_gives_objectives_requirements_and_rewards()
    {
        await using var app = await WithQuests();

        var delivery = await app.CallAsync("quests.get", new { id = Q.Delivery });
        Assert.Equal("https://escapefromtarkov.fandom.com/wiki/Quest", delivery.Text("wikiUrl"));
        Assert.Equal("https://assets.tarkov.dev/quest.webp", delivery.Text("imageUrl"));
        Assert.True(delivery.IsNull("description"));
        var objectives = delivery.List("objectives");
        Assert.Equal([true, true, false], objectives.Select(o => o.Flag("done"))); // the optional one is not claimed
        Assert.True(objectives[0].IsNull("doneSource"));
        Assert.Equal((1, 1), (objectives[0].Number("count"), objectives[0].Number("target")));
        Assert.Empty(objectives[0].List("pinIds")); // finished quests have no pins
        Assert.Equal(["experience", "standing", "item", "unlock", "unlock"], delivery.List("rewards").Select(r => r.Text("kind")));
        Assert.Equal("Roubles", delivery.List("rewards")[2].GetProperty("item").Text("name"));

        var hunter = await app.CallAsync("quests.get", new { id = Q.Hunter });
        var requirements = hunter.List("requirements").ToDictionary(r => r.Text("kind")!);
        Assert.True(requirements["quest"].Flag("met"));
        Assert.Equal(Q.Delivery, requirements["quest"].Text("questId"));
        Assert.True(requirements["level"].IsNull("met"));
        var loot = hunter.List("objectives").Single(o => o.Text("id") == Q.Loot);
        Assert.True(loot.Flag("anyItem"));
        Assert.True(loot.Flag("foundInRaid"));
        Assert.Equal(["Roubles", "MS2000 Marker"], loot.List("items").Select(i => i.Text("name")));
        Assert.False(hunter.List("objectives").Single(o => o.Text("id") == Q.Kill).Flag("anyItem"));

        var sabotage = await app.CallAsync("quests.get", new { id = Q.Sabotage });
        Assert.Equal(["objective:factory:" + Q.Plant + ":0"], sabotage.List("objectives")[0].Texts("pinIds"));

        var unknown = await app.CallAsync("quests.get", new { id = Q.Unknown });
        Assert.False(unknown.Flag("known"));
        Assert.Empty(unknown.List("objectives"));
        Assert.Equal("There is no such quest.", await app.ErrorAsync("quests.get", new { id = "nothing" }));
    }

    [Fact]
    public async Task Override_sets_a_status_and_takes_it_back()
    {
        await using var app = await WithQuests();
        app.ClearEvents();

        var row = await app.CallAsync("quests.override", new { id = Q.Supplies, status = "complete" });

        Assert.Equal(("complete", "manual"), (row.Text("status"), row.Text("source")));
        Assert.Single(app.Events("quests.changed"));
        Assert.Equal("complete", (await app.QuestAsync(Q.Supplies)).Text("status"));

        await app.RestartAsync();
        Assert.Equal(("complete", "manual"), ((await app.QuestAsync(Q.Supplies)).Text("status"), (await app.QuestAsync(Q.Supplies)).Text("source")));

        row = await app.CallAsync("quests.override", new { id = Q.Supplies, status = (string?)null });
        Assert.Equal(("available", "none"), (row.Text("status"), row.Text("source")));
        Assert.Equal("There is no such quest.", await app.ErrorAsync("quests.override", new { id = "nothing", status = "active" }));
        Assert.Equal("There is no such status.", await app.ErrorAsync("quests.override", new { id = Q.Supplies, status = "done" }));
    }

    [Fact]
    public async Task A_status_set_by_hand_holds_until_a_newer_message_even_with_a_slow_clock()
    {
        var session = (FakeSession?)null;
        await using var app = await TestApp.StartAsync(game => session = Scenario.Quests(game));
        app.Clock.Now = FakeGame.At("2026-06-01 09:00:00"); // behind the server's time of the messages

        var row = await app.CallAsync("quests.override", new { id = Q.Delivery, status = "active" });
        Assert.Equal(("active", "manual"), (row.Text("status"), row.Text("source")));

        session!.Finished("11:00:00", Q.Delivery);
        await app.App.SyncAsync();

        row = await app.QuestAsync(Q.Delivery);
        Assert.Equal(("complete", "log"), (row.Text("status"), row.Text("source")));
    }

    [Fact]
    public async Task Objectives_are_ticked_and_counted_by_hand()
    {
        await using var app = await WithQuests();
        app.ClearEvents();

        var detail = await app.CallAsync("objectives.set", new { questId = Q.Sabotage, objectiveId = Q.Plant, done = true, count = 1 });

        var plant = detail.List("objectives")[0];
        Assert.Equal((true, "manual", 1), (plant.Flag("done"), plant.Text("doneSource"), plant.Number("count")));
        Assert.Equal((1, 0), (detail.Number("objectivesDone"), detail.Number("pinCount"))); // its pin is gone
        Assert.DoesNotContain((await app.CallAsync("maps.get", new { map = "factory" })).List("pins"), p => p.Text("kind") == "objective");
        Assert.Single(app.Events("quests.changed"));

        detail = await app.CallAsync("objectives.set", new { questId = Q.Sabotage, objectiveId = Q.Plant, done = false, count = 0 });
        Assert.Equal((false, "manual"), (detail.List("objectives")[0].Flag("done"), detail.List("objectives")[0].Text("doneSource")));
        Assert.Equal(1, detail.Number("pinCount"));

        // the count stays within the target, and "done" alone fills it
        detail = await app.CallAsync("objectives.set", new { questId = Q.Hunter, objectiveId = Q.Loot, done = false, count = 99 });
        Assert.Equal(4, detail.List("objectives").Single(o => o.Text("id") == Q.Loot).Number("count"));
        detail = await app.CallAsync("objectives.set", new { questId = Q.Hunter, objectiveId = Q.Kill, done = true });
        Assert.Equal(3, detail.List("objectives").Single(o => o.Text("id") == Q.Kill).Number("count"));

        await app.RestartAsync();
        detail = await app.CallAsync("quests.get", new { id = Q.Hunter });
        Assert.True(detail.List("objectives").Single(o => o.Text("id") == Q.Kill).Flag("done"));

        Assert.Equal("The quest has no such objective.", await app.ErrorAsync("objectives.set", new { questId = Q.Hunter, objectiveId = Q.Plant, done = true }));
        Assert.Equal("There is no such quest.", await app.ErrorAsync("objectives.set", new { questId = Q.Unknown, objectiveId = Q.Plant, done = true }));
    }

    [Fact]
    public async Task A_quest_the_data_does_not_know_can_be_named()
    {
        await using var app = await WithQuests();
        app.ClearEvents();

        var row = await app.CallAsync("quests.name", new { id = Q.Unknown, name = "  Skier parts  " });

        Assert.Equal(("Skier parts", false), (row.Text("name"), row.Flag("known")));
        Assert.Single(app.Events("quests.changed"));
        await app.RestartAsync();
        Assert.Equal("Skier parts", (await app.QuestAsync(Q.Unknown)).Text("name"));

        Assert.Equal("Unknown quest", (await app.CallAsync("quests.name", new { id = Q.Unknown, name = "" })).Text("name"));
        Assert.Equal("tarkov.dev names this quest.", await app.ErrorAsync("quests.name", new { id = Q.Delivery, name = "Mine" }));
        Assert.Equal("There is no such quest.", await app.ErrorAsync("quests.name", new { id = "nothing", name = "Mine" }));
        Assert.StartsWith("A name is one line", await app.ErrorAsync("quests.name", new { id = Q.Unknown, name = new string('x', 81) }), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Suggestions_are_the_quests_that_must_have_been_finished()
    {
        await using var app = await WithQuests();

        // Sabotage runs, so Hunter before it was finished; Delivery before that has its own message
        var suggestion = Assert.Single((await app.CallAsync("quests.suggestions")).EnumerateArray());

        Assert.Equal((Q.Hunter, "Hunter"), (suggestion.Text("id"), suggestion.Text("name")));
        Assert.Equal("\"Sabotage\" needs this one finished, and has already started.", suggestion.Text("reason"));

        await app.CallAsync("quests.override", new { id = Q.Hunter, status = "complete" });
        Assert.Empty((await app.CallAsync("quests.suggestions")).EnumerateArray());
    }

    [Fact]
    public async Task Suggestions_follow_the_chain_and_skip_what_the_player_has_decided()
    {
        await using var app = await TestApp.StartAsync(game =>
        {
            var session = Scenario.Menu(game);
            session.Started("12:01:00", Q.LastStop);
            session.Started("12:02:00", Q.Checkup); // needs Delivery only "active": proves nothing
        });

        var all = (await app.CallAsync("quests.suggestions")).EnumerateArray().ToList();

        Assert.Equal([Q.Delivery, Q.Hunter, Q.Sabotage], all.Select(s => s.Text("id")));
        Assert.Equal("It comes before \"Last stop\", which has already started.", all[0].Text("reason"));

        await app.CallAsync("quests.override", new { id = Q.Hunter, status = "locked" });
        var after = (await app.CallAsync("quests.suggestions")).EnumerateArray().Select(s => s.Text("id")).ToList();
        Assert.Equal([Q.Delivery, Q.Sabotage], after);
    }

    [Fact]
    public async Task A_suggestion_set_aside_stays_away_until_the_character_is_reset()
    {
        await using var app = await TestApp.StartAsync(game => Scenario.Menu(game).Started("12:01:00", Q.LastStop));
        async Task<List<string?>> Suggested() =>
            [.. (await app.CallAsync("quests.suggestions")).EnumerateArray().Select(s => s.Text("id"))];

        var left = await app.CallAsync("quests.dismissSuggestion", new { id = Q.Hunter });
        Assert.Equal([Q.Delivery, Q.Sabotage], left.EnumerateArray().Select(s => s.Text("id")));
        await app.RestartAsync();
        Assert.Equal([Q.Delivery, Q.Sabotage], await Suggested());
        Assert.Equal("There is no such quest.", await app.ErrorAsync("quests.dismissSuggestion", new { id = "nothing" }));

        // a new character has not been asked anything yet
        var later = app.Game.Session("2026-06-01 13:00:00");
        later.Mode("13:00:01", "Pve");
        later.Create("13:00:02");
        later.Select("13:00:05");
        later.Started("13:01:00", Q.LastStop);
        await app.App.SyncAsync();
        Assert.Equal([Q.Delivery, Q.Hunter, Q.Sabotage], await Suggested());
    }

    [Fact]
    public async Task New_messages_raise_quests_changed_and_raid_lines_do_not()
    {
        var session = (FakeSession?)null;
        await using var app = await TestApp.StartAsync(game => session = Scenario.Menu(game));
        app.ClearEvents();

        session!.Enter("12:05:00", "12:06:00", "bigmap", "SHORT1");
        await app.App.SyncAsync();
        Assert.NotEmpty(app.Events("raid.changed"));
        Assert.Empty(app.Events("quests.changed"));

        session.Started("12:10:00", Q.Supplies);
        await app.App.SyncAsync();
        Assert.Single(app.Events("quests.changed"));
        Assert.Equal("active", (await app.QuestAsync(Q.Supplies)).Text("status"));
    }
}
