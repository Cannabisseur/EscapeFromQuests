namespace TarkovApp.App;

/// <summary>What the wiki view does with an address it was asked to go to.</summary>
public enum WikiVerdict
{
    /// <summary>Let it go there.</summary>
    Allow,

    /// <summary>Stop this and load <see cref="WikiDecision.Url"/> in the wiki view instead.</summary>
    LoadHere,

    /// <summary>Stop it and say nothing: the player did not ask for anything.</summary>
    Ignore,

    /// <summary>Stop it and tell the player that it leads away from the wiki.</summary>
    Refuse,
}

public readonly record struct WikiDecision(WikiVerdict Verdict, string? Url = null);

/// <summary>
/// Which addresses the wiki view may show: the Escape from Tarkov wiki and nothing else. There is
/// deliberately no verdict that hands an address to the normal browser.
/// </summary>
public static class WikiPolicy
{
    public const string Host = "escapefromtarkov.fandom.com";

    /// <summary>The address of the page named after a quest, for one the data gives no address for.</summary>
    public static string PageOf(string name) => $"https://{Host}/wiki/{Uri.EscapeDataString(name.Replace(' ', '_'))}";

    /// <summary>True for https pages of the wiki itself.</summary>
    public static bool IsWikiPage(string? url) => OnWiki(url, Uri.UriSchemeHttps) is not null;

    /// <summary>
    /// What to do with a navigation of the view, or with a request for a new window or tab
    /// (<paramref name="newWindow"/>). A pop-up nobody asked for is always dropped.
    /// </summary>
    public static WikiDecision Decide(string? url, bool userInitiated, bool newWindow)
    {
        if (newWindow && !userInitiated)
        {
            return new WikiDecision(WikiVerdict.Ignore);
        }

        if (IsWikiPage(url))
        {
            return newWindow ? new WikiDecision(WikiVerdict.LoadHere, url) : new WikiDecision(WikiVerdict.Allow);
        }

        if (!userInitiated || url is null || url.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
        {
            return new WikiDecision(WikiVerdict.Ignore);
        }

        // an old plain http link to the wiki is still the wiki
        return OnWiki(url, Uri.UriSchemeHttp) is { } plain
            ? new WikiDecision(WikiVerdict.LoadHere, "https://" + Host + plain.PathAndQuery + plain.Fragment)
            : new WikiDecision(WikiVerdict.Refuse);
    }

    /// <summary>
    /// The title of the wiki page an address shows, for comparing addresses that are written
    /// differently; null for anything but a page of the wiki.
    /// </summary>
    public static string? PageTitle(string? url)
    {
        const string pages = "/wiki/";
        if (OnWiki(url, Uri.UriSchemeHttps) is not { } uri || !uri.AbsolutePath.StartsWith(pages, StringComparison.Ordinal))
        {
            return null;
        }

        var title = Uri.UnescapeDataString(uri.AbsolutePath[pages.Length..]).Replace(' ', '_').Trim('/');
        return title.Length == 0 ? null : title;
    }

    private static Uri? OnWiki(string? url, string scheme) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == scheme
        && uri.IsDefaultPort
        && uri.UserInfo.Length == 0
        && string.Equals(uri.IdnHost, Host, StringComparison.OrdinalIgnoreCase)
            ? uri
            : null;
}
