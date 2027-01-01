namespace TarkovApp.App.Tests;

/// <summary>A requirement corrections.json adds to a whole quest, which the app cannot check.</summary>
public sealed class AddedRequirementTests
{
    private const string EditionQuest = "666314b4d7f171c4c20226c3"; // corrections.json says who may have it

    [Fact]
    public async Task It_is_shown_and_keeps_the_quest_from_being_offered_until_the_player_says_so()
    {
        await using var app = new TestApp();
        FakeData.ServeMore(app.Server, new MoreQuest(EditionQuest, "Edition", [], [FakeData.Visit("ff0000000000000000000e04", "m-customs")]));
        await app.RestartAsync();

        var quest = await app.CallAsync("quests.get", new { id = EditionQuest });
        Assert.Equal("locked", quest.Text("status")); // nothing else is required of it
        var requirement = Assert.Single(quest.List("requirements"));
        Assert.Equal("other", requirement.Text("kind"));
        Assert.True(requirement.IsNull("met"));
        var guide = await app.CallAsync("guide.get", new { id = EditionQuest });
        Assert.Equal(requirement.Text("text"), Assert.Single(guide.Texts("unlock")));

        var set = await app.CallAsync("quests.override", new { id = EditionQuest, status = "available" });
        Assert.Equal("available", set.Text("status"));
    }
}
