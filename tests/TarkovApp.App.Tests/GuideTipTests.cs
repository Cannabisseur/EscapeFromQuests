using System.Text.Json;
using System.Text.RegularExpressions;

namespace TarkovApp.App.Tests;

public sealed class GuideTipTests
{
    [Fact]
    public void Every_tip_is_short_marked_and_sourced_and_none_comes_from_fandom()
    {
        var tips = GuideTips.Load().Tips;

        Assert.NotEmpty(tips);
        Assert.All(tips, tip =>
        {
            Assert.Matches("^[0-9a-f]{24}$", tip.Quest);
            if (tip.Objective is not null)
            {
                Assert.Matches("^[0-9a-f]{24}$", tip.Objective);
            }

            Assert.InRange(tip.Text.Length, 10, 200);
            Assert.NotEmpty(tip.Sources);
            Assert.All(tip.Sources, source =>
            {
                var address = new Uri(source);
                Assert.Equal(Uri.UriSchemeHttps, address.Scheme);
                Assert.DoesNotMatch(new Regex(@"(^|\.)(fandom|wikia)\.(com|nocookie\.net)$"), address.Host);
            });
        });
    }

    [Fact]
    public void Every_tip_says_whether_it_was_tried_in_the_game()
    {
        // read from the file itself: a missing mark would otherwise pass for "no"
        using var stream = typeof(GuideTips).Assembly.GetManifestResourceStream("guide-tips.json")!;
        using var file = JsonDocument.Parse(stream);

        Assert.All(file.RootElement.GetProperty("tips").EnumerateArray(), tip =>
            Assert.Contains(tip.GetProperty("checked").ValueKind, new[] { JsonValueKind.True, JsonValueKind.False }));
    }

    [Fact]
    public void Tips_belong_to_a_step_or_to_the_whole_quest()
    {
        const string Vessel = "69e5583240c3e6c8ba0edbd5";

        Assert.Equal(2, GuideTips.For(Vessel, null).Count);
        Assert.Contains("pinboard", Assert.Single(GuideTips.For(Vessel, "69e5594c6dd4d9e12fa3de0d")).Text);
        Assert.Empty(GuideTips.For(Vessel, "69e5593e3f425636f1d762d9"));
        Assert.Empty(GuideTips.For(Q.Delivery, null));
    }
}
