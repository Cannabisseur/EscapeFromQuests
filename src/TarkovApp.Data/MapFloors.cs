namespace TarkovApp.Data;

/// <summary>How much of a marker is on a floor.</summary>
public enum FloorMatch
{
    None,
    Partial,
    Full,
}

/// <summary>Which floor a position belongs to. Ported from tarkov-dev (MIT, see THIRD-PARTY.txt).</summary>
public static class MapFloors
{
    public const string BaseId = "base";

    /// <summary>
    /// A marker is on a floor when its top is at or above the floor's lower height and its bottom is below the
    /// upper height (y stands in for a missing top or bottom) and, when the floor has rectangles, it is inside one.
    /// </summary>
    public static FloorMatch Match(MapFloor floor, double x, double y, double z, double? top = null, double? bottom = null) =>
        Find(floor, x, y, z, top, bottom).Match;

    public static FloorMatch Match(MapFloor floor, Pin pin) => Match(floor, pin.X, pin.Y, pin.Z, pin.Top, pin.Bottom);

    /// <summary>
    /// Whether a pin belongs in the view of one floor, as tarkov-dev decides it: a pin wholly inside another
    /// floor's rectangle is left out, otherwise it has to match the shown floor.
    /// </summary>
    public static bool IsShownOn(IReadOnlyList<MapFloor> floors, MapFloor shown, Pin pin)
    {
        foreach (var other in floors)
        {
            if (other.Id == shown.Id || other.Id == BaseId)
            {
                continue;
            }

            var (match, extent) = Find(other, pin.X, pin.Y, pin.Z, pin.Top, pin.Bottom);
            if (match == FloorMatch.Full && extent?.Bounds is not null)
            {
                return false;
            }
        }

        return Match(shown, pin) != FloorMatch.None;
    }

    private static (FloorMatch Match, FloorExtent? Extent) Find(
        MapFloor floor, double x, double y, double z, double? top, double? bottom)
    {
        var high = top ?? y;
        var low = bottom ?? y;
        foreach (var extent in floor.Extents)
        {
            if (extent.Height is not [var from, var to] || !(high >= from && low < to))
            {
                continue;
            }

            if (extent.Bounds is null || extent.Bounds.Any(area => Contains(area, x, z)))
            {
                return (low >= from && high <= to ? FloorMatch.Full : FloorMatch.Partial, extent);
            }
        }

        return (FloorMatch.None, null);
    }

    private static bool Contains(FloorArea area, double x, double z) =>
        x >= Math.Min(area.X1, area.X2) && x <= Math.Max(area.X1, area.X2)
        && z >= Math.Min(area.Z1, area.Z2) && z <= Math.Max(area.Z1, area.Z2);
}
