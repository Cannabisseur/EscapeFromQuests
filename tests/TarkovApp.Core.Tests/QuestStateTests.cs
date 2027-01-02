using TarkovApp.Core;

namespace TarkovApp.Core.Tests;

public sealed class QuestStateTests : IDisposable
{
    private readonly FakeGame _game = new();

    public void Dispose() => _game.Dispose();

    private FakeSession Start(string at = "2026-03-01 18:00:00", string mode = "Pve", string account = Ids.Account)
    {
        var session = _game.Session(at);
        session.Mode(at[11..], mode);
        session.Select(at[11..], account);
        return session;
    }

    private QuestLog Build(string mode = GameModes.Pve, ManualData? manual = null) =>
        QuestStateBuilder.Build(_game.Read(), mode, manual: manual);

    [Fact]
    public void The_latest_message_of_a_quest_wins()
    {
        var session = Start();
        session.Started("18:01:00", Ids.QuestA);
        session.Finished("18:05:00", Ids.QuestA);
        session.Started("18:02:00", Ids.QuestB);
        session.Failed("18:03:00", Ids.QuestB);
        session.Started("18:04:00", Ids.QuestB);
        session.Failed("18:06:00", Ids.QuestC);
        session.Quest("18:07:00", Ids.Daily, 12, repeatable: true);
        session.Quest("18:08:00", Ids.Daily, 12, repeatable: true);

        var log = Build();

        Assert.Equal(QuestStatus.Complete, log.Quests[Ids.QuestA].Status);
        Assert.Equal(QuestStatus.Active, log.Quests[Ids.QuestB].Status);
        Assert.Equal(FakeGame.At("2026-03-01 18:04:00"), log.Quests[Ids.QuestB].Since);
        Assert.Equal(QuestStatus.Failed, log.Quests[Ids.QuestC].Status);
        Assert.Equal(3, log.Quests.Count);
        Assert.Equal(2, log.Repeatables.Count);
        Assert.All(log.Quests.Values, q => Assert.Equal(QuestSource.Log, q.Source));
    }

    [Fact]
    public void A_repeatable_with_only_a_number_after_its_id_is_counted_and_is_no_quest()
    {
        var session = Start();
        foreach (var (time, type) in new[] { ("18:01:00", 10), ("18:05:00", 12), ("18:06:00", 11) })
        {
            session.Push(time, "ChatMessageReceived", session.Chat(time, Ids.Daily, type, template: $"{Ids.Daily} 0"));
        }

        var log = Build();

        Assert.Empty(log.Quests);
        Assert.Single(log.Repeatables);
    }

    [Fact]
    public void A_repeatable_kept_from_before_its_form_was_known_is_still_none_of_the_quests()
    {
        const string kept = "68fa00bda5ef093c440fb0ba";
        var session = Start();
        session.Finished("18:01:00", kept); // read then as a quest's message
        session.Failed("18:02:00", kept);

        var log = Build();

        Assert.Empty(log.Quests);
        Assert.Single(log.Repeatables);
    }

    [Fact]
    public void Everything_before_the_last_creation_of_that_mode_is_ignored()
    {
        var first = Start("2026-01-01 10:00:00");
        first.Finished("10:01:00", Ids.QuestA);

        // the creation request comes before the profile of the new character is selected
        var second = _game.Session("2026-02-01 10:00:00");
        second.Mode("10:00:01", "Pve");
        second.Create("10:00:02");
        second.Select("10:00:05");
        second.Started("10:01:00", Ids.QuestB);
        second.Mode("10:02:00", "Regular");
        second.Finished("10:03:00", Ids.QuestC);

        // a creation in the other mode does not touch this one
        var third = _game.Session("2026-03-01 10:00:00");
        third.Mode("10:00:01", "Regular");
        third.Create("10:00:02");
        third.Select("10:00:05", profile: Ids.PvpPmc);

        var events = _game.Read();
        var pve = QuestStateBuilder.Build(events, GameModes.Pve);
        var regular = QuestStateBuilder.Build(events, GameModes.Regular);

        Assert.Equal([Ids.QuestB], pve.Quests.Keys);
        Assert.Equal(FakeGame.At("2026-02-01 10:00:02"), pve.ResetAt);
        Assert.Empty(regular.Quests);
        Assert.Equal(FakeGame.At("2026-03-01 10:00:02"), regular.ResetAt);
    }

    [Fact]
    public void Another_account_on_this_pc_is_not_me()
    {
        var mine = Start("2026-01-01 10:00:00");
        mine.Started("10:01:00", Ids.QuestA);
        var theirs = Start("2026-01-02 10:00:00", account: Ids.OtherAccount);
        theirs.Finished("10:01:00", Ids.QuestA);
        theirs.Create("10:02:00");
        theirs.Finished("10:03:00", Ids.QuestB);
        var again = Start("2026-01-03 10:00:00");
        again.Started("10:01:00", Ids.QuestC);

        var log = Build();

        Assert.Equal([Ids.QuestA, Ids.QuestC], log.Quests.Keys.Order());
        Assert.Equal(QuestStatus.Active, log.Quests[Ids.QuestA].Status);
        Assert.Null(log.ResetAt);
    }

    [Fact]
    public void Modes_are_apart_and_an_unknown_mode_is_its_own_track()
    {
        var session = Start(mode: "Pve");
        session.Started("18:01:00", Ids.QuestA);
        session.Mode("18:02:00", "Regular");
        session.Started("18:03:00", Ids.QuestB);
        session.Mode("18:04:00", "PvpSeason");
        session.Started("18:05:00", Ids.QuestC);

        var events = _game.Read();
        var summary = LogSummary.From(events);

        Assert.Equal([Ids.QuestA], QuestStateBuilder.Build(events, GameModes.Pve).Quests.Keys);
        Assert.Equal([Ids.QuestB], QuestStateBuilder.Build(events, GameModes.Regular).Quests.Keys);
        Assert.Equal([Ids.QuestC], QuestStateBuilder.Build(events, "pvpseason").Quests.Keys);
        Assert.Equal("pvpseason", summary.Mode);
        Assert.Equal(["pvpseason"], summary.UnknownModes);
        Assert.NotNull(summary.Account);
        Assert.Equal(FakeGame.At("2026-03-01 18:05:00"), summary.ReadUntil);
    }

    [Fact]
    public void A_manual_status_holds_until_a_newer_log_message()
    {
        var session = Start();
        session.Started("18:01:00", Ids.QuestA);
        session.Started("18:01:00", Ids.QuestB);
        session.Finished("18:30:00", Ids.QuestB);
        var events = _game.Read();
        var account = LogSummary.From(events).Account!;
        ManualQuestStatus Hand(string quest, QuestStatus status, string time, string who) =>
            new(who, GameModes.Pve, quest, status, FakeGame.At("2026-03-01 " + time));

        var manual = new ManualData(
            [
                Hand(Ids.QuestA, QuestStatus.Complete, "18:10:00", account),
                Hand(Ids.QuestB, QuestStatus.Failed, "18:10:00", account),
                Hand(Ids.QuestC, QuestStatus.Active, "18:10:00", string.Empty),
                Hand(Ids.Daily, QuestStatus.Active, "18:10:00", "someone else"),
            ],
            []);
        var log = QuestStateBuilder.Build(events, GameModes.Pve, manual: manual);

        Assert.Equal((QuestStatus.Complete, QuestSource.Manual), (log.Quests[Ids.QuestA].Status, log.Quests[Ids.QuestA].Source));
        Assert.Equal((QuestStatus.Complete, QuestSource.Log), (log.Quests[Ids.QuestB].Status, log.Quests[Ids.QuestB].Source));
        Assert.Equal(QuestStatus.Active, log.Quests[Ids.QuestC].Status);
        Assert.False(log.Quests.ContainsKey(Ids.Daily));
        Assert.Equal(Ids.Trader, log.Quests[Ids.QuestA].TraderId);
    }

    [Fact]
    public void Manual_changes_of_an_earlier_character_and_ticks_before_a_failure_do_not_apply()
    {
        var session = _game.Session("2026-03-01 18:00:00");
        session.Mode("18:00:01", "Pve");
        session.Create("18:00:02");
        session.Select("18:00:03");
        session.Started("18:01:00", Ids.QuestA);
        session.Failed("18:30:00", Ids.QuestA);
        session.Started("18:31:00", Ids.QuestA);
        session.Started("18:32:00", Ids.QuestB);
        var events = _game.Read();
        var account = LogSummary.From(events).Account!;
        ManualObjective Tick(string quest, string time, string day = "2026-03-01") =>
            new(account, GameModes.Pve, quest, Ids.Objective, true, 3, FakeGame.At($"{day} {time}"));

        var manual = new ManualData(
            [new(account, GameModes.Pve, Ids.QuestC, QuestStatus.Complete, FakeGame.At("2026-02-28 12:00:00"))],
            [Tick(Ids.QuestA, "18:10:00"), Tick(Ids.QuestB, "18:40:00"), Tick(Ids.QuestB, "12:00:00", "2026-02-01")]);
        var log = QuestStateBuilder.Build(events, GameModes.Pve, manual: manual);

        Assert.False(log.Quests.ContainsKey(Ids.QuestC));
        var objective = Assert.Single(log.Objectives);
        Assert.Equal((Ids.QuestB, 3), (objective.QuestId, objective.Count));
    }

    [Fact]
    public void Nothing_read_yet_still_shows_manual_changes()
    {
        var manual = new ManualData(
            [new(string.Empty, GameModes.Pve, Ids.QuestA, QuestStatus.Active, FakeGame.At("2026-03-01 10:00:00"))],
            []);

        var log = QuestStateBuilder.Build([], GameModes.Pve, manual: manual);

        Assert.Equal(QuestSource.Manual, log.Quests[Ids.QuestA].Source);
        Assert.Null(log.Account);
    }
}
