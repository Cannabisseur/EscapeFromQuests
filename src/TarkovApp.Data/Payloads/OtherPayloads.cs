using System.Text.Json;

namespace TarkovApp.Data.Payloads;

internal sealed class ItemsData
{
    public Dictionary<string, ItemDto>? Items { get; set; }

    // for the imported profile (StatsCatalog)
    public List<PlayerLevelDto>? PlayerLevels { get; set; }
    public List<SkillDto>? Skills { get; set; }
}

internal sealed class ItemDto
{
    public string? Name { get; set; }
    public string? ShortName { get; set; }
    public string? NormalizedName { get; set; }
    public string? IconLink { get; set; }

    /// <summary>The handbook groups the item is in, the nearest first.</summary>
    public List<string>? HandbookCategories { get; set; }
}

internal sealed class TraderDto
{
    public string? Id { get; set; }
    public string? Name { get; set; }
    public string? NormalizedName { get; set; }
    public string? ImageLink { get; set; }
}

internal sealed class HideoutDto
{
    public string? Id { get; set; }
    public string? Name { get; set; }
    public string? NormalizedName { get; set; }
    public string? ImageLink { get; set; }
    public List<HideoutLevelDto>? Levels { get; set; }
}

internal sealed class HideoutLevelDto
{
    public double? Level { get; set; }
    public List<HideoutItemDto>? ItemRequirements { get; set; }
}

internal sealed class HideoutItemDto
{
    public string? Item { get; set; }
    public double? Count { get; set; }

    /// <summary>An object, or an empty array, depending on the entry.</summary>
    public JsonElement? Attributes { get; set; }
}
