using System.Text.Json;
using System.Text.Json.Serialization;

namespace TarkovApp.Data;

/// <summary>How a map is drawn, as the contract's MapDetail.projection.</summary>
public sealed record MapProjectionInfo
{
    /// <summary>"svg", "tiles" or "none".</summary>
    public required string Kind { get; init; }

    /// <summary>The SVG address, or the tile template with {z}, {x} and {y}. Null for "none".</summary>
    public string? Url { get; init; }

    /// <summary>coordinateRotation in degrees.</summary>
    public double Rotation { get; init; }

    /// <summary>[a, b, c, d] of the tile transform. Also needed on SVG maps that have tile floors.</summary>
    public IReadOnlyList<double>? Transform { get; init; }

    /// <summary>Two corners as [x, z] in world coordinates.</summary>
    public IReadOnlyList<IReadOnlyList<double>>? Bounds { get; init; }

    /// <summary>The rectangle the SVG is stretched over, when it differs from <see cref="Bounds"/>.</summary>
    public IReadOnlyList<IReadOnlyList<double>>? SvgBounds { get; init; }

    public int? TileSize { get; init; }
    public int? MinZoom { get; init; }
    public int? MaxZoom { get; init; }
    public string? Author { get; init; }
    public string? AuthorLink { get; init; }

    /// <summary>"CC BY-NC-SA 4.0" for the SVG maps; no licence is stated for the tiles.</summary>
    public string? Licence { get; init; }

    /// <summary>The SVG group of the ground floor.</summary>
    public string? SvgLayer { get; init; }
}

/// <summary>A floor. The first floor of a drawable map is the base ("base"); the others are overlays.</summary>
public sealed record MapFloor(
    string Id,
    string Name,
    string? SvgLayer,
    string? TileUrl,
    IReadOnlyList<FloorExtent> Extents);

/// <summary>A height range, optionally limited to rectangles.</summary>
public sealed record FloorExtent(IReadOnlyList<double> Height, IReadOnlyList<FloorArea>? Bounds);

/// <summary>A rectangle of a floor, written like the source config: [[x1, z1], [x2, z2], "name"].</summary>
[JsonConverter(typeof(FloorAreaConverter))]
public sealed record FloorArea(double X1, double Z1, double X2, double Z2, string? Name);

internal sealed class FloorAreaConverter : JsonConverter<FloorArea>
{
    public override FloorArea Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() < 2)
        {
            throw new JsonException("A floor rectangle must be [[x1, z1], [x2, z2], name].");
        }

        var first = root[0];
        var second = root[1];
        var name = root.GetArrayLength() > 2 && root[2].ValueKind == JsonValueKind.String ? root[2].GetString() : null;
        return new FloorArea(first[0].GetDouble(), first[1].GetDouble(), second[0].GetDouble(), second[1].GetDouble(), name);
    }

    public override void Write(Utf8JsonWriter writer, FloorArea value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        WritePoint(writer, value.X1, value.Z1);
        WritePoint(writer, value.X2, value.Z2);
        if (value.Name is not null)
        {
            writer.WriteStringValue(value.Name);
        }

        writer.WriteEndArray();
    }

    private static void WritePoint(Utf8JsonWriter writer, double x, double z)
    {
        writer.WriteStartArray();
        writer.WriteNumberValue(x);
        writer.WriteNumberValue(z);
        writer.WriteEndArray();
    }
}

/// <summary>
/// A place name written on a map. Rotation turns the text on the screen, in degrees; size is a percentage
/// (100 when missing); top and bottom limit the name to a height range.
/// </summary>
public sealed record MapLabel(string Text, double X, double Z, double Rotation, double? Size, double? Top, double? Bottom);

public readonly record struct MapPoint(double X, double Y, double Z);

public sealed record MapExtract(
    string Id,
    string Name,
    string Key,
    string? Faction,
    MapPoint Position,
    double? Top,
    double? Bottom,
    IReadOnlyList<PinPoint>? Outline,
    bool NeedsSwitch,
    Item? TransferItem);

public sealed record MapTransit(
    string Id,
    string Name,
    string Key,
    MapPoint Position,
    double? Top,
    double? Bottom,
    IReadOnlyList<PinPoint>? Outline);

/// <summary>A place where the BTR stops on its round, such as "Scav Bunker".</summary>
public sealed record MapStop(string Name, MapPoint Position);

/// <summary>A locked door or trunk and the key that opens it.</summary>
public sealed record MapLock(string Id, string LockType, string KeyId, bool NeedsPower, MapPoint Position);

/// <summary>Where a boss can spawn: the middle of the zone's spawn points and their outline.</summary>
public sealed record MapBossArea(
    string Mob,
    string BossName,
    string ZoneName,
    double Chance,
    MapPoint Center,
    IReadOnlyList<PinPoint>? Outline,
    string? OnlyOn);

/// <summary>A base map with the features of its variants merged in.</summary>
public sealed record MapInfo
{
    /// <summary>Normalized name of the base map, such as "factory".</summary>
    public required string Map { get; init; }

    public required string Name { get; init; }

    /// <summary>Variants folded into this map, such as "night-factory".</summary>
    public IReadOnlyList<string> Variants { get; init; } = [];

    /// <summary>tarkov.dev map ids of the base map and its variants.</summary>
    public IReadOnlyList<string> Ids { get; init; } = [];

    /// <summary>The game's location names (nameId), as they appear in logs, such as "bigmap" or "factory4_night".</summary>
    public IReadOnlyList<string> NameIds { get; init; } = [];

    public required MapProjectionInfo Projection { get; init; }
    public IReadOnlyList<MapFloor> Floors { get; init; } = [];
    public IReadOnlyList<MapLabel> Labels { get; init; } = [];
    public IReadOnlyList<MapExtract> Extracts { get; init; } = [];
    public IReadOnlyList<MapTransit> Transits { get; init; } = [];
    public IReadOnlyList<MapLock> Locks { get; init; } = [];
    public IReadOnlyList<MapBossArea> Bosses { get; init; } = [];
    public IReadOnlyList<MapStop> BtrStops { get; init; } = [];

    public bool Drawable => Projection.Kind != "none";
}
