using System.Text.Json.Nodes;

namespace TarkovApp.Data.Tests;

/// <summary>Quests the mode's list lacks, taken from another mode's. Every quest here is made up.</summary>
public sealed class BorrowTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly TestFolder _folder = new();
    private readonly FakeServer _server = FakeServer.WithFixtures();

    public void Dispose() => _folder.Dispose();

    private async Task<TarkovDataClient> Ready()
    {
        var client = _server.Client(_folder.Path);
        await client.RefreshAsync(GameMode.Pve);
        _server.Requests.Clear();
        return client;
    }

    private IEnumerable<string> Asked() => _server.Requests.Select(r => r.Url.Replace("https://json.tarkov.dev/", ""));

    // another mode's list with these quests, each a copy of the fixtures' first with one step of its own
    private void Serve(string mode, params (string Id, string Name)[] quests)
    {
        var list = JsonNode.Parse(Fixtures.Text("tasks.json"))!;
        var template = list["data"]!["tasks"]!["q1"]!;
        var tasks = new JsonObject();
        var words = new JsonObject
        {
            ["qi-lent name"] = "Lent case",
            ["qi-lent short"] = "Case",
            ["q1 name"] = "Their words",
        };
        foreach (var (id, name) in quests)
        {
            var task = template.DeepClone();
            task["id"] = id;
            task["name"] = id + " name";
            task["objectives"] = new JsonArray(new JsonObject
            {
                ["id"] = id + "-step",
                ["type"] = "giveQuestItem",
                ["description"] = id + "-step",
                ["count"] = 1,
                ["questItem"] = "qi-lent",
            });
            tasks[id] = task;
            words[id + " name"] = name;
            words[id + "-step"] = "Hand over the lent case";
        }

        list["data"]!["tasks"] = tasks;
        list["data"]!["questItems"] = new JsonObject
        {
            ["qi-lent"] = new JsonObject { ["id"] = "qi-lent", ["name"] = "qi-lent name", ["shortName"] = "qi-lent short" },
        };
        _server.Serve($"https://json.tarkov.dev/{mode}/tasks", list.ToJsonString(), $"W/\"{mode}-tasks\"");
        _server.Serve(
            $"https://json.tarkov.dev/{mode}/tasks_en",
            new JsonObject { ["data"] = words }.ToJsonString(),
            $"W/\"{mode}-words\"");
    }

    [Fact]
    public async Task A_quest_the_list_lacks_comes_from_the_first_other_list_that_has_it()
    {
        var client = await Ready();
        Serve("pvp-season", ("b1", "Lent quest"));
        Serve("regular", ("b1", "Later list"));

        var result = await client.BorrowAsync(GameMode.Pve, ["b1"], Start);

        Assert.Equal(new BorrowResult(true, Start.AddDays(7)), result);
        Assert.Equal(["pvp-season/tasks", "pvp-season/tasks_en"], Asked());
        Assert.Null(client.TryLoad(GameMode.Pve)!.Quests.Find("b1")); // only for who wants it
        var data = client.TryLoad(GameMode.Pve, ["b1"])!;
        var quest = data.Quests.Find("b1")!;
        Assert.Equal("pvp-season", quest.OtherMode);
        Assert.Equal("Lent quest", quest.Name);
        Assert.Equal(data.Quests.Find("q1")!.Trader, quest.Trader);
        Assert.Equal("Hand over the lent case", Assert.Single(quest.Objectives).Text);
        Assert.NotEqual("Their words", data.Quests.Find("q1")!.Name); // the mode's own words stand
        Assert.Equal(4, data.Quests.All.Count);
    }

    [Fact]
    public async Task The_mode_s_own_quest_wins()
    {
        var client = await Ready();
        Serve("pvp-season", ("q1", "Their first"), ("b1", "Lent quest"));
        await client.BorrowAsync(GameMode.Pve, ["b1"], Start);

        var data = client.TryLoad(GameMode.Pve, ["q1", "b1"])!;

        Assert.Null(data.Quests.Find("q1")!.OtherMode);
        Assert.NotEqual("Their first", data.Quests.Find("q1")!.Name);
        Assert.Equal("pvp-season", data.Quests.Find("b1")!.OtherMode);
        Assert.Equal(["b1"], client.Lendable(GameMode.Pve, ["b1", "nowhere"]));
    }

    [Fact]
    public async Task The_other_lists_are_asked_for_rarely()
    {
        var client = await Ready();
        Serve("pvp-season", ("b1", "Lent quest"));
        await client.BorrowAsync(GameMode.Pve, ["b1"], Start);
        _server.Requests.Clear();

        // the same quest: not for a week
        Assert.Equal(new BorrowResult(false, Start.AddDays(7)), await client.BorrowAsync(GameMode.Pve, ["b1"], Start.AddDays(6)));
        // a quest not looked for yet: not within a day
        Assert.Equal(
            new BorrowResult(false, Start.AddDays(1)),
            await client.BorrowAsync(GameMode.Pve, ["b1", "nowhere"], Start.AddHours(2)));
        Assert.Empty(_server.Requests);

        // a day on it is looked for, in the second list too as the first does not have it
        await client.BorrowAsync(GameMode.Pve, ["b1", "nowhere"], Start.AddDays(1));
        Assert.Equal(["pvp-season/tasks", "pvp-season/tasks_en", "regular/tasks", "regular/tasks_en"], Asked());
        Assert.Equal("W/\"pvp-season-tasks\"", _server.Requests[0].IfNoneMatch);
        _server.Requests.Clear();

        // and once looked for it waits a week like the rest
        var waiting = await client.BorrowAsync(GameMode.Pve, ["b1", "nowhere"], Start.AddDays(3));
        Assert.Equal(new BorrowResult(false, Start.AddDays(8)), waiting);
        Assert.Empty(_server.Requests);
        Assert.False((await client.BorrowAsync(GameMode.Pve, ["b1", "nowhere"], Start.AddDays(8))).Changed);
        Assert.NotEmpty(_server.Requests);
    }

    [Fact]
    public async Task A_check_that_gets_no_answer_is_tried_again_an_hour_later()
    {
        var client = await Ready();

        _server.Offline = true;
        Assert.Equal(new BorrowResult(false, Start.AddHours(1)), await client.BorrowAsync(GameMode.Pve, ["b1"], Start));
        Assert.Single(_server.Requests);

        _server.Offline = false; // the lists are not there yet
        Assert.Equal(new BorrowResult(false, Start.AddHours(2)), await client.BorrowAsync(GameMode.Pve, ["b1"], Start.AddHours(1)));

        Serve("pvp-season", ("b1", "Lent quest"));
        Assert.True((await client.BorrowAsync(GameMode.Pve, ["b1"], Start.AddHours(2))).Changed);
    }

    [Fact]
    public async Task A_copy_that_is_gone_is_fetched_again_at_once()
    {
        var client = await Ready();
        Serve("pvp-season", ("b1", "Lent quest"));
        await client.BorrowAsync(GameMode.Pve, ["b1"], Start);
        File.Delete(Path.Combine(_folder.Path, "pvp-season", "tasks.json"));

        var result = await client.BorrowAsync(GameMode.Pve, ["b1"], Start.AddMinutes(5));

        Assert.True(result.Changed);
        Assert.Equal("pvp-season", client.TryLoad(GameMode.Pve, ["b1"])!.Quests.Find("b1")!.OtherMode);
    }
}
