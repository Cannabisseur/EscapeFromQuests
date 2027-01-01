namespace TarkovApp.App.Tests;

public sealed class WikiPolicyTests
{
    private const string Page = "https://escapefromtarkov.fandom.com/wiki/Delivery_From_the_Past";

    private static readonly string[] Outside =
    [
        "https://example.test/",
        "https://escapefromtarkov.fandom.com.example.test/wiki/X",
        "https://example.test/https://escapefromtarkov.fandom.com/",
        "https://escapefromtarkov.fandom.com@example.test/wiki/X",
        "https://someone@escapefromtarkov.fandom.com/wiki/X",
        "https://escapefromtarkov.fandom.com:8443/wiki/X",
        "https://www.fandom.com/",
        "https://auth.fandom.com/signin",
        "https://tarkov.fandom.com/wiki/X",
        "http://example.test/",
        "https://tarkov-companion.example/index.html",
        "file:///C:/Windows/win.ini",
        "data:text/html,hi",
        "mailto:someone@example.test",
        "ms-settings:privacy",
        "tel:123",
    ];

    public static TheoryData<string> Elsewhere => new(Outside);

    [Theory]
    [InlineData(Page)]
    [InlineData("https://escapefromtarkov.fandom.com/")]
    [InlineData("HTTPS://EscapeFromTarkov.Fandom.com:443/wiki/X?action=history#Guide")]
    [InlineData("https://escapefromtarkov.fandom.com/ru/wiki/X")]
    [InlineData("https://escapefromtarkov.fandom.com/cdn-cgi/challenge-platform/x")]
    public void The_wikis_own_https_pages_are_allowed(string url)
    {
        Assert.True(WikiPolicy.IsWikiPage(url));
        Assert.Equal(WikiVerdict.Allow, WikiPolicy.Decide(url, userInitiated: true, newWindow: false).Verdict);
        Assert.Equal(WikiVerdict.Allow, WikiPolicy.Decide(url, userInitiated: false, newWindow: false).Verdict);
    }

    [Fact]
    public void A_link_that_asks_for_a_new_tab_opens_in_the_same_view()
    {
        var decision = WikiPolicy.Decide(Page, userInitiated: true, newWindow: true);

        Assert.Equal(new WikiDecision(WikiVerdict.LoadHere, Page), decision);
    }

    [Fact]
    public void A_pop_up_nobody_asked_for_is_dropped()
    {
        Assert.Equal(WikiVerdict.Ignore, WikiPolicy.Decide(Page, userInitiated: false, newWindow: true).Verdict);
        Assert.Equal(WikiVerdict.Ignore, WikiPolicy.Decide("https://example.test/ad", userInitiated: false, newWindow: true).Verdict);
    }

    [Theory]
    [MemberData(nameof(Elsewhere))]
    public void Clicked_links_that_leave_the_wiki_are_refused(string url)
    {
        Assert.False(WikiPolicy.IsWikiPage(url));
        foreach (var newWindow in new[] { false, true })
        {
            Assert.Equal(new WikiDecision(WikiVerdict.Refuse), WikiPolicy.Decide(url, userInitiated: true, newWindow));
        }
    }

    [Theory]
    [MemberData(nameof(Elsewhere))]
    public void Scripts_that_try_to_leave_are_stopped_without_a_word(string url) =>
        Assert.Equal(new WikiDecision(WikiVerdict.Ignore), WikiPolicy.Decide(url, userInitiated: false, newWindow: false));

    [Theory]
    [InlineData("about:blank")]
    [InlineData(null)]
    public void Empty_pages_are_dropped(string? url) =>
        Assert.Equal(WikiVerdict.Ignore, WikiPolicy.Decide(url, userInitiated: true, newWindow: false).Verdict);

    [Fact]
    public void An_old_plain_http_link_to_the_wiki_is_loaded_over_https() =>
        Assert.Equal(
            new WikiDecision(WikiVerdict.LoadHere, "https://escapefromtarkov.fandom.com/wiki/X?a=1#Guide"),
            WikiPolicy.Decide("http://escapefromtarkov.fandom.com/wiki/X?a=1#Guide", userInitiated: true, newWindow: false));

    [Fact]
    public void Nothing_is_ever_loaded_that_is_not_a_page_of_the_wiki()
    {
        var addresses = Outside.Append(Page)
            .Append("http://escapefromtarkov.fandom.com/wiki/X").Append("http://escapefromtarkov.fandom.com:8080/")
            .Append("about:blank").Append("").Append("not a link");

        foreach (var address in addresses)
        {
            foreach (var (userInitiated, newWindow) in new[] { (false, false), (false, true), (true, false), (true, true) })
            {
                var decision = WikiPolicy.Decide(address, userInitiated, newWindow);
                Assert.True(decision.Url is null || WikiPolicy.IsWikiPage(decision.Url), $"{address} loads {decision.Url}");
                if (decision.Verdict == WikiVerdict.Allow)
                {
                    Assert.True(WikiPolicy.IsWikiPage(address), address);
                }
            }
        }
    }

    [Theory]
    [InlineData("https://escapefromtarkov.fandom.com/wiki/What%E2%80%99s_on_the_Flash_Drive%3F")]
    [InlineData("https://escapefromtarkov.fandom.com/wiki/What’s%20on%20the%20Flash%20Drive%3F#Guide")]
    [InlineData("https://escapefromtarkov.fandom.com/wiki/What’s_on_the_Flash_Drive%3F?so=search")]
    [InlineData("https://escapefromtarkov.fandom.com/wiki/What%E2%80%99s_on_the_Flash_Drive%3F/")]
    public void Addresses_written_differently_name_the_same_page(string url) =>
        Assert.Equal("What’s_on_the_Flash_Drive?", WikiPolicy.PageTitle(url));

    [Theory]
    [InlineData("https://escapefromtarkov.fandom.com/")]
    [InlineData("https://escapefromtarkov.fandom.com/wiki/")]
    [InlineData("https://escapefromtarkov.fandom.com/f/p/1")]
    [InlineData("https://example.test/wiki/Delivery")]
    [InlineData(null)]
    public void Other_addresses_name_no_page(string? url) => Assert.Null(WikiPolicy.PageTitle(url));
}
