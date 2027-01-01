using TarkovApp.Core;

namespace TarkovApp.Core.Tests;

public sealed class RaidTrackerTests : IDisposable
{
    private readonly FakeGame _game = new();

    public void Dispose() => _game.Dispose();

    private FakeSession Start(string at = "2026-03-01 18:00:00")
    {
        var session = _game.Session(at);
        session.Mode("18:00:01", "Pve");
        session.Select("18:00:02");
        return session;
    }

    private RaidHistory Build(string now = "2026-03-01 19:00:00") => RaidTracker.Build(_game.Read(), FakeGame.At(now));

    [Fact]
    public void Follows_a_raid_from_queue_to_menu()
    {
        var session = Start();
        session.Enter("18:01:00", "18:03:00", "bigmap", "R1");

        var running = Build();

        Assert.Equal(new Raid("bigmap", RaidSide.Pmc, FakeGame.At("2026-03-01 18:03:00"), true), running.Current);

        session.MatchOver("18:25:00", "bigmap", "R1");
        session.Disconnected("18:25:01");
        session.Select("18:25:10");
        var over = Build();

        Assert.Null(over.Current);
        var raid = Assert.Single(over.Raids);
        Assert.Equal(FakeGame.At("2026-03-01 18:25:00"), raid.EndedAt);
        Assert.Equal(RaidEndReason.MatchOver, raid.EndReason);
        Assert.Equal("pve", raid.Mode);
    }

    [Theory]
    [InlineData(RaidEndReason.Disconnected)]
    [InlineData(RaidEndReason.ReturnedToMenu)]
    public void Any_one_end_signal_is_enough(RaidEndReason reason)
    {
        var session = Start();
        session.Enter("18:01:00", "18:03:00", "Woods", "R1");
        if (reason == RaidEndReason.Disconnected)
        {
            session.Disconnected("18:20:00");
        }
        else
        {
            session.Select("18:20:00");
        }

        var raid = Assert.Single(Build().Raids);

        Assert.Equal((reason, FakeGame.At("2026-03-01 18:20:00")), (raid.EndReason, raid.EndedAt!.Value));
    }

    [Fact]
    public void A_different_raid_profile_is_a_scav()
    {
        var session = Start();
        session.Enter("18:01:00", "18:03:00", "Woods", "R1", Ids.Scav);

        Assert.Equal(RaidSide.Scav, Build().Current!.Side);
    }

    [Fact]
    public void Transit_starts_the_next_raid_and_a_late_end_of_the_first_leaves_it_alone()
    {
        var session = Start();
        session.Enter("18:01:00", "18:03:00", "bigmap", "R1");
        session.Transit("18:03:01", 0);
        session.Disconnected("18:20:00");
        // the server of the next map answers, then the menu profile is loaded again
        session.Confirmed("18:20:15", "Shoreline", "R2");
        session.Select("18:20:25");
        session.Preset("18:20:28", "shoreline");
        session.NetworkCreate("18:21:00", "Shoreline", "R2");
        session.GameStarted("18:22:00");
        session.Transit("18:22:01", 1);
        session.MatchOver("18:22:05", "bigmap", "R1");

        var history = Build();

        Assert.Equal(2, history.Raids.Count);
        Assert.Equal(("bigmap", false), (history.Raids[0].Map, history.Raids[0].ByTransit));
        Assert.Equal(("Shoreline", true), (history.Raids[1].Map, history.Raids[1].ByTransit));
        Assert.Null(history.Raids[1].EndedAt);
        Assert.Equal("Shoreline", history.Current!.Map);
    }

    [Fact]
    public void A_server_answer_during_a_raid_ends_it()
    {
        var session = Start();
        session.Enter("18:01:00", "18:03:00", "bigmap", "R1");
        session.Confirmed("18:20:00", "Woods", "R2");

        var history = Build();

        Assert.Null(history.Current);
        Assert.Equal(RaidEndReason.NextRaid, history.Raids[0].EndReason);
    }

    [Fact]
    public void A_raid_without_end_signal_times_out()
    {
        var session = Start();
        session.Enter("18:01:00", "18:03:00", "bigmap", "R1");

        Assert.NotNull(Build("2026-03-01 19:00:00").Current);
        var later = Build("2026-03-01 19:30:00");

        Assert.Null(later.Current);
        var raid = Assert.Single(later.Raids);
        Assert.Equal(RaidEndReason.TimedOut, raid.EndReason);
        Assert.Equal(FakeGame.At("2026-03-01 19:18:00"), raid.EndedAt);
    }

    [Fact]
    public void A_newer_session_ends_a_raid_left_open()
    {
        var session = Start();
        session.Enter("18:01:00", "18:03:00", "bigmap", "R1");
        var next = _game.Session("2026-03-01 18:30:00");
        next.Mode("18:30:00", "Pve");

        var history = Build("2026-03-01 18:31:00");

        Assert.Null(history.Current);
        var raid = Assert.Single(history.Raids);
        Assert.Equal(RaidEndReason.SessionEnded, raid.EndReason);
        Assert.Equal(FakeGame.At("2026-03-01 18:30:00"), raid.EndedAt);
    }

    [Fact]
    public void A_transit_answer_in_the_same_millisecond_still_ends_the_first_raid_by_its_own_signal()
    {
        var session = Start();
        session.Enter("18:01:00", "18:03:00", "bigmap", "R1");
        session.Confirmed("18:20:00", "Shoreline", "R2");
        session.MatchOver("18:20:00", "bigmap", "R1");
        session.NetworkCreate("18:21:00", "Shoreline", "R2");
        session.GameStarted("18:22:00");

        var history = Build();

        Assert.Equal(RaidEndReason.MatchOver, history.Raids[0].EndReason);
        Assert.Equal("Shoreline", history.Current!.Map);
    }

    [Theory]
    [InlineData("Network game matching aborted. ErrorCode: 0")]
    [InlineData("Network game matching cancelled.")]
    public void An_aborted_queue_is_not_a_raid(string abort)
    {
        var session = Start();
        session.App("18:01:00", "Matching with group id: ");
        session.Preset("18:01:01", "bigmap");
        session.App("18:01:30", abort);
        session.Select("18:01:40");

        var history = Build();

        Assert.Empty(history.Raids);
        Assert.Null(history.Current);
    }

    [Fact]
    public void A_retry_after_an_abort_is_one_raid_and_an_abort_does_not_end_a_running_one()
    {
        var session = Start();
        session.App("18:01:00", "Matching with group id: ");
        session.Confirmed("18:01:01", "bigmap", "R1");
        session.Preset("18:01:02", "bigmap");
        session.App("18:01:30", "Network game matching aborted. ErrorCode: 0");
        session.Select("18:01:40");
        session.Preset("18:01:50", "bigmap");
        session.NetworkCreate("18:02:00", "bigmap", "R1");
        session.GameStarted("18:03:00");
        session.App("18:04:00", "Network game matching aborted. ErrorCode: 0");

        var history = Build();

        Assert.Equal("bigmap", history.Current!.Map);
        Assert.Single(history.Raids);
    }

    [Fact]
    public void A_raid_run_on_this_pc_is_offline_and_takes_its_map_from_the_preset()
    {
        var session = Start();
        session.Preset("18:01:00", "Shopping_Mall");
        session.App("18:01:30", "LocationLoaded:12.0 real:13.0 diff:1.0");
        session.Request("18:01:31", "/client/match/local/start");
        session.GameStarted("18:02:00");

        var current = Build().Current!;
        Assert.Equal(("Interchange", false, null), (current.Map, current.Online, current.Side));

        session.Request("18:10:00", "/v2/client/match/local/end");
        var raid = Assert.Single(Build().Raids);
        Assert.Equal(RaidEndReason.LocalEnd, raid.EndReason);
    }

    [Fact]
    public void A_screenshot_has_a_place_only_while_a_raid_runs()
    {
        var session = Start();
        session.Enter("18:01:00", "18:03:00", "bigmap", "R1");
        session.Disconnected("18:25:00");
        session.Enter("18:30:00", "18:32:00", "Woods", "R2");
        var history = Build();
        Assert.True(ScreenshotReader.TryParse("2026-03-01[18-10]_1.5, 2.0, -3.25_0.0, 0.0, 0.0, 1.0 (0).png", out var position));
        PlayerPosition? At(string time) =>
            history.Place(new Screenshot("x.png", position!, FakeGame.At("2026-03-01 " + time)));

        Assert.Null(At("18:02:00"));
        Assert.Equal("bigmap", At("18:10:00")!.Map);
        Assert.Equal((1.5, 2.0, -3.25), (At("18:10:00")!.X, At("18:10:00")!.Y, At("18:10:00")!.Z));
        Assert.Null(At("18:27:00"));
        Assert.Equal("Woods", At("18:40:00")!.Map);
    }

    [Fact]
    public void Raids_of_another_account_are_not_mine()
    {
        var theirs = _game.Session("2026-03-01 10:00:00");
        theirs.Mode("10:00:01", "Pve");
        theirs.Select("10:00:02", Ids.OtherAccount, Ids.OtherPmc);
        theirs.Enter("10:01:00", "10:02:00", "Woods", "R1", Ids.OtherPmc);
        theirs.Disconnected("10:20:00");
        var mine = Start();
        mine.Enter("18:01:00", "18:03:00", "bigmap", "R2");

        var raid = Assert.Single(Build().Raids);

        Assert.Equal("bigmap", raid.Map);
    }
}
