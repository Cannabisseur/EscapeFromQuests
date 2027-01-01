namespace TarkovApp.Data.Catalog;

internal static class Geometry
{
    /// <summary>The convex outline of a set of ground points, or null when they do not span an area.</summary>
    public static IReadOnlyList<PinPoint>? Hull(IEnumerable<PinPoint> points)
    {
        var sorted = points.Distinct().OrderBy(p => p.X).ThenBy(p => p.Z).ToList();
        if (sorted.Count < 3)
        {
            return null;
        }

        static double Cross(PinPoint o, PinPoint a, PinPoint b) =>
            ((a.X - o.X) * (b.Z - o.Z)) - ((a.Z - o.Z) * (b.X - o.X));

        var hull = new List<PinPoint>();
        foreach (var side in new[] { sorted, Enumerable.Reverse(sorted).ToList() })
        {
            var start = hull.Count;
            foreach (var point in side)
            {
                while (hull.Count >= start + 2 && Cross(hull[^2], hull[^1], point) <= 0)
                {
                    hull.RemoveAt(hull.Count - 1);
                }

                hull.Add(point);
            }

            hull.RemoveAt(hull.Count - 1);
        }

        return hull.Count >= 3 ? hull : null;
    }
}
