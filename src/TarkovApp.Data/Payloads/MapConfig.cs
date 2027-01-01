namespace TarkovApp.Data.Payloads;

// tarkov-dev's src/data/maps.json: how each map is drawn. Only the "interactive" entries are used.

internal sealed class MapConfigGroup
{
    public string? NormalizedName { get; set; }
    public List<MapConfigEntry>? Maps { get; set; }
}

internal sealed class MapConfigEntry
{
    public string? Key { get; set; }
    public string? Projection { get; set; }
    public List<string>? AltMaps { get; set; }
    public int? TileSize { get; set; }
    public int? MinZoom { get; set; }
    public int? MaxZoom { get; set; }
    public List<double>? Transform { get; set; }
    public double? CoordinateRotation { get; set; }
    public List<List<double>>? Bounds { get; set; }
    public List<List<double>>? SvgBounds { get; set; }
    public string? Author { get; set; }
    public string? AuthorLink { get; set; }
    public string? SvgPath { get; set; }
    public string? SvgLayer { get; set; }
    public string? TilePath { get; set; }
    public List<double>? HeightRange { get; set; }
    public string? LayerLabel { get; set; }
    public List<MapConfigLayer>? Layers { get; set; }
    public List<MapConfigLabel>? Labels { get; set; }
}

/// <summary>A place name. Position is [x, z] in world coordinates; a few rotations are written as strings.</summary>
internal sealed class MapConfigLabel
{
    public List<double>? Position { get; set; }
    public string? Text { get; set; }
    public double? Rotation { get; set; }
    public double? Size { get; set; }
    public double? Top { get; set; }
    public double? Bottom { get; set; }
}

internal sealed class MapConfigLayer
{
    public string? Name { get; set; }
    public string? SvgLayer { get; set; }
    public string? TilePath { get; set; }
    public List<FloorExtent>? Extents { get; set; }
}
