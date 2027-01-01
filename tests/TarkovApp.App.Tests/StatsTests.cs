using System.Globalization;
using System.Text;
using System.Text.Json;
using TarkovApp.Core.Tests;

namespace TarkovApp.App.Tests;

public sealed class StatsTests
{
    private const string OtherAccount = "7654321";

    private static readonly string Levels = """
        {"data":{"items":{"5449016a4bdc2d6f028b456f":{"name":"rub Name","iconLink":"https://assets.tarkov.dev/x.webp"}},
         "playerLevels":[{"level":1,"exp":0},{"level":2,"exp":1000},{"level":3,"exp":3017},{"level":4,"exp":4415}],
         "skills":[{"id":"Strength","name":"Strength"},{"id":"MagDrills","name":"MagDrills"},{"id":"Endurance","name":"Endurance"}]}}
        """;

    private static readonly string ItemNames =
        """{"data":{"rub Name":"Roubles","Strength":"Strength","MagDrills":"Mag Drills","Endurance":"Endurance"}}""";

    private static readonly string Tasks = """
        {"data":{"tasks":{"aaaaaaaaaaaaaaaaaaaaaaa1":{"id":"aaaaaaaaaaaaaaaaaaaaaaa1","name":"q name",
          "normalizedName":"q","trader":"7aade47aade47aade47aade4","objectives":[]}},
         "achievements":{"aaaaaaaaaaaaaaaaaaaaaa01":{"id":"aaaaaaaaaaaaaaaaaaaaaa01","name":"ach1","normalizedRarity":"common"},
                         "aaaaaaaaaaaaaaaaaaaaaa02":{"id":"aaaaaaaaaaaaaaaaaaaaaa02","name":"ach2","normalizedRarity":"legendary"}}}}
        """;

    private static readonly string TaskNames = """{"data":{"q name":"Quest","ach1":"First Blood","ach2":"Last One Out"}}""";

    /// <summary>The usual logs, a level table and achievement names, and the file dialog and browser stood in for.</summary>
    private static async Task<(TestApp App, List<Uri> Opened, Box<string?> Picked)> StartAsync(
        Action<FakeGame>? logs = null, string account = Ids.Account)
    {
        var app = new TestApp();
        foreach (var mode in new[] { "pve", "regular" })
        {
            app.Server.Serve($"https://json.tarkov.dev/{mode}/items", Levels, $"W/\"{mode}-levels\"");
            app.Server.Serve($"https://json.tarkov.dev/{mode}/items_en", ItemNames, $"W/\"{mode}-names\"");
            app.Server.Serve($"https://json.tarkov.dev/{mode}/tasks", Tasks, $"W/\"{mode}-ach\"");
            app.Server.Serve($"https://json.tarkov.dev/{mode}/tasks_en", TaskNames, $"W/\"{mode}-ach-en\"");
        }

        var opened = new List<Uri>();
        var picked = new Box<string?>();
        app.Configure = options => options with
        {
            PickProfileFile = _ => Task.FromResult(picked.Value),
            OpenLink = uri =>
            {
                opened.Add(uri);
                return true;
            },
        };
        (logs ?? (game =>
        {
            var session = game.Session("2026-06-01 12:00:00");
            session.Mode("12:00:01", "Pve");
            session.Select("12:00:02", account);
        }))(app.Game);
        await app.RestartAsync();
        return (app, opened, picked);
    }

    private sealed class Box<T>
    {
        public T? Value { get; set; }
    }

    private static Task<JsonElement> Import(TestApp app, FakeProfile file) =>
        app.CallAsync("stats.import", new { path = (string?)null, content = file.Json() });

    private static async Task<JsonElement> AddAsync(TestApp app, FakeProfile file, string mode = "pve")
    {
        var read = await Import(app, file);
        Assert.Equal("mode", read.GetProperty("ask").Text("reason"));
        var added = await app.CallAsync("stats.confirm", new { mode });
        Assert.True(added.Flag("added"), added.ToString());
        return added.GetProperty("stats");
    }

    private static DateTimeOffset At(string local) => FakeGame.At(local);

    [Fact]
    public async Task Before_the_first_import_there_is_nothing_but_the_raids()
    {
        var (app, _, _) = await StartAsync();
        await using var _app = app;

        var stats = await app.CallAsync("stats.get");

        Assert.True(stats.IsNull("current"));
        Assert.Empty(stats.List("history"));
        Assert.Empty(stats.List("raids"));
        Assert.Equal(At("2026-06-01 12:00:01"), stats.GetProperty("raidsSince").GetDateTimeOffset());
    }

    [Fact]
    public async Task A_file_is_read_then_the_mode_is_asked_because_the_file_does_not_say_it()
    {
        var (app, _, _) = await StartAsync();
        await using var _app = app;
        app.ClearEvents();

        var read = await Import(app, new FakeProfile { Experience = 6224 });

        Assert.False(read.Flag("added"));
        Assert.True(read.IsNull("already"));
        var ask = read.GetProperty("ask");
        Assert.Equal("mode", ask.Text("reason"));
        Assert.True(ask.IsNull("mode"));
        Assert.Equal(3, ask.Number("level"));
        Assert.Equal(2, ask.GetProperty("hoursInGame").GetDouble());
        Assert.Equal(26, ask.Number("raids"));
        // prestigeGameMode says "regular" in this file, as it does in a real PvE one: it is not taken for the mode
        Assert.True((await app.CallAsync("stats.get")).IsNull("current"));
        Assert.Empty(app.Events("stats.changed"));

        var added = await app.CallAsync("stats.confirm", new { mode = "pve" });

        Assert.True(added.Flag("added"));
        Assert.True(added.IsNull("ask"));
        Assert.Single(app.Events("stats.changed"));
        var current = added.GetProperty("stats").GetProperty("current");
        Assert.Equal(6224, current.Number("experience"));
        Assert.Equal(3, current.Number("level"));
        Assert.Equal(0.4999, current.GetProperty("levelProgress").GetDouble(), 4);
        Assert.Equal("bear", current.Text("side"));
        Assert.Equal(0, current.Number("prestige"));
        Assert.Equal(At("2026-06-01 09:00:00"), current.GetProperty("takenAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task Counters_skills_and_achievements_become_the_contracts_numbers_and_names()
    {
        var (app, _, _) = await StartAsync();
        await using var _app = app;

        var current = (await AddAsync(app, new FakeProfile())).GetProperty("current");

        var pmc = current.GetProperty("pmc");
        Assert.Equal(
            [20, 9, 7, 3, 0, 1, 42, 7, 5, 4],
            new[] { "raids", "survived", "killed", "transits", "runs", "missing", "kills", "deaths", "pmcKills", "longestStreak" }
                .Select(name => pmc.Number(name)));
        var scav = current.GetProperty("scav");
        Assert.Equal((6, 4, 1, 1, 0, 0), (scav.Number("raids"), scav.Number("survived"), scav.Number("runs"), scav.Number("missing"),
            scav.Number("deaths"), scav.Number("killed")));

        // a skill's level is its progress over 100; bot skills and those at 0 are left out
        var skills = current.List("skills");
        Assert.Equal(["MagDrills", "Strength"], skills.Select(s => s.Text("id")));
        Assert.Equal(("Mag Drills", 12.0), (skills[0].Text("name"), skills[0].GetProperty("level").GetDouble()));
        Assert.Equal(5.37, skills[1].GetProperty("level").GetDouble());

        var achievements = current.List("achievements");
        Assert.Equal(["Last One Out", "First Blood", "Unknown achievement"], achievements.Select(a => a.Text("name")));
        Assert.Equal("legendary", achievements[0].Text("rarity"));
        Assert.True(achievements[2].IsNull("rarity"));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_781_000_000), achievements[0].GetProperty("at").GetDateTimeOffset());
    }

    [Fact]
    public async Task The_history_is_kept_per_mode_and_survives_a_restart()
    {
        var (app, _, _) = await StartAsync();
        await using var _app = app;
        await AddAsync(app, new FakeProfile { Updated = At("2026-05-01 10:00:00"), Experience = 100 });
        await AddAsync(app, new FakeProfile { Updated = At("2026-06-01 10:00:00"), Experience = 9000 });
        await AddAsync(app, new FakeProfile { Updated = At("2026-03-01 10:00:00"), Experience = 50 }, "regular");

        await app.RestartAsync();
        var stats = await app.CallAsync("stats.get");

        Assert.Equal([100, 9000], stats.List("history").Select(s => s.Number("experience")));
        Assert.Equal(9000, stats.GetProperty("current").Number("experience"));
        Assert.Equal(4, stats.GetProperty("current").Number("level"));
        Assert.True(stats.GetProperty("current").IsNull("levelProgress")); // the top of this table

        await app.CallAsync("settings.set", new { key = "mode", value = "regular" });
        var pvp = await app.CallAsync("stats.get");
        Assert.Equal([50], pvp.List("history").Select(s => s.Number("experience")));
    }

    [Fact]
    public async Task The_nickname_and_the_account_number_are_not_stored()
    {
        var (app, _, _) = await StartAsync(account: OtherAccount);
        await using var _app = app;
        await AddAsync(app, new FakeProfile { Aid = long.Parse(OtherAccount, CultureInfo.InvariantCulture) });
        await app.App.DisposeAsync();

        var stored = Directory.GetFiles(app.DataFolder.Path, "app.db*")
            .Aggregate("", (all, file) => all + Encoding.Latin1.GetString(File.ReadAllBytes(file)));

        Assert.Contains("stats_profiles", stored, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeProfile.Nickname, stored, StringComparison.Ordinal);
        Assert.DoesNotContain(OtherAccount, stored, StringComparison.Ordinal);
        Assert.DoesNotContain(app.Log, line => line.Contains(OtherAccount, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("this is not json", "damaged")]
    [InlineData("{\"aid\": 1000001, \"info\": {", "damaged")]
    [InlineData("[1, 2, 3]", "not a tarkov.dev profile file")]
    [InlineData("{\"aid\": 1000001}", "not a tarkov.dev profile file")]
    [InlineData("", "damaged")]
    public async Task A_wrong_or_damaged_file_is_refused_in_plain_words(string content, string said)
    {
        var (app, _, _) = await StartAsync();
        await using var _app = app;

        var message = await app.ErrorAsync("stats.import", new { path = (string?)null, content });

        Assert.Contains(said, message, StringComparison.Ordinal);
        Assert.Empty((await app.CallAsync("stats.get")).List("history"));
        Assert.Contains("import it again", await app.ErrorAsync("stats.confirm", new { mode = "pve" }), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_file_without_statistics_or_a_sensible_time_or_too_large_is_refused()
    {
        var (app, _, _) = await StartAsync();
        await using var _app = app;

        var noStats = new FakeProfile().Build();
        noStats["pmcStats"] = null;
        Assert.Contains("not a tarkov.dev profile", await app.ErrorAsync("stats.import", new { path = (string?)null, content = noStats.ToJsonString() }), StringComparison.Ordinal);

        var empty = new FakeProfile().Build();
        empty["scavStats"] = new System.Text.Json.Nodes.JsonObject();
        Assert.Contains("no PMC and Scav statistics", await app.ErrorAsync("stats.import", new { path = (string?)null, content = empty.ToJsonString() }), StringComparison.Ordinal);

        var future = new FakeProfile { Updated = At("2027-06-01 10:00:00") };
        Assert.Contains("sensible time", await app.ErrorAsync("stats.import", new { path = (string?)null, content = future.Json() }), StringComparison.Ordinal);

        var huge = new string(' ', ProfileFile.MaxBytes + 1);
        Assert.Contains("too large", await app.ErrorAsync("stats.import", new { path = (string?)null, content = huge }), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Another_accounts_file_is_refused()
    {
        var (app, _, _) = await StartAsync();
        await using var _app = app;

        var message = await app.ErrorAsync("stats.import", new { path = (string?)null, content = new FakeProfile { Aid = 7654321 }.Json() });

        Assert.Contains("another account", message, StringComparison.Ordinal);
        Assert.DoesNotContain("7654321", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_logs_the_account_is_the_one_imported_before()
    {
        var (app, _, _) = await StartAsync(_ => { });
        await using var _app = app;
        await AddAsync(app, new FakeProfile());

        var message = await app.ErrorAsync("stats.import", new { path = (string?)null, content = new FakeProfile { Aid = 7654321, Updated = At("2026-06-01 11:00:00") }.Json() });

        Assert.Contains("another account", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_older_file_is_refused_and_the_same_one_adds_nothing()
    {
        var (app, _, _) = await StartAsync();
        await using var _app = app;
        await AddAsync(app, new FakeProfile { Updated = At("2026-05-20 10:00:00") });

        var again = await Import(app, new FakeProfile { Updated = At("2026-05-20 10:00:00") });
        Assert.False(again.Flag("added"));
        Assert.Equal("pve", again.Text("already"));
        Assert.True(again.IsNull("ask"));

        var older = await Import(app, new FakeProfile { Updated = At("2026-05-10 10:00:00") });
        Assert.Equal("mode", older.GetProperty("ask").Text("reason"));
        var message = await app.ErrorAsync("stats.confirm", new { mode = "pve" });
        Assert.Contains("older than what is already imported for PvE", message, StringComparison.Ordinal);
        Assert.Contains("10 May 2026", message, StringComparison.Ordinal);

        // the file stays, so that the other mode can still be picked for it
        Assert.True((await app.CallAsync("stats.confirm", new { mode = "regular" })).Flag("added"));
        Assert.Single((await app.CallAsync("stats.get")).List("history"));
    }

    [Fact]
    public async Task Numbers_below_the_last_ones_are_asked_about_unless_a_prestige_explains_them()
    {
        var (app, _, _) = await StartAsync();
        await using var _app = app;
        await AddAsync(app, new FakeProfile { Updated = At("2026-05-01 10:00:00"), Experience = 9000 });

        var wiped = new FakeProfile { Updated = At("2026-05-02 10:00:00"), Experience = 10 };
        await Import(app, wiped);
        var asked = await app.CallAsync("stats.confirm", new { mode = "pve" });
        Assert.False(asked.Flag("added"));
        Assert.Equal(("lower", "pve"), (asked.GetProperty("ask").Text("reason"), asked.GetProperty("ask").Text("mode")));
        var added = await app.CallAsync("stats.confirm", new { mode = "pve", newCharacter = true });
        Assert.True(added.Flag("added"));

        var prestige = new FakeProfile { Updated = At("2026-05-03 10:00:00"), Experience = 0, Prestige = 1 };
        var read = await Import(app, prestige);
        Assert.True((await app.CallAsync("stats.confirm", new { mode = "pve" })).Flag("added"), read.ToString());
    }

    [Fact]
    public async Task An_import_can_be_removed()
    {
        var (app, _, _) = await StartAsync();
        await using var _app = app;
        await AddAsync(app, new FakeProfile { Updated = At("2026-05-01 10:00:00"), Experience = 10 });
        var stats = await AddAsync(app, new FakeProfile { Updated = At("2026-06-01 10:00:00") });
        var first = stats.List("history")[0].Text("id");
        app.ClearEvents();

        var left = await app.CallAsync("stats.forget", new { id = first });

        Assert.Single(left.List("history"));
        Assert.Equal(5000, left.GetProperty("current").Number("experience"));
        Assert.Single(app.Events("stats.changed"));
        Assert.Contains("no such import", await app.ErrorAsync("stats.forget", new { id = first }), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_picked_file_is_read_with_or_without_a_byte_order_mark_and_a_closed_dialog_adds_nothing()
    {
        var (app, _, picked) = await StartAsync();
        await using var _app = app;

        var nothing = await app.CallAsync("stats.import", new { path = (string?)null });
        Assert.False(nothing.Flag("added"));
        Assert.True(nothing.IsNull("ask"));

        var path = Path.Combine(app.DataFolder.Path, "1000001.json");
        File.WriteAllText(path, new FakeProfile().Json(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        picked.Value = path;
        var read = await app.CallAsync("stats.import", new { path = (string?)null });
        Assert.Equal("mode", read.GetProperty("ask").Text("reason"));

        var byPath = await app.CallAsync("stats.import", new { path });
        Assert.Equal("mode", byPath.GetProperty("ask").Text("reason"));
    }

    [Fact]
    public async Task A_file_that_cannot_be_read_does_not_put_its_path_in_the_message_or_the_log()
    {
        var (app, _, _) = await StartAsync();
        await using var _app = app;
        var path = Path.Combine(app.DataFolder.Path, "secret-1000001.json");

        var message = await app.ErrorAsync("stats.import", new { path });

        Assert.Equal("That file could not be read.", message);
        Assert.DoesNotContain(app.Log, line => line.Contains("secret-", StringComparison.Ordinal));
        Assert.Contains("full path", await app.ErrorAsync("stats.import", new { path = "profile.json" }), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_players_page_opens_by_the_account_number_of_the_logs_and_the_mode()
    {
        var (app, opened, _) = await StartAsync();
        await using var _app = app;

        Assert.True((await app.CallAsync("stats.openProfile")).Flag("direct"));
        await app.CallAsync("settings.set", new { key = "mode", value = "regular" });
        await app.CallAsync("stats.openProfile");
        await app.CallAsync("settings.set", new { key = "readLogs", value = false });
        var without = await app.CallAsync("stats.openProfile");

        Assert.False(without.Flag("direct"));
        Assert.Equal(
            [
                "https://tarkov.dev/players/pve/1000001",
                "https://tarkov.dev/players/regular/1000001",
                "https://tarkov.dev/players?gameMode=regular",
            ],
            opened.Select(u => u.AbsoluteUri));
        Assert.DoesNotContain(app.Log, line => line.Contains("1000001", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_page_is_of_the_latest_account_not_of_another_one_that_played_here_before()
    {
        var (app, opened, _) = await StartAsync(game =>
        {
            var old = game.Session("2026-05-01 12:00:00");
            old.Mode("12:00:01", "Pve");
            old.Select("12:00:02", OtherAccount);
            var latest = game.Session("2026-06-01 12:00:00");
            latest.Mode("12:00:01", "Pve");
            latest.Select("12:00:02");
        });
        await using var _app = app;

        await app.CallAsync("stats.openProfile");

        Assert.Equal("https://tarkov.dev/players/pve/1000001", Assert.Single(opened).AbsoluteUri);
    }

    [Fact]
    public async Task What_goes_to_the_interface_has_the_names_of_the_contract()
    {
        var (app, _, _) = await StartAsync();
        await using var _app = app;

        var read = await Import(app, new FakeProfile());
        Assert.Equal(["added", "already", "ask", "stats"], Names(read));
        Assert.Equal(["hoursInGame", "level", "mode", "raids", "reason", "takenAt"], Names(read.GetProperty("ask")));

        var stats = (await app.CallAsync("stats.confirm", new { mode = "pve" })).GetProperty("stats");
        Assert.Equal(["current", "history", "raids", "raidsSince"], Names(stats));
        var current = stats.GetProperty("current");
        Assert.Equal(
            ["achievements", "experience", "hoursInGame", "id", "level", "levelProgress", "pmc", "prestige", "scav", "side", "skills", "takenAt"],
            Names(current));
        Assert.Equal(
            ["deaths", "killed", "kills", "longestStreak", "missing", "pmcKills", "raids", "runs", "survived", "transits"],
            Names(current.GetProperty("pmc")));
        Assert.Equal(["id", "level", "name"], Names(current.List("skills")[0]));
        Assert.Equal(["at", "id", "name", "rarity"], Names(current.List("achievements")[0]));
        Assert.Equal(["direct"], Names(await app.CallAsync("stats.openProfile")));
    }

    private static string[] Names(JsonElement element) =>
        [.. element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)];
}
