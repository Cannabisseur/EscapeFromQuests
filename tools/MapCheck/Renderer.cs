using System.Globalization;
using TarkovApp.Data;

namespace MapCheck;

/// <summary>Draws one map: a picture per floor, then the lists that go with the numbers and names.</summary>
internal sealed class Renderer(Settings settings, ImageCache images, MapDetail map)
{
    private readonly Page _page = new($"{map.Name} - MapCheck");

    public async Task<string> RenderAsync()
    {
        var suffix = settings.Floor is null ? "" : "-" + settings.Floor;
        var numbers = map.Pins.Where(p => p.Kind == "objective").Select((pin, index) => (pin.Id, index + 1))
            .ToDictionary(p => p.Id, p => p.Item2);
        _page.Add($"<h1>{Page.Encode(map.Name)}</h1>");
        _page.Add($"<p>{Page.Encode(Summary())}</p>");

        if (map.Projection.Kind == "none")
        {
            _page.Add("<p>This map has no drawing.</p>");
        }
        else
        {
            var drawing = map.Projection.Kind == "svg" && await images.GetAsync(map.Projection.Url) is { } file
                ? SvgDrawing.Load(file)
                : null;
            if (map.Projection.Kind == "svg" && drawing is null)
            {
                _page.Add("<p>The drawing could not be downloaded.</p>");
            }
            else
            {
                foreach (var floor in map.Floors.Where(f => settings.Floor is null || f.Id == settings.Floor))
                {
                    await DrawFloorAsync(floor, drawing, numbers);
                }
            }
        }

        Lists(numbers);
        var path = Path.Combine(settings.OutFolder, $"{map.Map}{suffix}.html");
        _page.Save(path);
        return path;
    }

    private string Summary() =>
        $"{map.Projection.Kind}, rotation {Page.Number(map.Projection.Rotation)}, {map.Floors.Count} floors, "
        + string.Join(", ", map.Pins.GroupBy(p => p.Kind).Select(g => $"{g.Count()} {g.Key}"))
        + $", {map.Unplaced.Count} objectives without a position"
        + (map.Projection.Author is null ? "" : $". Drawing by {map.Projection.Author}, {map.Projection.Licence}");

    private async Task DrawFloorAsync(MapFloor floor, SvgDrawing? drawing, Dictionary<string, int> numbers)
    {
        var overlay = floor.Id != MapFloors.BaseId;
        double minX = 0, minY = 0, width, height;
        var layers = new List<string>();
        Func<double, double, (double X, double Y)> place;

        if (drawing is not null)
        {
            (minX, minY, width, height) = (drawing.MinX, drawing.MinY, drawing.Width, drawing.Height);
            place = (x, z) =>
            {
                var (px, py) = MapProjection.ToSvg(map.Projection, drawing.Width, drawing.Height, x, z);
                return (px + drawing.MinX, py + drawing.MinY);
            };

            var copy = $"{map.Map}-{floor.Id}.svg";
            drawing.Save(
                Path.Combine(settings.OutFolder, copy), map.Projection.SvgLayer, overlay ? floor.SvgLayer : null,
                fadeGround: overlay);
            layers.Add(Image(copy, minX, minY, width, height, 1));
            if (overlay && floor.SvgLayer is null && floor.TileUrl is not null)
            {
                // A floor that only exists as tiles: lay them over the drawing through the tile transform.
                layers.AddRange(await TilesAsync(floor.TileUrl, place, 1));
            }
        }
        else
        {
            var zoom = settings.Zoom;
            width = height = (map.Projection.TileSize ?? 256) * Math.Pow(2, zoom);
            place = (x, z) => MapProjection.ToTilePixel(map.Projection, x, z, zoom);
            var ground = map.Floors[0].TileUrl ?? map.Projection.Url!;
            layers.AddRange(await TilesAsync(ground, place, overlay ? 0.3 : 1));
            if (overlay && floor.TileUrl is not null)
            {
                layers.AddRange(await TilesAsync(floor.TileUrl, place, 1));
            }

            (minX, minY, width, height) = Crop(place, width);
        }

        var unit = Math.Max(width, height) / 100;
        var outlines = new List<string>();
        var markers = new List<string>();
        var names = new Names(unit, minX + (width * 0.8));
        var onFloor = 0;

        // Faded pins of other floors first, so this floor's pins lie on top.
        foreach (var (pin, shown) in map.Pins
            .Select(pin => (Pin: pin, Shown: MapFloors.IsShownOn(map.Floors, floor, pin)))
            .OrderBy(p => p.Shown)
            .ThenBy(p => p.Pin.Kind == "objective" ? 1 : 0))
        {
            if (shown && pin.Outline is { Count: > 2 } outline)
            {
                var points = string.Join(' ', outline.Select(corner => place(corner.X, corner.Z))
                    .Select(p => $"{Page.Number(p.X)},{Page.Number(p.Y)}"));
                // Boss areas can cover a whole map, so they are barely filled.
                var (colour, fill) = pin.Kind == "boss" ? ("#ff6482", "0.04") : ("#ff3b30", "0.15");
                outlines.Add($"<polygon points='{points}' fill='{colour}' fill-opacity='{fill}' stroke='{colour}' stroke-width='{Page.Number(unit * 0.15)}'/>");
            }

            var (x, y) = place(pin.X, pin.Z);
            Name? name = null;
            if (shown)
            {
                name = pin.Kind == "objective"
                    ? new Name(numbers[pin.Id].ToString(CultureInfo.InvariantCulture), x, y + (0.32 * unit), "middle")
                    : names.Place(Label(pin), x, y);
                onFloor++;
            }

            markers.Add(Page.Marker(pin, x, y, unit, name));
        }

        _page.Add($"<h2 id='{floor.Id}'>{Page.Encode(floor.Name)} ({onFloor} pins)</h2>");
        _page.Add($"<svg class='map' id='map-{floor.Id}' viewBox='{Page.Number(minX)} {Page.Number(minY)} {Page.Number(width)} {Page.Number(height)}'>");
        _page.Add(string.Join('\n', layers));
        _page.Add(string.Join('\n', outlines));
        _page.Add(string.Join('\n', markers));
        _page.Add("</svg>");
    }

    /// <summary>Exits that share a name (the PMC and the scav one) also say whose they are.</summary>
    private string Label(Pin pin) =>
        pin.Kind == "extract" && map.Pins.Count(other => other.Kind == "extract" && other.Title == pin.Title) > 1
            ? $"{pin.Title} ({pin.Faction})"
            : pin.Title;

    /// <summary>The tiles of one floor that touch the map's bounds, placed through world coordinates.</summary>
    private async Task<List<string>> TilesAsync(string template, Func<double, double, (double X, double Y)> place, double opacity)
    {
        var tiles = new List<string>();
        if (map.Projection.Transform is null || map.Projection.Bounds is not [[var x1, var z1], [var x2, var z2]])
        {
            return tiles;
        }

        var zoom = settings.Zoom;
        var size = map.Projection.TileSize ?? 256;
        var corners = new[] { (x1, z1), (x1, z2), (x2, z1), (x2, z2) }
            .Select(c => MapProjection.ToTilePixel(map.Projection, c.Item1, c.Item2, zoom))
            .ToArray();
        var last = (1 << zoom) - 1;
        int First(Func<(double X, double Y), double> axis) => Math.Clamp((int)Math.Floor(corners.Min(axis) / size), 0, last);
        int Last(Func<(double X, double Y), double> axis) => Math.Clamp((int)Math.Ceiling(corners.Max(axis) / size) - 1, 0, last);

        for (var column = First(c => c.X); column <= Last(c => c.X); column++)
        {
            for (var row = First(c => c.Y); row <= Last(c => c.Y); row++)
            {
                var url = template
                    .Replace("{z}", zoom.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                    .Replace("{x}", column.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                    .Replace("{y}", row.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
                if (await images.GetAsync(url) is not { } file)
                {
                    continue;
                }

                var from = place(WorldX(column, row), WorldZ(column, row));
                var to = place(WorldX(column + 1, row + 1), WorldZ(column + 1, row + 1));
                var link = Path.GetRelativePath(settings.OutFolder, file).Replace('\\', '/');
                tiles.Add(Image(
                    link, Math.Min(from.X, to.X), Math.Min(from.Y, to.Y), Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y), opacity));
            }
        }

        return tiles;

        // The reverse of ToTilePixel, for a tile corner.
        (double X, double Z) World(int column, int row)
        {
            var t = map.Projection.Transform!;
            var scale = Math.Pow(2, zoom);
            var rotatedX = ((column * size / scale) - t[1]) / t[0];
            var rotatedY = -((row * size / scale) - t[3]) / t[2];
            var (x, z) = MapProjection.Rotate(rotatedX, rotatedY, -map.Projection.Rotation);
            return (x, z);
        }

        double WorldX(int column, int row) => World(column, row).X;
        double WorldZ(int column, int row) => World(column, row).Z;
    }

    /// <summary>A tile map's bounds rarely fill the square pyramid; show the bounds only.</summary>
    private (double X, double Y, double Width, double Height) Crop(Func<double, double, (double X, double Y)> place, double full)
    {
        if (map.Projection.Bounds is not [[var x1, var z1], [var x2, var z2]])
        {
            return (0, 0, full, full);
        }

        var first = place(x1, z1);
        var second = place(x2, z2);
        return (Math.Min(first.X, second.X), Math.Min(first.Y, second.Y), Math.Abs(second.X - first.X), Math.Abs(second.Y - first.Y));
    }

    private static string Image(string link, double x, double y, double width, double height, double opacity) =>
        $"<image href='{Page.Encode(string.Join('/', link.Split('/').Select(Uri.EscapeDataString)))}' x='{Page.Number(x)}' y='{Page.Number(y)}' width='{Page.Number(width)}'"
        + $" height='{Page.Number(height)}' opacity='{Page.Number(opacity)}' preserveAspectRatio='none'/>";

    private void Lists(Dictionary<string, int> numbers)
    {
        _page.Add("<h2>Numbered objectives</h2><table><tr><th>#</th><th>Quest</th><th>Objective</th><th>Height</th></tr>");
        foreach (var pin in map.Pins.Where(p => p.Kind == "objective"))
        {
            _page.Add($"<tr><td>{numbers[pin.Id]}</td><td>{Page.Encode(pin.Title)}</td><td>{Page.Encode(pin.Subtitle)}</td><td>{Page.Number(pin.Y)}</td></tr>");
        }

        _page.Add("</table><h2>Without a position</h2><table><tr><th>Quest</th><th>Objective</th><th>Hint</th></tr>");
        foreach (var item in map.Unplaced)
        {
            _page.Add($"<tr><td>{Page.Encode(item.QuestName)}</td><td>{Page.Encode(item.Text)}</td><td>{Page.Encode(item.Hint)}</td></tr>");
        }

        _page.Add("</table>");
    }
}
