using System.Text.Json;

namespace TarkovApp.Data.Payloads;

// The parts of json.tarkov.dev's <mode>/tasks that the app uses. Properties left out here are dropped
// from the local copy.

internal sealed class ApiEnvelope<T>
{
    public T? Data { get; set; }
}

internal sealed class TasksData
{
    public Dictionary<string, TaskDto>? Tasks { get; set; }
    public Dictionary<string, QuestItemDto>? QuestItems { get; set; }
    public Dictionary<string, AchievementDto>? Achievements { get; set; }
}

internal sealed class TaskDto
{
    public string? Id { get; set; }
    public string? Name { get; set; }
    public string? NormalizedName { get; set; }
    public string? Trader { get; set; }
    public string? Map { get; set; }
    public string? WikiLink { get; set; }
    public string? TaskImageLink { get; set; }
    public double? MinPlayerLevel { get; set; }
    public string? FactionName { get; set; }
    public List<TaskRequirementDto>? TaskRequirements { get; set; }
    public List<TraderRequirementDto>? TraderRequirements { get; set; }
    public List<OtherRequirementDto>? OtherRequirements { get; set; }
    public List<ObjectiveDto>? Objectives { get; set; }
    public List<FailConditionDto>? FailConditions { get; set; }
    public List<NeededKeyDto>? NeededKeys { get; set; }
    public RewardsDto? StartRewards { get; set; }
    public RewardsDto? FinishRewards { get; set; }
    public bool Restartable { get; set; }
    public double? Experience { get; set; }
    public double? AvailableDelaySecondsMin { get; set; }
    public double? AvailableDelaySecondsMax { get; set; }

    /// <summary>Requirements of corrections.json, as text: what the data has no place for.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public List<string>? AddedRequirements { get; set; }
}

internal sealed class TaskRequirementDto
{
    public string? Task { get; set; }
    public List<string>? Status { get; set; }
}

/// <summary>What fails a quest: finishing another one, how a raid ends, who is killed, and a few more.</summary>
internal sealed class FailConditionDto
{
    public string? Type { get; set; }
    public string? Task { get; set; }
    public List<string>? Status { get; set; }
    public List<string>? Maps { get; set; }
    public List<string>? Items { get; set; }
    public List<string>? UseAny { get; set; }
    public string? ExitName { get; set; }
    public List<string>? ExitStatus { get; set; }
    public List<string>? TargetNames { get; set; }
    public string? ShotType { get; set; }
    public double? Value { get; set; }
    public string? Trader { get; set; }
}

internal sealed class TraderRequirementDto
{
    public string? RequirementType { get; set; }
    public string? CompareMethod { get; set; }
    public double? Value { get; set; }
    public string? Trader { get; set; }
}

internal sealed class OtherRequirementDto
{
    public string? Type { get; set; }
    public string? VariableId { get; set; }
    public string? CompareMethod { get; set; }
    public double? Value { get; set; }
    public List<string>? Traders { get; set; }

    /// <summary>For "questPool": the quests that count.</summary>
    public List<string>? Quests { get; set; }
}

internal sealed class ObjectiveDto
{
    public string? Id { get; set; }
    public string? Description { get; set; }
    public string? Type { get; set; }
    public bool Optional { get; set; }
    public double? Count { get; set; }
    public List<string>? Maps { get; set; }
    public List<string>? Items { get; set; }
    public string? QuestItem { get; set; }
    public string? MarkerItem { get; set; }
    public List<string>? UseAny { get; set; }
    public string? Item { get; set; }
    public List<string>? ContainsAll { get; set; }
    public bool? FoundInRaid { get; set; }
    public List<ZoneDto>? Zones { get; set; }
    public List<LocationDto>? PossibleLocations { get; set; }
    public List<List<string>>? RequiredKeys { get; set; }
    public List<string>? TargetNames { get; set; }
    public string? ExitName { get; set; }
    public List<string>? ExitStatus { get; set; }
    public List<string>? BodyParts { get; set; }
    public CompareDto? Distance { get; set; }
    public double? TimeFromHour { get; set; }
    public double? TimeUntilHour { get; set; }
    public List<string>? UsingWeapon { get; set; }
    public List<JsonElement>? Wearing { get; set; }
    public List<JsonElement>? NotWearing { get; set; }
    public string? Skill { get; set; }
    public double? Level { get; set; }
    public string? Trader { get; set; }

    // more of what decides whether the step counts (ConditionBuilder)
    public List<List<string>>? UsingWeaponMods { get; set; }
    public string? ShotType { get; set; }
    public JsonElement? PlayerHealthEffect { get; set; }
    public JsonElement? EnemyHealthEffect { get; set; }
    public JsonElement? HealthEffect { get; set; }
    public double? DogTagLevel { get; set; }
    public JsonElement? MinDurability { get; set; }
    public JsonElement? MaxDurability { get; set; }
    public List<string>? ContainsCategory { get; set; }
    public JsonElement? BuildAttributes { get; set; }
}

internal sealed class CompareDto
{
    public double? Value { get; set; }
    public string? CompareMethod { get; set; }
}

internal sealed class PointDto
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
}

internal sealed class ZoneDto
{
    public string? Id { get; set; }
    public string? Map { get; set; }
    public PointDto? Position { get; set; }
    public List<PointDto>? Outline { get; set; }
    public double? Top { get; set; }
    public double? Bottom { get; set; }

    /// <summary>Set for a place of corrections.json: placed by hand, within this many metres.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public double? HandRadius { get; set; }
}

internal sealed class LocationDto
{
    public string? Map { get; set; }
    public List<PointDto>? Positions { get; set; }
}

internal sealed class NeededKeyDto
{
    public string? Map { get; set; }
    public List<string>? Keys { get; set; }
}

internal sealed class RewardsDto
{
    public List<StandingRewardDto>? TraderStanding { get; set; }
    public List<ItemRewardDto>? Items { get; set; }
    public List<OfferRewardDto>? OfferUnlock { get; set; }
    public List<SkillRewardDto>? SkillLevelReward { get; set; }
    public List<CraftRewardDto>? CraftUnlock { get; set; }
    public List<CustomizationRewardDto>? Customization { get; set; }
    public List<string>? TraderUnlock { get; set; }
    public List<string>? Achievement { get; set; }
    public List<string>? TraderDialogueUnlock { get; set; }
    public List<JsonElement>? LocationUnlock { get; set; }
}

internal sealed class StandingRewardDto
{
    public double? Standing { get; set; }
    public string? Trader { get; set; }
}

internal sealed class ItemRewardDto
{
    public string? Item { get; set; }
    public double? Count { get; set; }
}

internal sealed class OfferRewardDto
{
    public string? Item { get; set; }
    public string? Trader { get; set; }
    public double? Level { get; set; }
}

internal sealed class SkillRewardDto
{
    public string? Skill { get; set; }
    public double? Level { get; set; }
}

internal sealed class CraftRewardDto
{
    public string? Item { get; set; }
    public string? Station { get; set; }
    public double? Level { get; set; }
    public double? Count { get; set; }
}

internal sealed class CustomizationRewardDto
{
    public string? Name { get; set; }
    public string? CustomizationType { get; set; }
}

internal sealed class QuestItemDto
{
    public string? Id { get; set; }
    public string? Name { get; set; }
    public string? ShortName { get; set; }
    public string? IconLink { get; set; }
}

internal sealed class AchievementDto
{
    public string? Name { get; set; }
    public string? NormalizedRarity { get; set; }
}
