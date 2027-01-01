namespace TarkovApp.App.Tests;

public sealed class NavigationPolicyTests
{
    [Theory]
    [InlineData("https://tarkov-companion.example/index.html")]
    [InlineData("https://tarkov-companion.example/index.html#/maps/customs?quest=1")]
    [InlineData("HTTPS://Tarkov-Companion.Example/js/app.js")]
    public void The_apps_own_pages_may_be_shown(string url) => Assert.True(NavigationPolicy.IsAppPage(url));

    [Theory]
    [InlineData("http://tarkov-companion.example/index.html")]
    [InlineData("https://tarkov-companion.example.evil.test/index.html")]
    [InlineData("https://evil.test/https://tarkov-companion.example/")]
    [InlineData("https://someone@tarkov-companion.example/index.html")]
    [InlineData("https://tarkov-companion.example:8443/index.html")]
    [InlineData("about:blank")]
    [InlineData("data:text/html,hi")]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("")]
    [InlineData(null)]
    public void Nothing_else_may_be_shown(string? url) => Assert.False(NavigationPolicy.IsAppPage(url));

    [Fact]
    public void Https_links_open_in_the_browser()
    {
        var link = NavigationPolicy.ExternalLink("https://creativecommons.org/licenses/by-nc-sa/4.0/");

        Assert.Equal("creativecommons.org", link!.Host);
    }

    [Theory]
    [InlineData("https://escapefromtarkov.fandom.com/wiki/Delivery")]
    [InlineData("https://ESCAPEFROMTARKOV.FANDOM.COM/wiki/Delivery")]
    [InlineData("https://escapefromtarkov.fandom.com./wiki/Delivery")]
    [InlineData("https://www.fandom.com/terms-of-use")]
    [InlineData("https://fandom.com/")]
    [InlineData("https://auth.fandom.com:443/signin")]
    public void Fandom_addresses_never_reach_the_browser(string url) => Assert.Null(NavigationPolicy.ExternalLink(url));

    [Theory]
    [InlineData("https://notfandom.com/")]
    [InlineData("https://fandom.com.example.test/")]
    public void Look_alike_hosts_are_ordinary_links(string url) => Assert.NotNull(NavigationPolicy.ExternalLink(url));

    [Theory]
    [InlineData("http://escapefromtarkov.fandom.com/wiki/Delivery")]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("ms-settings:privacy")]
    [InlineData("mailto:someone@example.test")]
    [InlineData("javascript:alert(1)")]
    [InlineData(@"\\server\share\tool.exe")]
    [InlineData("https://user:password@example.test/")]
    [InlineData("https://tarkov-companion.example/index.html")]
    [InlineData("not a link")]
    [InlineData(null)]
    public void Other_links_are_not_opened(string? url) => Assert.Null(NavigationPolicy.ExternalLink(url));

    [Fact]
    public void The_start_page_can_name_a_screen_but_nothing_else()
    {
        Assert.Equal("https://tarkov-companion.example/index.html", NavigationPolicy.StartPage());
        Assert.Equal("https://tarkov-companion.example/index.html#/maps/customs", NavigationPolicy.StartPage("maps/customs"));
        Assert.Equal("https://tarkov-companion.example/index.html#/settings", NavigationPolicy.StartPage("settings"));
        Assert.Equal("https://tarkov-companion.example/index.html", NavigationPolicy.StartPage("../secrets"));
        Assert.Equal("https://tarkov-companion.example/index.html", NavigationPolicy.StartPage("maps/x\" onload=\""));
    }
}
