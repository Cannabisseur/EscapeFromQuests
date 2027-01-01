namespace TarkovApp.Data.Payloads;

// The parts of <mode>/items that an imported profile needs.

/// <summary>One row of the level table. <see cref="Exp"/> is what that one level asks for, not the total.</summary>
internal sealed class PlayerLevelDto
{
    public double? Level { get; set; }
    public double? Exp { get; set; }
}

internal sealed class SkillDto
{
    public string? Id { get; set; }

    /// <summary>A translation key in items_en, such as "MagDrills".</summary>
    public string? Name { get; set; }
}
