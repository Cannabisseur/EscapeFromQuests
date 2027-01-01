using System.Text.RegularExpressions;

namespace TarkovApp.App;

/// <summary>
/// Which addresses the app's web view may show and which may be handed to the normal browser.
/// Here rather than in the window code, so that it is tested.
/// </summary>
public static partial class NavigationPolicy
{
    /// <summary>
    /// The virtual host the interface is served from. ".example" never resolves, so no name lookup
    /// delays the first page.
    /// </summary>
    public const string Host = "tarkov-companion.example";

    /// <summary>Where the interface's pictures of the player's own come from; never a page.</summary>
    public const string PicturesHost = "pictures.tarkov-companion.example";

    /// <summary>The interface's address, optionally on one of its screens, such as "maps/customs".</summary>
    public static string StartPage(string? screen = null)
    {
        var page = $"https://{Host}/index.html";
        return screen is not null && ScreenName().IsMatch(screen) ? $"{page}#/{screen}" : page;
    }

    /// <summary>True for the app's own pages: https, exactly the virtual host, nothing else.</summary>
    public static bool IsAppPage(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.IsDefaultPort
        && uri.UserInfo.Length == 0
        && string.Equals(uri.IdnHost, Host, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The link to open in the normal browser: an https address that is not the app's own, or null.
    /// Never one of fandom.com: the wiki is read inside the app only.
    /// </summary>
    public static Uri? ExternalLink(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.UserInfo.Length == 0
        && uri.Host.Length > 0
        && !IsAppPage(url)
        && !IsFandom(uri.IdnHost.TrimEnd('.'))
            ? uri
            : null;

    private static bool IsFandom(string host) =>
        host.Equals("fandom.com", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith(".fandom.com", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"^[a-z]{1,16}(/[A-Za-z0-9\-]{1,64})?$", RegexOptions.CultureInvariant)]
    private static partial Regex ScreenName();
}
