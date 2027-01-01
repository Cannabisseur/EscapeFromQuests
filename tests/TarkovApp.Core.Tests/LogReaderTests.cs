using System.Globalization;
using TarkovApp.Core;

namespace TarkovApp.Core.Tests;

public sealed class LogReaderTests : IDisposable
{
    private readonly FakeGame _game = new();

    public void Dispose() => _game.Dispose();

    [Fact]
    public void Reads_both_channels_and_removes_duplicates_by_message_id()
    {
        var session = _game.Session("2026-03-01 18:00:00");
        session.Mode("18:00:01", "Pve");
        session.Select("18:00:02");
        var shared = session.Chat("18:01:00", Ids.QuestA, 10);
        session.Push("18:01:00", "ChatMessageReceived", shared);
        session.BackendNotification("18:01:00", "new_message", shared);
        session.BackendNotification("18:02:00", "new_message", session.Chat("18:02:00", Ids.QuestB, 12));
        session.Push("18:03:00", "ChatMessageReceived", session.Chat("18:03:00", Ids.Daily, 12, repeatable: true));

        var quests = _game.Read().OfType<QuestMessage>().ToList();

        Assert.Equal(3, quests.Count);
        Assert.Equal(
            [(Ids.QuestA, QuestMessageKind.Started, false), (Ids.QuestB, QuestMessageKind.Finished, false), (Ids.Daily, QuestMessageKind.Finished, true)],
            quests.Select(q => (q.QuestId, q.Kind, q.Repeatable)));
        Assert.All(quests, q => Assert.Equal(Ids.Trader, q.TraderId));
        Assert.Equal(FakeGame.At("2026-03-01 18:01:00"), quests[0].SentAt);
    }

    [Fact]
    public void Ignores_player_mail_group_payloads_and_broken_bodies()
    {
        var session = _game.Session("2026-03-01 18:00:00");
        session.Mode("18:00:01", "Pve");
        session.Push("18:01:00", "ChatMessageReceived", new
        {
            type = "new_message",
            dialogId = Ids.Trader,
            message = new { _id = _game.NextId(), type = 1, dt = 1.0, text = "hello from " + Ids.Nickname, templateId = Ids.QuestA },
        });
        session.Push("18:02:00", "GroupMatchRaidReady", new { type = "groupMatchRaidReady", nickname = Ids.Nickname });
        session.Line("push-notifications", "push-notifications", "18:03:00", "Got notification | ChatMessageReceived");
        session.Raw("push-notifications", "{\r\n  \"type\": \"new_message\",\r\n  \"message\": {\r\n"); // never closed
        session.Finished("18:04:00", Ids.QuestB);

        var events = _game.Read();

        var quest = Assert.Single(events.OfType<QuestMessage>());
        Assert.Equal(Ids.QuestB, quest.QuestId);
    }

    [Fact]
    public void Reads_old_lines_with_offset_and_new_lines_as_local_time()
    {
        var old = _game.Session("2025-01-05 09:00:00", "0.16.0.0.1");
        old.Raw("application", "2025-01-05 09:00:01.000 +01:00|0.16.0.0.1|Info|application|Session mode: Regular \r\n");
        old.Raw("application", $"2025-01-05 09:00:02.000 +01:00|0.16.0.0.1|Info|application|SelectProfile ProfileId:{Ids.Pmc} AccountId:{Ids.Account} \r\n");
        var recent = _game.Session("2026-03-01 09:00:00");
        recent.Mode("09:00:01", "Pve");

        var events = _game.Read();

        Assert.Equal(new DateTimeOffset(2025, 1, 5, 9, 0, 1, TimeSpan.FromHours(1)), events[0].Time);
        Assert.Equal(TimeSpan.FromHours(1), events[0].Time.Offset);
        Assert.Equal("regular", Assert.IsType<ModeChanged>(events[0]).Mode);
        Assert.IsType<AccountSelected>(events[1]);
        Assert.Equal(TimeSpan.FromHours(2), events[2].Time.Offset);
    }

    [Fact]
    public void Uses_invariant_formats_under_a_croatian_culture()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("hr-HR");
        try
        {
            var session = _game.Session("2026-03-01 18:00:00");
            session.Mode("18:00:01", "Pve");
            session.Finished("18:00:02", Ids.QuestA);
            session.App("18:00:03", "[Transit] `" + Ids.Pmc + "` Count:2, EventPlayer:False");

            var events = _game.Read();

            Assert.Equal(3, events.Count);
            Assert.Equal(FakeGame.At("2026-03-01 18:00:02"), events.OfType<QuestMessage>().Single().SentAt);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData("2024.09.24_15-36-18_0.15.0.0.1 application.log", true)]
    [InlineData("2024.09.24_15-36-18_0.15.0.0.1_backend.log", true)]
    [InlineData("2024.09.24_15-36-18_0.15.0.0.1-network-connection.log", true)]
    [InlineData("2026.03.01_0-05-00_1.4.0.0.1 push-notifications_001.log", true)]
    [InlineData("2026.03.01_0-05-00_1.4.0.0.1 output_000.log", false)]
    [InlineData("2026.03.01_0-05-00_1.4.0.0.1 errors_000.log", false)]
    [InlineData("2026.03.01_0-05-00_1.4.0.0.1 network-messages_000.log", false)]
    public void Knows_the_log_file_names(string name, bool read)
    {
        Assert.Equal(read, LogFolders.TryParseFileName(name, out _, out _));
    }

    [Fact]
    public void Orders_sessions_by_time_although_the_hour_has_one_digit()
    {
        _game.Session("2026-03-01 09:05:00").Mode("09:05:01", "Pve");
        _game.Session("2026-03-01 10:00:00").Mode("10:00:01", "Regular");
        _game.Session("2026-03-01 00:10:00").Mode("00:10:01", "Pve");

        var names = LogFolders.Sessions(LogFolders.Find(_game.Folder)!).Select(s => s.Start.Hour);

        Assert.Equal([0, 9, 10], names);
    }

    [Fact]
    public void Gives_nothing_for_a_folder_without_logs()
    {
        Assert.Empty(FakeGame.Reader().ReadAll(Path.Combine(_game.Folder, "nowhere")));
        Assert.Empty(FakeGame.Reader().ReadAll(_game.Folder));
    }
}
