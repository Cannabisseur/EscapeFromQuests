using System.Text.Json;
using TarkovApp.Core.Tests;
using TarkovApp.TaskScreens;

namespace TarkovApp.App.Tests;

/// <summary>Quests the data does not have yet: Guides\extra-quests.json and how it joins the logs.</summary>
public sealed class ExtraQuestTests
{
    private const string Prapor = "54cb50c76803fa8b248b4571";
    private const string Therapist = "54cb57776803fa99248b456e";
    private const string Peacekeeper = "5935c25fb3acc3127c3d8cd9";
    private const string Mechanic = "5a7c2eca46aef81a7ca2145d";
    private const string Ragman = "5ac3b934156ae10c4430e83c";
    private const string Jaeger = "5c0647fdd443bc2504c2d371";

    private const string Retreat = "6afff81825e7cd0e1237ebb5"; // the game's
    private const string Trails = "6afff81825e7cd0e1237ebbb"; // the game's
    private const string Third = "ff000000000000000000e003"; // invented
    private const string Fourth = "ff000000000000000000e004";
    private const string Elsewhere = "ff000000000000000000e005";

    private static readonly string[] AfterTrails =
    [
        "The Guiding Hand - In Beast's Skin", "The Guiding Hand - The Mark", "The Guiding Hand - Blind Ones",
        "The Guiding Hand - Master of the Dark",
    ];

    [Fact]
    public void The_file_holds_together()
    {
        var book = ExtraQuests.Book;
        string[] maps = ["customs", "woods", "lighthouse", "shoreline", "reserve", "interchange", "end-of-the-line"];
        Assert.Equal(book.Quests.Count, book.Quests.Select(q => q.Key).Distinct().Count());
        var used = new HashSet<string>();
        foreach (var quest in book.Quests)
        {
            Assert.Contains(quest.Trader, new[] { Prapor, Therapist, Peacekeeper, Mechanic, Ragman, Jaeger });
            Assert.All(quest.After, key => Assert.Contains(book.Quests, q => q.Key == key));
            Assert.NotEmpty(quest.Steps);
            Assert.Equal(quest.Steps.Count, quest.Steps.Select(s => s.Id).Distinct().Count());
            Assert.All(quest.Steps.SelectMany(s => s.Maps), map => Assert.Contains(map, maps));
            // no name of one quest may be another's
            Assert.All(quest.Aliases.Prepend(quest.Name), name => Assert.Single(book.Quests, q => q.IsCalled(name)));

            foreach (var (sources, confirmed) in quest.Steps.Select(s => (s.Sources, s.Confirmed)).Prepend((quest.Sources, quest.Confirmed)))
            {
                Assert.NotEmpty(sources);
                Assert.All(sources, source => Assert.True(book.Sources.ContainsKey(source), $"{quest.Key}: {source}"));
                if (confirmed)
                {
                    Assert.True(sources.Select(s => book.Sources[s].Group).Distinct().Count() >= 2, $"{quest.Key} rests on one group");
                }

                used.UnionWith(sources);
            }
        }

        Assert.Empty(book.Sources.Keys.Except(used));
        Assert.All(book.Sources.Values, source => Assert.StartsWith("https://", source.Url));
        Assert.Equal(
            [$"{Retreat} failed-retreat", $"{Trails} trails"],
            book.Quests.Where(q => q.Id is not null).Select(q => $"{q.Id} {q.Key}"));
    }

    [Fact]
    public async Task A_quest_with_a_certain_id_has_its_name_and_steps_from_guides()
    {
        await using var app = await TestApp.StartAsync(Line);

        var rows = await RowsAsync(app);
        Assert.Equal(("The Guiding Hand - Failed Retreat", false, true, "complete"),
            (rows[Retreat].Text("name"), rows[Retreat].Flag("known"), rows[Retreat].Flag("fromGuides"), rows[Retreat].Text("status")));
        Assert.Equal(["reserve"], rows[Retreat].List("maps").Select(m => m.Text("map")));
        Assert.Equal("The Guiding Hand - Trails", rows[Trails].Text("name"));

        var guide = await app.CallAsync("guide.get", new { id = Retreat });
        Assert.Equal(3, guide.List("steps").Count());
        Assert.All(guide.List("steps"), step =>
        {
            Assert.Equal(("guides", true, true), (step.Text("source"), step.Flag("done"), step.Flag("confirmed")));
            Assert.StartsWith("guide:failed-retreat:", step.Text("objectiveId"));
        });

        // the player's own name goes on top, and the steps stay
        var renamed = await app.CallAsync("quests.name", new { id = Retreat, name = "The barracks one" });
        Assert.Equal(("The barracks one", true), (renamed.Text("name"), renamed.Flag("fromGuides")));
    }

    [Fact]
    public async Task A_quest_without_a_certain_id_joins_by_the_name_and_the_trader()
    {
        await using var app = await TestApp.StartAsync(Line);

        var rows = await RowsAsync(app);
        Assert.Equal(("Unknown quest", false), (rows[Third].Text("name"), rows[Third].Flag("fromGuides")));
        Assert.Equal(AfterTrails, rows[Third].Texts("likelyNames"));
        Assert.Empty(rows[Elsewhere].Texts("likelyNames")); // Junction Station waits for Invitation
        var before = await app.CallAsync("guide.get", new { id = Third });
        Assert.Empty(before.List("steps"));
        Assert.Contains("The Guiding Hand - Blind Ones", before.Text("missing"));

        var named = await app.CallAsync("quests.name", new { id = Third, name = "blind ones" });
        Assert.Equal(("blind ones", true), (named.Text("name"), named.Flag("fromGuides")));
        Assert.Empty(named.Texts("likelyNames"));
        Assert.Equal(
            AfterTrails.Where(name => !name.EndsWith("Blind Ones", StringComparison.Ordinal)),
            (await RowsAsync(app))[Fourth].Texts("likelyNames"));

        var step = Assert.Single((await app.CallAsync("guide.get", new { id = Third })).List("steps"));
        Assert.Equal(("guides", false), (step.Text("source"), step.Flag("done")));
        await app.CallAsync("objectives.set", new { questId = Third, objectiveId = step.Text("objectiveId"), done = true });
        Assert.True(Assert.Single((await app.CallAsync("guide.get", new { id = Third })).List("steps")).Flag("done"));

        // the same name from another trader is another quest
        var other = await app.CallAsync("quests.name", new { id = Elsewhere, name = "Blind Ones" });
        Assert.False(other.Flag("fromGuides"));
    }

    [Fact]
    public async Task The_data_wins_once_it_has_the_quest()
    {
        var app = new TestApp();
        await using var _ = app;
        Line(app.Game);
        FakeData.ServeMore(app.Server, new MoreQuest(Retreat, "As the data has it", [], [FakeData.Visit("ff0000000000000000000e04", "m-customs")]));
        await app.RestartAsync();

        var row = (await RowsAsync(app))[Retreat];
        Assert.Equal(("As the data has it", true, false), (row.Text("name"), row.Flag("known"), row.Flag("fromGuides")));
        var step = Assert.Single((await app.CallAsync("guide.get", new { id = Retreat })).List("steps"));
        Assert.Equal("data", step.Text("source"));
    }

    [Fact]
    public async Task A_Tasks_screenshot_names_an_extra_quest_and_adds_its_own_steps()
    {
        const string blind = "The Guiding Hand - Blind Ones";
        await using var app = await TestApp.StartAsync(Line);
        app.ClearEvents();
        app.TaskShot("2026-06-01 11:00:00", () => new TaskScreenResult(
            true,
            [
                Seen(blind, new ObjectiveLine("Eliminate the targets", TextMatch.Unknown, null, false, 0.9)),
                Seen("The Guiding Hand - Failed Retreat"),
            ],
            []));
        await app.App.SyncAsync();
        var read = Assert.Single(app.Events("taskscreen.read"));

        // the reader is told the names of the quests joined by their id
        Assert.Contains(app.KnownQuests, q => q.Id == Retreat && q.Name == "The Guiding Hand - Failed Retreat");
        Assert.Equal(Retreat, read.List("rows")[1].Text("questId"));
        var offered = read.List("rows")[0].List("nameFor").Select(c => c.Text("id")).ToList();
        Assert.Contains(Third, offered);
        Assert.DoesNotContain(Retreat, offered);

        await app.CallAsync("quests.name", new { id = Third, name = blind });
        await app.CallAsync("taskscreen.apply", new { id = read.Text("id") });
        var steps = (await app.CallAsync("guide.get", new { id = Third })).List("steps");
        Assert.Equal(["guides", "screenshot"], steps.Select(s => s.Text("source")));

        // a status set by hand keeps the trader, and so the join by name
        var done = await app.CallAsync("quests.override", new { id = Third, status = "complete" });
        Assert.Equal(("complete", true), (done.Text("status"), done.Flag("fromGuides")));
    }

    [Fact]
    public async Task One_not_in_the_logs_is_listed_for_the_wiki_alone()
    {
        await using var app = await TestApp.StartAsync(Line);

        var (wiki, replaced) = await NotSeenAsync(app);
        // the two the logs have by their ids stand aside for those
        Assert.Equal(ExtraQuests.Book.Quests.Count - 2, wiki.Count);
        Assert.Equal((Retreat, Trails), (replaced["guide:failed-retreat"], replaced["guide:trails"]));
        var row = wiki["guide:blind-ones"];
        Assert.Equal(
            ("The Guiding Hand - Blind Ones", "notSeen", "none", false, true, 0),
            (row.Text("name"), row.Text("status"), row.Text("source"), row.Flag("known"), row.Flag("fromGuides"),
                row.Number("objectivesTotal")));
        Assert.Equal(Jaeger, row.GetProperty("trader").Text("id"));
        Assert.Equal(["woods", "lighthouse", "reserve"], row.List("maps").Select(m => m.Text("map")));

        // nowhere else
        var listed = (await app.CallAsync("quests.list")).EnumerateArray().ToList();
        Assert.DoesNotContain(listed, r => r.Text("id")!.StartsWith("guide:", StringComparison.Ordinal) || r.Text("status") == "notSeen");
        var needed = (await app.CallAsync("items.needed", new { scope = "all" })).GetRawText();
        Assert.DoesNotContain("guide:", needed);
        Assert.DoesNotContain("guide:", (await app.CallAsync("quests.suggestions")).GetRawText());
    }

    [Fact]
    public async Task One_not_in_the_logs_shows_its_steps_its_line_and_its_wiki_page()
    {
        await using var app = await TestApp.StartAsync(Line);

        var detail = await app.CallAsync("quests.get", new { id = "guide:blind-ones" });
        Assert.Equal(("guide:blind-ones", "notSeen"), (detail.Text("id"), detail.Text("status")));
        // the quest before it is the player's, so the link leads there
        var before = Assert.Single(detail.List("requirements"));
        Assert.Equal(("Complete The Guiding Hand - Trails", Trails, true), (before.Text("text"), before.Text("questId"), before.Flag("met")));
        Assert.StartsWith("28,000 XP", Assert.Single(detail.List("rewards")).Text("text"));
        Assert.Empty(detail.List("objectives"));

        var invitation = await app.CallAsync("quests.get", new { id = "guide:invitation" });
        var earlier = Assert.Single(invitation.List("requirements"));
        Assert.Equal(("guide:beasts-skin", true), (earlier.Text("questId"), earlier.IsNull("met")));
        Assert.Equal(
            ["guide:price-of-scientific-discovery", "guide:reserve-reconnaissance", "guide:junction-station",
                "guide:risk-management", "guide:suspicious-med-history"],
            invitation.List("unlocks").Select(u => u.Text("id")));

        // the wiki's own names for the pages
        var comma = await app.CallAsync("quests.get", new { id = "guide:stirred-not-shaken" });
        Assert.Equal("https://escapefromtarkov.fandom.com/wiki/Stirred%2C_Not_Shaken", comma.Text("wikiUrl"));
        foreach (var quest in ExtraQuests.Book.Quests)
        {
            Assert.True(WikiPolicy.IsWikiPage(WikiPolicy.PageOf(quest.Name)), quest.Name);
            Assert.Equal(quest.Name.Replace(' ', '_'), WikiPolicy.PageTitle(WikiPolicy.PageOf(quest.Name)));
        }

        var guide = await app.CallAsync("guide.get", new { id = "guide:reserve-comms" });
        var step = Assert.Single(guide.List("steps"));
        Assert.Equal(
            ("guide:reserve-comms", "guides", false, false),
            (guide.Text("questId"), step.Text("source"), step.Flag("done"), step.Flag("confirmed")));
        Assert.StartsWith("guide:reserve-comms:", step.Text("objectiveId"));
        Assert.Equal(["end-of-the-line"], step.List("maps").Select(m => m.Text("map")));
        Assert.Equal("End of the Line", step.List("maps")[0].Text("name"));
        Assert.Contains("From player guides", guide.Text("missing"));
        Assert.Contains("\"Name it\"", guide.Text("missing"));
        // an old link to one the logs have answers with that quest's own guide
        var trails = await app.CallAsync("guide.get", new { id = "guide:trails" });
        Assert.Equal(Trails, trails.Text("questId"));
    }

    [Fact]
    public async Task With_none_of_them_in_the_logs_every_one_is_in_the_wiki()
    {
        await using var app = await TestApp.StartAsync();

        var (wiki, replaced) = await NotSeenAsync(app);
        Assert.Equal(ExtraQuests.Book.Quests.Count, wiki.Count);
        Assert.Empty(replaced);
        // the game's id is known for this one, so nothing is asked of the player
        Assert.Contains("by itself", (await app.CallAsync("guide.get", new { id = "guide:trails" })).Text("missing"));
        Assert.Empty((await app.CallAsync("quests.get", new { id = "guide:failed-retreat" })).List("requirements"));
        Assert.DoesNotContain("guide:", (await app.CallAsync("maps.list")).GetRawText());
        Assert.DoesNotContain("guide:", (await app.CallAsync("maps.get", new { map = "end-of-the-line" })).GetRawText());
        Assert.DoesNotContain("guide:", (await app.CallAsync("story.list")).GetRawText());
    }

    [Fact]
    public async Task Nothing_can_be_ticked_or_kept_on_one_not_in_the_logs()
    {
        await using var app = await TestApp.StartAsync(Line);
        app.Screenshot("2026-06-01 11:00:00");
        var shot = (await app.CallAsync("guide.screenshots")).EnumerateArray().First().Text("id");
        const string quest = "guide:blind-ones";
        var step = (await app.CallAsync("guide.get", new { id = quest })).List("steps")[0].Text("objectiveId");

        foreach (var (method, parameters) in new (string, object)[]
        {
            ("objectives.set", new { questId = quest, objectiveId = step, done = true }),
            ("quests.override", new { id = quest, status = "active" }),
            ("quests.name", new { id = quest, name = "Mine" }),
            ("guide.setNote", new { questId = quest, objectiveId = (string?)null, text = "a note" }),
            ("guide.setNote", new { questId = quest, objectiveId = step, text = "a note" }),
            ("guide.addPicture", new { questId = quest, objectiveId = step, screenshot = shot }),
            ("spot.save", new { questId = quest, objectiveId = step, screenshot = shot }),
        })
        {
            Assert.Equal("There is no such quest.", await app.ErrorAsync(method, parameters));
        }

        Assert.Null((await app.CallAsync("guide.get", new { id = quest })).Text("note"));
    }

    [Fact]
    public async Task One_gives_way_once_the_player_names_it()
    {
        await using var app = await TestApp.StartAsync(Line);

        await app.CallAsync("quests.name", new { id = Third, name = "blind ones" });

        var (wiki, replaced) = await NotSeenAsync(app);
        Assert.False(wiki.ContainsKey("guide:blind-ones"));
        Assert.Equal(Third, replaced["guide:blind-ones"]);
        // an old link leads to the player's quest, which has the wiki page of the guides' name
        var detail = await app.CallAsync("quests.get", new { id = "guide:blind-ones" });
        Assert.Equal((Third, "active"), (detail.Text("id"), detail.Text("status")));
        Assert.Equal("https://escapefromtarkov.fandom.com/wiki/The_Guiding_Hand_-_Blind_Ones", detail.Text("wikiUrl"));
        Assert.Equal(Third, (await app.CallAsync("guide.get", new { id = "guide:blind-ones" })).Text("questId"));

        // and a page reached inside the wiki is that quest's, or the entry's
        var wikiView = app.App.CreateWiki(new FakeSurface());
        wikiView.Handle("""{"id":1,"method":"wiki.show","params":{"url":"https://escapefromtarkov.fandom.com/wiki/Root","x":0,"y":0,"width":9,"height":9}}""");
        wikiView.NavigationStarting(1, detail.Text("wikiUrl")!, true, false);
        Assert.Equal([Third], app.Events("wiki.changed")[^1].Texts("questIds"));
        wikiView.NavigationStarting(2, "https://escapefromtarkov.fandom.com/wiki/Strategic_Reserve_-_Bunker", true, false);
        Assert.Equal(["guide:reserve-bunker"], app.Events("wiki.changed")[^1].Texts("questIds"));

        // a name taken back brings the entry back
        await app.CallAsync("quests.name", new { id = Third, name = "" });
        Assert.True((await NotSeenAsync(app)).Wiki.ContainsKey("guide:blind-ones"));
    }

    [Fact]
    public async Task One_gives_way_to_a_quest_of_the_data_of_that_name_and_trader()
    {
        var app = new TestApp();
        await using var _ = app;
        FakeData.ServeMore(
            app.Server,
            new MoreQuest("ff000000000000000000e006", "Dead Land", [], []) { Trader = Jaeger },
            new MoreQuest("ff000000000000000000e007", "Junction Station", [], []), // another trader's
            new MoreQuest(Trails, "Under another name", [], []));
        await app.RestartAsync();

        var (wiki, replaced) = await NotSeenAsync(app);
        Assert.Equal("ff000000000000000000e006", replaced["guide:dead-land"]); // by an alias
        Assert.Equal(Trails, replaced["guide:trails"]); // by the id
        Assert.True(wiki.ContainsKey("guide:junction-station"));
        Assert.Equal("ff000000000000000000e006", (await app.CallAsync("guide.get", new { id = "guide:dead-land" })).Text("questId"));
        Assert.Equal("Dead Land", (await app.CallAsync("quests.get", new { id = "guide:dead-land" })).Text("name"));
        // the line's links go to the data's quest
        var next = await app.CallAsync("quests.get", new { id = "guide:sunset-1" });
        Assert.Equal("ff000000000000000000e006", Assert.Single(next.List("requirements")).Text("questId"));
    }

    private static async Task<(Dictionary<string, JsonElement> Wiki, Dictionary<string, string> Replaced)> NotSeenAsync(TestApp app)
    {
        var answer = await app.CallAsync("quests.notSeen");
        return (
            answer.List("quests").ToDictionary(r => r.Text("id")!),
            answer.List("replaced").ToDictionary(r => r.Text("id")!, r => r.Text("questId")!));
    }

    // an opened row of a quest the reader does not know
    private static TaskRow Seen(string name, params ObjectiveLine[] lines) =>
        new(name, TextMatch.Unknown, null, null, [], "Woods", "active!", null, 0.9, lines.Length > 0, lines);

    // Jaeger's first two quests done, then two more of his and one of Ragman started
    private static void Line(FakeGame game)
    {
        var session = game.Session("2026-06-01 10:00:00");
        session.Mode("10:00:01", "Pve");
        session.Select("10:00:02");
        Send(session, "10:01:00", Retreat, 10, Jaeger);
        Send(session, "10:20:00", Retreat, 12, Jaeger);
        Send(session, "10:21:00", Trails, 10, Jaeger);
        Send(session, "10:40:00", Trails, 12, Jaeger);
        Send(session, "10:41:00", Third, 10, Jaeger);
        Send(session, "10:41:01", Fourth, 10, Jaeger);
        Send(session, "10:41:02", Elsewhere, 10, Ragman);
    }

    private static void Send(FakeSession session, string time, string quest, int type, string trader)
    {
        var id = $"{type:x2}{quest[2..]}";
        session.Push(time, "ChatMessageReceived", new
        {
            type = "new_message",
            eventId = id,
            dialogId = trader,
            message = new
            {
                _id = id,
                uid = trader,
                type,
                dt = FakeGame.At("2026-06-01 " + time).ToUnixTimeSeconds(),
                text = "x",
                templateId = $"{quest} {(type == 10 ? "description" : "successMessageText")}",
            },
        });
    }

    private static async Task<Dictionary<string, JsonElement>> RowsAsync(TestApp app) =>
        (await app.CallAsync("quests.list")).EnumerateArray().ToDictionary(r => r.Text("id")!);
}
