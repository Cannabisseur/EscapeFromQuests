using TarkovApp.Core.Tests;

namespace TarkovApp.App.Tests;

/// <summary>The logs most tests start from, all of 1 June 2026.</summary>
internal static class Scenario
{
    /// <summary>Delivery finished, Sabotage and a quest nobody knows started, all for Prapor.</summary>
    public static FakeSession Quests(FakeGame game)
    {
        var session = game.Session("2026-06-01 10:00:00");
        session.Mode("10:00:01", "Pve");
        session.Select("10:00:02");
        session.Started("10:01:00", Q.Delivery);
        session.Finished("10:30:00", Q.Delivery);
        session.Started("10:31:00", Q.Sabotage);
        session.Started("10:32:00", Q.Unknown);
        return session;
    }

    /// <summary>A session in the menu; raids are added to it.</summary>
    public static FakeSession Menu(FakeGame game)
    {
        var session = game.Session("2026-06-01 12:00:00");
        session.Mode("12:00:01", "Pve");
        session.Select("12:00:02");
        return session;
    }

    /// <summary>An online PMC raid on Customs from 12:06.</summary>
    public static FakeSession InRaid(FakeGame game)
    {
        var session = Menu(game);
        session.Enter("12:05:00", "12:06:00", "bigmap", "SHORT1");
        return session;
    }
}
