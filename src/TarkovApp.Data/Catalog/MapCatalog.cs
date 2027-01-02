using TarkovApp.Data.Catalog;
using TarkovApp.Data.Payloads;

namespace TarkovApp.Data;

/// <summary>
/// Maps by normalized name. Variants that share a drawing (Night Factory, Ground Zero 21+, The Lab (Dark))
/// are folded into their base map; the maps without a drawing keep their own entry.
/// </summary>
public sealed class MapCatalog
{
    /// <summary>The licence of the SVG maps in the tarkov-dev-svg-maps repository. The tiles state none.</summary>
    private const string SvgLicence = "CC BY-NC-SA 4.0";

    private readonly Dictionary<string, MapInfo> _lookup = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _baseById = new(StringComparer.Ordinal);

    private MapCatalog()
    {
    }

    public IReadOnlyList<MapInfo> All { get; private set; } = [];

    /// <summary>By base or variant name ("night-factory"), tarkov.dev id, or the game's location name ("bigmap").</summary>
    public MapInfo? Find(string? nameOrId) => nameOrId is null ? null : _lookup.GetValueOrDefault(nameOrId);

    /// <summary>The base map name for a tarkov.dev map id.</summary>
    internal string? BaseOf(string? id) => id is null ? null : _baseById.GetValueOrDefault(id);

    /// <summary>
    /// The name the map shows for the exit or transit a quest names by its key, looked for on the quest's own
    /// maps first; null where no map has it.
    /// </summary>
    internal string? ExitName(string? key, IEnumerable<string> maps)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        key = key.Trim();
        return maps.Select(Find).OfType<MapInfo>().Concat(All)
            .Select(map => map.Extracts.FirstOrDefault(exit => exit.Key == key)?.Name
                ?? map.Transits.FirstOrDefault(transit => transit.Key == key + "_DESC")?.Name)
            .FirstOrDefault(name => name is not null);
    }

    internal static MapCatalog Build(RawData raw, ItemCatalog items)
    {
        var data = (raw.Maps.Maps?.Values ?? Enumerable.Empty<MapDto>())
            .Where(map => map.Id is not null && map.NormalizedName is not null)
            .ToList();

        var configs = raw.MapConfig
            .Where(group => group.NormalizedName is not null && group.Maps is { Count: > 0 })
            .ToDictionary(group => group.NormalizedName!, group => group.Maps![0], StringComparer.Ordinal);
        var baseOfVariant = configs
            .SelectMany(config => (config.Value.AltMaps ?? []).Select(variant => (variant, config.Key)))
            .ToDictionary(pair => pair.variant, pair => pair.Key, StringComparer.Ordinal);

        var catalog = new MapCatalog();
        var maps = new List<MapInfo>();
        foreach (var group in data.GroupBy(map => baseOfVariant.GetValueOrDefault(map.NormalizedName!, map.NormalizedName!)))
        {
            // The base map's own data comes first, so it wins when a variant repeats a feature.
            var members = group.OrderBy(map => map.NormalizedName == group.Key ? 0 : 1)
                .ThenBy(map => map.NormalizedName, StringComparer.Ordinal)
                .ToList();
            var config = configs.GetValueOrDefault(group.Key);
            var projection = Projection(config);
            var info = new MapInfo
            {
                Map = group.Key,
                Name = Words.Find(raw.MapsEn, members[0].Name) ?? Words.Prettify(group.Key),
                Variants = members.Select(map => map.NormalizedName!).Where(name => name != group.Key).ToList(),
                Ids = members.Select(map => map.Id!).ToList(),
                NameIds = members.Where(map => map.NameId is not null).Select(map => map.NameId!).ToList(),
                Projection = projection,
                Floors = Floors(config, projection),
                Labels = Labels(config),
                Extracts = Extracts(members, raw, items),
                Transits = Transits(members, raw, data),
                Locks = Locks(members),
                Bosses = Bosses(members, raw),
                BtrStops = BtrStops(members, raw),
            };
            maps.Add(info);

            foreach (var id in info.Ids)
            {
                catalog._baseById[id] = info.Map;
            }

            foreach (var key in info.Ids.Concat(info.NameIds).Concat(info.Variants).Append(info.Map))
            {
                catalog._lookup[key] = info;
            }
        }

        catalog.All = maps.OrderBy(map => map.Name, StringComparer.OrdinalIgnoreCase).ToList();
        return catalog;
    }

    private static MapProjectionInfo Projection(MapConfigEntry? config)
    {
        var svg = UrlPolicy.Image(config?.SvgPath);
        var tiles = UrlPolicy.Image(config?.TilePath);
        if (config is null || (svg is null && tiles is null) || config.Bounds is not { Count: 2 })
        {
            return new MapProjectionInfo { Kind = "none" };
        }

        return new MapProjectionInfo
        {
            Kind = svg is not null ? "svg" : "tiles",
            Url = svg ?? tiles,
            Rotation = config.CoordinateRotation ?? 0,
            Transform = config.Transform,
            Bounds = config.Bounds,
            SvgBounds = config.SvgBounds,
            TileSize = config.TileSize ?? 256,
            MinZoom = config.MinZoom,
            MaxZoom = config.MaxZoom,
            Author = config.Author,
            AuthorLink = config.AuthorLink,
            Licence = svg is not null ? SvgLicence : null,
            SvgLayer = svg is not null ? config.SvgLayer : null,
        };
    }

    private static IReadOnlyList<MapFloor> Floors(MapConfigEntry? config, MapProjectionInfo projection)
    {
        if (config is null || projection.Kind == "none")
        {
            return [];
        }

        // Large finite numbers stand in for an open range, because infinity cannot be written to JSON.
        double[] everywhere = [-1e9, 1e9];
        var floors = new List<MapFloor>
        {
            new(
                MapFloors.BaseId,
                config.LayerLabel ?? "Ground",
                projection.SvgLayer,
                UrlPolicy.Image(config.TilePath),
                [new FloorExtent(config.HeightRange is { Count: 2 } range ? range : everywhere, null)]),
        };
        foreach (var layer in config.Layers ?? [])
        {
            var name = layer.Name ?? "Floor";
            var id = Slug(name);
            for (var number = 2; floors.Any(floor => floor.Id == id); number++)
            {
                id = $"{Slug(name)}-{number}";
            }

            floors.Add(new(
                id,
                name,
                projection.Kind == "svg" ? layer.SvgLayer : null,
                UrlPolicy.Image(layer.TilePath),
                layer.Extents ?? []));
        }

        return floors;
    }

    private static List<MapLabel> Labels(MapConfigEntry? config) =>
        (config?.Labels ?? [])
            .Where(label => !string.IsNullOrWhiteSpace(label.Text) && label.Position is { Count: 2 })
            .Select(label => new MapLabel(
                label.Text!.Trim(), label.Position![0], label.Position[1], label.Rotation ?? 0, label.Size, label.Top, label.Bottom))
            .ToList();

    private static string Slug(string name) => string.Join(
        '-',
        new string(name.Select(c => char.IsAsciiLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static List<MapExtract> Extracts(List<MapDto> members, RawData raw, ItemCatalog items)
    {
        var extracts = new List<MapExtract>();
        foreach (var extract in members.SelectMany(map => map.Extracts ?? []))
        {
            if (extract.Id is null || extract.Position is null)
            {
                continue;
            }

            var key = extract.Name?.Trim() ?? "";
            var name = Words.Find(raw.MapsEn, extract.Name) ?? Words.Clean(key);
            var position = Point(extract.Position);

            // Variants repeat the base map's extracts, without a faction. PMC, scav and shared exits often have one
            // name and one spot and are still different exits, so two known factions have to agree.
            var namesakes = extracts.Where(other => string.Equals(other.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (namesakes.Any(other => Near(other.Position, position, 10)
                && (extract.Faction is null || other.Faction is null || other.Faction == extract.Faction)))
            {
                continue;
            }

            var factions = namesakes.Select(other => other.Faction).Distinct().ToList();
            extracts.Add(new MapExtract(
                extract.Id,
                name,
                key,
                extract.Faction ?? (factions is [var only] ? only : null),
                position,
                extract.Top,
                extract.Bottom,
                Outline(extract.Outline),
                extract.Switches is { Count: > 0 },
                extract.TransferItem?.Item is { } item
                    ? items.Get(item, (int)(extract.TransferItem.Count ?? 1))
                    : null));
        }

        return extracts;
    }

    private static List<MapTransit> Transits(List<MapDto> members, RawData raw, List<MapDto> all)
    {
        var transits = new List<MapTransit>();
        foreach (var transit in members.SelectMany(map => map.Transits ?? []))
        {
            if (transit.Id is null || transit.Position is null)
            {
                continue;
            }

            var key = transit.Description?.Trim() ?? "";
            var position = Point(transit.Position);
            if (transits.Any(other => other.Key == key && Near(other.Position, position, 10)))
            {
                continue;
            }

            var target = all.FirstOrDefault(map => map.Id == transit.Map);
            var name = Words.Find(raw.MapsEn, transit.Description)
                ?? (target is null
                    ? "Transit"
                    : "Transit to " + (Words.Find(raw.MapsEn, target.Name) ?? Words.Prettify(target.NormalizedName)));
            transits.Add(new MapTransit(
                transit.Id,
                name,
                key,
                position,
                transit.Top,
                transit.Bottom,
                Outline(transit.Outline)));
        }

        return transits;
    }

    private static List<MapStop> BtrStops(List<MapDto> members, RawData raw)
    {
        var stops = new List<MapStop>();
        foreach (var stop in members.SelectMany(map => map.BtrStops ?? []))
        {
            if (stop is not { X: { } x, Z: { } z })
            {
                continue;
            }

            var position = new MapPoint(x, stop.Y ?? 0, z);
            if (!stops.Any(other => Near(other.Position, position, 10)))
            {
                stops.Add(new MapStop(Words.Find(raw.MapsEn, stop.Name) ?? "BTR stop", position));
            }
        }

        return stops;
    }

    private static List<MapLock> Locks(List<MapDto> members)
    {
        var locks = new List<MapLock>();
        foreach (var door in members.SelectMany(map => map.Locks ?? []))
        {
            if (door.Id is null || door.Key is null || door.Position is null)
            {
                continue;
            }

            var position = Point(door.Position);
            if (!locks.Any(other => other.KeyId == door.Key && Near(other.Position, position, 3)))
            {
                locks.Add(new MapLock(door.Id, door.LockType ?? "door", door.Key, door.NeedsPower, position));
            }
        }

        return locks;
    }

    private static List<MapBossArea> Bosses(List<MapDto> members, RawData raw)
    {
        var areas = new Dictionary<(string Mob, string Zone), (double Chance, List<PointDto> Points, HashSet<string> Maps)>();
        foreach (var map in members)
        {
            foreach (var boss in map.Bosses ?? [])
            {
                foreach (var location in boss.SpawnLocations ?? [])
                {
                    if (boss.Mob is null || location.Positions is not { Count: > 0 })
                    {
                        continue;
                    }

                    var zone = Words.Find(raw.MapsEn, location.Name) ?? Words.Clean(location.Name ?? "spawn area");
                    zone = zone.Replace('_', ' ');
                    if (!areas.TryGetValue((boss.Mob, zone), out var area))
                    {
                        area = (0, [], []);
                    }

                    area.Points.AddRange(location.Positions);
                    area.Maps.Add(map.NormalizedName!);
                    areas[(boss.Mob, zone)] = (Math.Max(area.Chance, boss.SpawnChance ?? 0), area.Points, area.Maps);
                }
            }
        }

        var baseName = members[0].NormalizedName!;
        return areas
            .OrderBy(entry => entry.Key.Mob, StringComparer.Ordinal)
            .ThenBy(entry => entry.Key.Zone, StringComparer.Ordinal)
            .Select(entry =>
            {
                var mob = raw.Maps.Mobs?.GetValueOrDefault(entry.Key.Mob);
                var points = entry.Value.Points;
                return new MapBossArea(
                    entry.Key.Mob,
                    Words.Find(raw.MapsEn, mob?.Name) ?? Words.Find(raw.MapsEn, entry.Key.Mob)
                        ?? Words.Prettify(mob?.NormalizedName ?? entry.Key.Mob),
                    entry.Key.Zone,
                    entry.Value.Chance,
                    new MapPoint(points.Average(p => p.X), points.Average(p => p.Y), points.Average(p => p.Z)),
                    Geometry.Hull(points.Select(p => new PinPoint(p.X, p.Z))),
                    entry.Value.Maps.Contains(baseName)
                        ? null
                        : string.Join(", ", entry.Value.Maps.Order(StringComparer.Ordinal).Select(Words.Prettify)));
            })
            .ToList();
    }

    internal static MapPoint Point(PointDto point) => new(point.X, point.Y, point.Z);

    internal static IReadOnlyList<PinPoint>? Outline(List<PointDto>? points) =>
        points is { Count: >= 3 } ? points.Select(p => new PinPoint(p.X, p.Z)).ToList() : null;

    private static bool Near(MapPoint a, MapPoint b, double distance) =>
        Math.Abs(a.X - b.X) <= distance && Math.Abs(a.Z - b.Z) <= distance;
}
