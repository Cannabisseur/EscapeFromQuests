using System.Text.RegularExpressions;

namespace TarkovApp.App.Tests;

/// <summary>What the wiki view is kept from asking for, and what its one script and style sheet may do.</summary>
public sealed partial class WikiAdsTests
{
    [Fact]
    public void The_list_is_short_and_holds_host_names_only_once()
    {
        Assert.InRange(WikiAds.Hosts.Count, 20, 100);
        Assert.All(WikiAds.Hosts, host => Assert.Matches(HostName(), host));
        // a name already covers its subdomains, so no entry may lie under another
        Assert.All(WikiAds.Hosts, host => Assert.DoesNotContain(WikiAds.Hosts, other => host.EndsWith("." + other, StringComparison.Ordinal)));

        var written = File.ReadAllLines(ListFile()).Select(line => line.Trim()).Where(line => line.Length > 0 && line[0] != '#').ToList();
        Assert.Equal(written.Count, written.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(written.Order(StringComparer.Ordinal), WikiAds.Hosts.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("https://securepubads.g.doubleclick.net/tag/js/gpt.js", "doubleclick.net")]
    [InlineData("https://DOUBLECLICK.NET./ad", "doubleclick.net")]
    [InlineData("http://pagead2.googlesyndication.com/pagead/js/adsbygoogle.js", "googlesyndication.com")]
    [InlineData("https://abc123.safeframe.googlesyndication.com/safeframe/1/html/container.html", "googlesyndication.com")]
    [InlineData("https://c.amazon-adsystem.com/aax2/apstag.js", "amazon-adsystem.com")]
    [InlineData("https://ib.adnxs.com:443/ut/v3/prebid?x=1#y", "adnxs.com")]
    [InlineData("https://adservice.google.com/adsid/integrator.js", "adservice.google.com")]
    [InlineData("https://cdn.taboola.com/libtrc/loader.js", "taboola.com")]
    [InlineData("https://seg.ad.gt/api/v1/s/158", "ad.gt")]
    [InlineData("https://tag.wknd.ai/8714/i.js", "wknd.ai")]
    [InlineData("https://ups.analytics.yahoo.com/ups/58833/fed?v=1", "ups.analytics.yahoo.com")]
    public void A_request_to_a_listed_host_or_under_it_is_an_ad(string url, string host) =>
        Assert.Equal(host, WikiAds.Covering(url));

    [Theory]
    // the wiki, its own services, sign-in and pictures
    [InlineData("https://escapefromtarkov.fandom.com/wiki/Booze")]
    [InlineData("https://www.fandom.com/")]
    [InlineData("https://auth.fandom.com/signin")]
    [InlineData("https://services.fandom.com/user-identity/")]
    [InlineData("https://static.wikia.nocookie.net/escapefromtarkov_gamepedia/images/a/a1/Map.png")]
    [InlineData("https://vignette.wikia.nocookie.net/x.png")]
    [InlineData("https://images.wikia.com/x.png")]
    [InlineData("https://beacon.wikia-services.com/__track/special/pageload")] // the site's own counting
    [InlineData("https://static.cloudflareinsights.com/beacon.min.js")]
    // the consent banner and its provider
    [InlineData("https://cdn.cookielaw.org/scripttemplates/otSDKStub.js")]
    [InlineData("https://geolocation.onetrust.com/cookieconsentpub/v1/geo/location")]
    [InlineData("https://privacyportal.onetrust.com/request/v1/consentreceipts")]
    // sign-in elsewhere, and checks for robots
    [InlineData("https://accounts.google.com/gsi/client")]
    [InlineData("https://appleid.apple.com/auth/authorize")]
    [InlineData("https://connect.facebook.net/en_US/sdk.js")]
    [InlineData("https://www.google.com/recaptcha/api.js")]
    [InlineData("https://www.gstatic.com/recaptcha/releases/x/recaptcha__en.js")]
    [InlineData("https://www.recaptcha.net/recaptcha/api.js")]
    [InlineData("https://challenges.cloudflare.com/turnstile/v0/api.js")]
    [InlineData("https://js.hcaptcha.com/1/api.js")]
    [InlineData("https://client.px-cloud.net/x/main.min.js")]
    [InlineData("https://client.perimeterx.net/x/main.min.js")]
    [InlineData("https://geo.captcha-delivery.com/captcha/")]
    [InlineData("https://client-api.arkoselabs.com/v2/api.js")]
    // names that only look like a listed one, and addresses that only mention one
    [InlineData("https://notdoubleclick.net/")]
    [InlineData("https://doubleclick.net.example.org/")]
    [InlineData("https://google.com/")]
    [InlineData("https://www.youtube.com/embed/x")]
    [InlineData("https://escapefromtarkov.fandom.com/wiki/A?from=https://doubleclick.net/")]
    [InlineData("https://example.org/.doubleclick.net/x")]
    [InlineData("https://doubleclick.net@example.org/")]
    // not a request over the web at all
    [InlineData("data:text/plain,doubleclick.net")]
    [InlineData("about:blank")]
    [InlineData("doubleclick.net/ad.js")]
    [InlineData("")]
    [InlineData(null)]
    public void Nothing_else_is(string? url) => Assert.Null(WikiAds.Covering(url));

    [Fact]
    public void Only_requests_that_mention_a_listed_host_are_reported()
    {
        var filters = WikiAds.Filters.ToList();

        Assert.Equal(WikiAds.Hosts.Count * 2, filters.Count);
        Assert.All(WikiAds.Hosts, host =>
        {
            Assert.Contains($"*://{host}/*", filters);
            Assert.Contains($"*://*.{host}/*", filters);
        });
    }

    [Fact]
    public void The_style_sheet_only_takes_the_space_of_ad_boxes_and_the_promoted_video_away()
    {
        var css = Comment().Replace(WikiAds.StyleSheet, "").Trim();

        // one rule, under MediaWiki's body class, that does nothing but take boxes out
        var rule = Assert.Single(Rule().Matches(css).Cast<Match>());
        Assert.Equal(css, rule.Value);
        Assert.Equal("display: none !important;", rule.Groups["declarations"].Value.Trim());
        var selectors = rule.Groups["selectors"].Value.Split(',', StringSplitOptions.TrimEntries);
        Assert.All(selectors, selector =>
        {
            Assert.Matches(NameSelector(), selector); // a class or the ad element, never a tag such as img or div
            Assert.Matches("ad|leaderboard|video", selector);
            Assert.DoesNotMatch(@"onetrust|^\.ot-|cookie|consent|privacy|notification|login|signin|challenge|captcha", selector);
        });
    }

    [Fact]
    public void The_script_carries_the_style_sheet_and_the_one_host_it_is_for()
    {
        var script = WikiAds.PageScript;

        Assert.Contains("window !== window.top", script, StringComparison.Ordinal);
        Assert.Contains("location.protocol !== 'https:'", script, StringComparison.Ordinal);
        Assert.Contains("location.hostname !== host", script, StringComparison.Ordinal);
        Assert.Contains("document.body.classList.contains('mediawiki')", script, StringComparison.Ordinal);
        Assert.Contains($", \"{WikiPolicy.Host}\");", script, StringComparison.Ordinal);
        Assert.Contains("display: none !important;", script, StringComparison.Ordinal);
        // no way out of the page
        Assert.DoesNotMatch("chrome|postMessage|fetch|XMLHttpRequest|sendBeacon|WebSocket", script);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_view_learns_of_the_setting_before_its_first_page_and_when_it_changes(bool on)
    {
        var pane = new Pane { BlockAds = on };

        pane.Show(Pane.A);
        Assert.Equal(on, pane.Surface.HidesAdsAtStart);

        pane.BlockAds = !on;
        pane.Controller.AdSettingChanged();
        Assert.Equal(!on, pane.Surface.HidesAds);
    }

    [Fact]
    public void Ad_requests_are_answered_only_while_the_setting_is_on_and_each_host_is_named_once()
    {
        var pane = new Pane();
        const string ad = "https://securepubads.g.doubleclick.net/tag/js/gpt.js";

        Assert.True(pane.Controller.BlocksRequest(ad));
        Assert.True(pane.Controller.BlocksRequest("https://ad.doubleclick.net/other"));
        Assert.False(pane.Controller.BlocksRequest(Pane.A));
        Assert.Equal(["wiki view: stopping requests to doubleclick.net"], pane.Log);

        pane.BlockAds = false;
        Assert.False(pane.Controller.BlocksRequest(ad));
    }

    [Fact]
    public async Task The_setting_is_on_at_first_lasts_and_reaches_the_view()
    {
        await using var app = await TestApp.StartAsync();
        const string ad = "https://c.amazon-adsystem.com/aax2/apstag.js";
        Assert.True((await app.CallAsync("app.state")).Flag("blockWikiAds"));
        var wiki = app.App.CreateWiki(new FakeSurface());
        var told = 0;
        app.App.BlockWikiAdsSet += () => told++;
        Assert.True(wiki.BlocksRequest(ad));

        var state = await app.CallAsync("settings.set", new { key = "blockWikiAds", value = false });

        Assert.False(state.Flag("blockWikiAds"));
        Assert.Equal(1, told);
        Assert.False(wiki.BlocksRequest(ad)); // at once, without making the view again
        await app.CallAsync("settings.set", new { key = "readLogs", value = true });
        Assert.Equal(1, told);
        Assert.Equal("A switch is true or false.", await app.ErrorAsync("settings.set", new { key = "blockWikiAds", value = "no" }));

        await app.RestartAsync();
        Assert.False((await app.CallAsync("app.state")).Flag("blockWikiAds"));
    }

    private static string ListFile()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "EscapeFromQuests.slnx")))
        {
            folder = folder.Parent;
        }

        return Path.Combine(folder!.FullName, "src", "TarkovApp.App", "WikiAds", "hosts.txt");
    }

    [GeneratedRegex(@"^([a-z0-9]([a-z0-9\-]*[a-z0-9])?\.)+[a-z]{2,}$")]
    private static partial Regex HostName();

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comment();

    [GeneratedRegex(@"body\.mediawiki :is\((?<selectors>[^()]*)\)\s*\{(?<declarations>[^{}]*)\}")]
    private static partial Regex Rule();

    [GeneratedRegex(@"^(fandom-ad|\.[a-z0-9_\-]+)$")]
    private static partial Regex NameSelector();
}
