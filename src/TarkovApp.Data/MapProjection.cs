namespace TarkovApp.Data;

/// <summary>
/// World coordinates to map image coordinates. World x and z are the ground plane, y is height.
/// Ported from tarkov-dev (MIT, see THIRD-PARTY.txt) as restated in docs\research\02-data-sources.md, section 3.
/// </summary>
public static class MapProjection
{
    /// <summary>Rotates a ground point by the map's coordinateRotation.</summary>
    public static (double X, double Y) Rotate(double x, double z, double degrees)
    {
        var angle = degrees * Math.PI / 180;
        var cos = Math.Cos(angle);
        var sin = Math.Sin(angle);
        return ((x * cos) - (z * sin), (x * sin) + (z * cos));
    }

    /// <summary>Pixel position in the tile pyramid at a zoom level; the tile is (pixel / tileSize) rounded down.</summary>
    public static (double X, double Y) ToTilePixel(MapProjectionInfo map, double x, double z, int zoom)
    {
        if (map.Transform is not [var a, var b, var c, var d])
        {
            throw new InvalidOperationException("The map has no tile transform.");
        }

        var (rx, ry) = Rotate(x, z, map.Rotation);
        var scale = Math.Pow(2, zoom);
        return (scale * ((a * rx) + b), scale * ((-c * ry) + d));
    }

    /// <summary>
    /// Position in the SVG's viewBox units. The SVG is stretched over svgBounds (or bounds), keeps its
    /// proportions and is centred. The tile transform plays no part.
    /// </summary>
    public static (double X, double Y) ToSvg(MapProjectionInfo map, double viewWidth, double viewHeight, double x, double z)
    {
        var corners = map.SvgBounds ?? map.Bounds
            ?? throw new InvalidOperationException("The map has no bounds.");
        var (x1, y1) = Rotate(corners[0][0], corners[0][1], map.Rotation);
        var (x2, y2) = Rotate(corners[1][0], corners[1][1], map.Rotation);
        var minX = Math.Min(x1, x2);
        var maxY = Math.Max(y1, y2);
        var width = Math.Abs(x2 - x1);
        var height = Math.Abs(y2 - y1);

        var scale = Math.Min(width / viewWidth, height / viewHeight); // world units per SVG unit
        var offsetX = (width - (viewWidth * scale)) / 2;
        var offsetY = (height - (viewHeight * scale)) / 2;
        var (rx, ry) = Rotate(x, z, map.Rotation);
        return ((rx - minX - offsetX) / scale, (maxY - ry - offsetY) / scale);
    }

    /// <summary>How far, in world units, a point lies outside the map's bounds; 0 when it is inside.</summary>
    public static double OutsideBounds(MapProjectionInfo map, double x, double z)
    {
        if (map.Bounds is not [[var x1, var z1], [var x2, var z2]])
        {
            return 0;
        }

        var dx = Math.Max(0, Math.Max(Math.Min(x1, x2) - x, x - Math.Max(x1, x2)));
        var dz = Math.Max(0, Math.Max(Math.Min(z1, z2) - z, z - Math.Max(z1, z2)));
        return Math.Sqrt((dx * dx) + (dz * dz));
    }
}
