namespace TarkovApp.Data.Payloads;

// The parts of <mode>/maps that the app uses: features for pins. Spawns and loot are dropped.

internal sealed class MapsData
{
    public Dictionary<string, MapDto>? Maps { get; set; }
    public Dictionary<string, MobDto>? Mobs { get; set; }
}

internal sealed class MapDto
{
    public string? Id { get; set; }
    public string? Name { get; set; }
    public string? NormalizedName { get; set; }
    public string? NameId { get; set; }
    public List<ExtractDto>? Extracts { get; set; }
    public List<TransitDto>? Transits { get; set; }
    public List<LockDto>? Locks { get; set; }
    public List<BossDto>? Bosses { get; set; }
    public List<BtrStopDto>? BtrStops { get; set; }
}

/// <summary>A place where the BTR stops; x, y and z stand beside its name.</summary>
internal sealed class BtrStopDto
{
    public string? Name { get; set; }
    public double? X { get; set; }
    public double? Y { get; set; }
    public double? Z { get; set; }
}

// "switch" is left out on purpose: it is either false or a string.
internal sealed class ExtractDto
{
    public string? Id { get; set; }
    public string? Name { get; set; }
    public string? Faction { get; set; }
    public List<string>? Switches { get; set; }
    public TransferItemDto? TransferItem { get; set; }
    public PointDto? Position { get; set; }
    public List<PointDto>? Outline { get; set; }
    public double? Top { get; set; }
    public double? Bottom { get; set; }
}

internal sealed class TransferItemDto
{
    public string? Item { get; set; }
    public double? Count { get; set; }
}

internal sealed class TransitDto
{
    public string? Id { get; set; }
    public string? Description { get; set; }

    /// <summary>The id of the map the transit leads to.</summary>
    public string? Map { get; set; }

    public PointDto? Position { get; set; }
    public List<PointDto>? Outline { get; set; }
    public double? Top { get; set; }
    public double? Bottom { get; set; }
}

internal sealed class LockDto
{
    public string? Id { get; set; }
    public string? LockType { get; set; }
    public string? Key { get; set; }
    public bool NeedsPower { get; set; }
    public PointDto? Position { get; set; }
}

internal sealed class BossDto
{
    public string? Mob { get; set; }
    public double? SpawnChance { get; set; }
    public List<SpawnLocationDto>? SpawnLocations { get; set; }
}

internal sealed class SpawnLocationDto
{
    public string? Name { get; set; }
    public List<PointDto>? Positions { get; set; }
}

internal sealed class MobDto
{
    public string? Name { get; set; }
    public string? NormalizedName { get; set; }
}
