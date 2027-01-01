namespace TarkovApp.Core;

// What the player enters about items: neither is in the logs, so neither is touched by ClearLogData.
public sealed partial class AppStore
{
    public void SetOwnedItem(string? account, string mode, string itemId, int have, int haveFir, DateTimeOffset changedAt) =>
        Execute(
            "INSERT INTO owned_items (account, mode, item_id, have, have_fir, changed_at) "
            + "VALUES ($account, $mode, $item, $have, $fir, $at) "
            + "ON CONFLICT (account, mode, item_id) "
            + "DO UPDATE SET have = excluded.have, have_fir = excluded.have_fir, changed_at = excluded.changed_at",
            ("$account", account ?? string.Empty),
            ("$mode", mode),
            ("$item", itemId),
            ("$have", have),
            ("$fir", haveFir),
            ("$at", Stamp(changedAt)));

    public void SetHideoutLevel(string? account, string mode, string stationId, int level, DateTimeOffset changedAt) =>
        Execute(
            "INSERT INTO hideout_levels (account, mode, station_id, level, changed_at) "
            + "VALUES ($account, $mode, $station, $level, $at) "
            + "ON CONFLICT (account, mode, station_id) "
            + "DO UPDATE SET level = excluded.level, changed_at = excluded.changed_at",
            ("$account", account ?? string.Empty),
            ("$mode", mode),
            ("$station", stationId),
            ("$level", level),
            ("$at", Stamp(changedAt)));

    public OwnedData LoadOwned() => new(
        Query(
            "SELECT account, mode, item_id, have, have_fir, changed_at FROM owned_items",
            r => new OwnedItem(
                r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt32(3), r.GetInt32(4), Time(r.GetString(5)))),
        Query(
            "SELECT account, mode, station_id, level, changed_at FROM hideout_levels",
            r => new BuiltLevel(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt32(3), Time(r.GetString(4)))));
}
