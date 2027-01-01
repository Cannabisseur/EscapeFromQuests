using System.Text.Json;

namespace TarkovApp.Data.Tests;

/// <summary>With Web JSON defaults the records give the property names of docs\CONTRACT.md.</summary>
public sealed class ContractShapeTests
{
    private static readonly TarkovData Data = Fixtures.Load();
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static JsonElement Json<T>(T value) => JsonSerializer.SerializeToElement(value, Web);

    private static void HasProperties(JsonElement element, params string[] names) =>
        Assert.All(names, name => Assert.True(element.TryGetProperty(name, out _), $"missing {name}: {element}"));

    [Fact]
    public void Map_detail_pin_and_unplaced_match_the_contract()
    {
        var detail = Json(Data.Pins.Detail("customs", ["q1", "q2", "q3"])!);

        HasProperties(detail, "map", "name", "projection", "floors", "labels", "pins", "unplaced");
        HasProperties(detail.GetProperty("labels")[0], "text", "x", "z", "rotation", "size", "top", "bottom");
        HasProperties(detail.GetProperty("projection"),
            "kind", "url", "rotation", "transform", "bounds", "svgBounds", "tileSize", "minZoom", "maxZoom", "author", "licence");
        HasProperties(detail.GetProperty("floors")[1], "id", "name", "svgLayer", "tileUrl", "extents");
        HasProperties(detail.GetProperty("pins")[0],
            "id", "kind", "x", "y", "z", "top", "bottom", "outline", "title", "subtitle", "questId", "objectiveId", "objectiveType", "faction", "mine");
        HasProperties(detail.GetProperty("unplaced")[0], "questId", "questName", "objectiveId", "text", "type", "hint", "anyMap");

        // Floor rectangles keep the source config's array form.
        var area = detail.GetProperty("floors")[1].GetProperty("extents")[0].GetProperty("bounds")[0];
        Assert.Equal("[[20,20],[-20,-20],\"dorms\"]", area.GetRawText());
    }

    [Fact]
    public void Quest_item_reward_and_requirement_match_the_contract()
    {
        var quest = Data.Quests.Find("q1")!;

        HasProperties(Json(quest), "id", "name", "group", "trader", "type", "loyaltyLevel", "minLevel", "maps", "description",
            "imageUrl", "wikiUrl", "objectives", "requiredKeys", "startItems", "rewards");
        HasProperties(Json(quest.Trader), "id", "name", "imageUrl");
        HasProperties(Json(quest.Objectives[0]), "id", "type", "text", "optional", "target", "foundInRaid", "maps", "items", "anyItem");
        HasProperties(Json(quest.StartItems[0]), "id", "name", "shortName", "iconUrl", "count", "foundInRaid");
        HasProperties(Json(quest.Rewards[0]), "kind", "text", "item");
        HasProperties(Json(Requirements.Evaluate(quest)[0]), "kind", "text", "met", "questId");
        HasProperties(Json(Data.Pins.Rows(["q1"])[0]), "map", "name", "drawable", "activeObjectives", "pinCount");
    }

    [Fact]
    public void Floors_survive_a_round_trip()
    {
        var floors = Data.Maps.Find("customs")!.Floors;

        var again = JsonSerializer.Deserialize<List<MapFloor>>(JsonSerializer.Serialize(floors, Web), Web)!;

        Assert.Equal(floors.SelectMany(f => f.Extents).SelectMany(e => e.Bounds ?? []),
            again.SelectMany(f => f.Extents).SelectMany(e => e.Bounds ?? []));
    }
}
