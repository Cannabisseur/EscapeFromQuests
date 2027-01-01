using System.Text;
using TarkovApp.Core;

namespace TarkovApp.Core.Tests;

public sealed class AppStoreTests : IDisposable
{
    private readonly FakeGame _game = new();

    public void Dispose() => _game.Dispose();

    private string Database => Path.Combine(_game.Folder, "data", "app.db");

    private void Play()
    {
        var session = _game.Session("2026-03-01 18:00:00");
        session.Mode("18:00:01", "Pve");
        session.Create("18:00:02");
        session.Select("18:00:03");
        session.Started("18:00:10", Ids.QuestA);
        session.Enter("18:01:00", "18:02:00", "bigmap", "SHORTID9");
        session.Transit("18:02:01", 0);
        session.Push("18:05:00", "GroupMatchRaidReady", new { type = "groupMatchRaidReady", nickname = Ids.Nickname, aid = Ids.OtherAccount });
        session.MatchOver("18:20:00", "bigmap", "SHORTID9");
        session.Disconnected("18:20:01");
        session.Finished("18:21:00", Ids.QuestA);
    }

    [Fact]
    public void Importing_twice_adds_nothing_and_everything_comes_back()
    {
        Play();
        using var store = AppStore.Open(Database);
        var reader = store.CreateLogReader(FakeGame.Zone);

        var added = store.Import(reader, _game.Folder);
        Assert.True(added > 10);
        Assert.Equal(0, store.Import(reader, _game.Folder));

        var events = store.LoadEvents();
        Assert.Equal(added, events.Count);
        Assert.Equivalent(reader.ReadAll(_game.Folder), events.OrderBy(e => e.Time).ToList());
        Assert.Equal(QuestStatus.Complete, QuestStateBuilder.Build(events, GameModes.Pve).Quests[Ids.QuestA].Status);
        Assert.Equal("bigmap", Assert.Single(RaidTracker.Build(events, FakeGame.At("2026-03-01 19:00:00")).Raids).Map);
    }

    [Fact]
    public void Manual_changes_survive_deleting_and_reading_the_logs_again()
    {
        Play();
        var changed = FakeGame.At("2026-03-01 20:00:00");
        var salt = Array.Empty<byte>();
        List<string> before;
        using (var store = AppStore.Open(Database))
        {
            store.Import(store.CreateLogReader(FakeGame.Zone), _game.Folder);
            var account = LogSummary.From(store.LoadEvents()).Account;
            store.SetQuestStatus(account, GameModes.Pve, Ids.QuestB, QuestStatus.Active, changed);
            store.SetObjective(account, GameModes.Pve, Ids.QuestB, Ids.Objective, true, 2, changed);
            store.SetQuestName(Ids.QuestC, "  My own name ", changed);
            store.SetSetting("mode", "pve");
            before = store.LoadEvents().Select(e => e.Key).Order().ToList();
            salt = store.IdSalt;

            store.ClearLogData();
            Assert.Empty(store.LoadEvents());
            Assert.Empty(store.LoadPositions());
        }

        using (var store = AppStore.Open(Database))
        {
            Assert.Equal(salt, store.IdSalt);
            store.Import(store.CreateLogReader(FakeGame.Zone), _game.Folder);
            var events = store.LoadEvents();
            Assert.Equal(before, events.Select(e => e.Key).Order());

            var log = QuestStateBuilder.Build(events, GameModes.Pve, manual: store.LoadManual());
            Assert.Equal((QuestStatus.Active, QuestSource.Manual), (log.Quests[Ids.QuestB].Status, log.Quests[Ids.QuestB].Source));
            Assert.Equal(2, Assert.Single(log.Objectives).Count);
            Assert.Equal("My own name", store.LoadQuestNames()[Ids.QuestC]);
            Assert.Equal("pve", store.GetSetting("mode"));
        }
    }

    [Fact]
    public void Null_removes_a_manual_status_and_an_empty_name_removes_the_name()
    {
        using var store = AppStore.Open(Database);
        var now = FakeGame.At("2026-03-01 20:00:00");
        store.SetQuestStatus(null, GameModes.Pve, Ids.QuestA, QuestStatus.Active, now);
        store.SetQuestStatus("acc", GameModes.Pve, Ids.QuestA, QuestStatus.Failed, now);
        store.SetQuestStatus("acc", GameModes.Regular, Ids.QuestA, QuestStatus.Failed, now);
        store.SetQuestName(Ids.QuestC, "x", now);
        store.SetSetting("gameFolder", "a");

        store.SetQuestStatus("acc", GameModes.Pve, Ids.QuestA, null, now);
        store.SetQuestName(Ids.QuestC, " ", now);
        store.SetSetting("gameFolder", null);

        var left = Assert.Single(store.LoadManual().Quests);
        Assert.Equal(GameModes.Regular, left.Mode);
        Assert.Empty(store.LoadQuestNames());
        Assert.Null(store.GetSetting("gameFolder"));
    }

    [Fact]
    public void The_database_holds_no_ids_of_people_names_tokens_or_addresses()
    {
        Play();
        using (var store = AppStore.Open(Database))
        {
            store.Import(store.CreateLogReader(FakeGame.Zone), _game.Folder);
        }

        var bytes = Directory.EnumerateFiles(Path.GetDirectoryName(Database)!)
            .SelectMany(File.ReadAllBytes)
            .ToArray();
        var text = Encoding.Latin1.GetString(bytes);
        foreach (var secret in new[]
        {
            Ids.Account, Ids.OtherAccount, Ids.Pmc, Ids.Scav, Ids.Nickname, Ids.Token, Ids.Address, "SHORTID9",
            "invented-server-sid", "quotes",
        })
        {
            Assert.DoesNotContain(secret, text);
        }

        Assert.Contains(Ids.QuestA, text);
    }
}
