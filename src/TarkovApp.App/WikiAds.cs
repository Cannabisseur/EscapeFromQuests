using System.Text.Json;

namespace TarkovApp.App;

/// <summary>
/// The ad blocker of the live wiki page, the setting blockWikiAds. Requests to the hosts of
/// WikiAds\hosts.txt are answered with nothing, and a style sheet (WikiAds\page.css) closes the ad
/// boxes left empty and the promoted video. Here rather than in the window code, so that it is tested.
/// </summary>
public static class WikiAds
{
    private static readonly HashSet<string> Listed = new(
        Text("hosts.txt").Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0 && line[0] != '#'),
        StringComparer.OrdinalIgnoreCase);

    /// <summary>The hosts of the list; each stands for its subdomains too.</summary>
    public static IReadOnlyCollection<string> Hosts => Listed;

    /// <summary>
    /// The patterns, as WebView2 writes them, of the requests it has to report for the list to work;
    /// no others are held up. A pattern also matches an address that only mentions a host further on,
    /// so what is reported is checked with <see cref="Covering"/>.
    /// </summary>
    public static IEnumerable<string> Filters => Listed.SelectMany(host => new[] { $"*://{host}/*", $"*://*.{host}/*" });

    /// <summary>The style sheet of the wiki's page.</summary>
    public static string StyleSheet { get; } = Text("page.css");

    /// <summary>The script that adds the style sheet to the top-level page of the wiki, and to no other.</summary>
    public static string PageScript { get; } =
        $"{Text("page.js").TrimEnd()}({JsonSerializer.Serialize(StyleSheet)}, {JsonSerializer.Serialize(WikiPolicy.Host)});";

    /// <summary>The host of the list that a request goes to, itself or a subdomain; null for any other request.</summary>
    public static string? Covering(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return null;
        }

        var host = uri.IdnHost.TrimEnd('.');
        while (true)
        {
            if (Listed.TryGetValue(host, out var listed))
            {
                return listed;
            }

            var dot = host.IndexOf('.', StringComparison.Ordinal);
            if (dot < 0)
            {
                return null;
            }

            host = host[(dot + 1)..];
        }
    }

    private static string Text(string name)
    {
        using var stream = typeof(WikiAds).Assembly.GetManifestResourceStream("WikiAds." + name)
            ?? throw new InvalidOperationException($"The app was built without WikiAds\\{name}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
