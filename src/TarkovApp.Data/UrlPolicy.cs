namespace TarkovApp.Data;

/// <summary>
/// Which addresses from downloaded data the app may use. Image, tile and wiki links are part of the
/// data, so they are only passed on when they point at the expected hosts over HTTPS.
/// </summary>
public static class UrlPolicy
{
    private static readonly string[] ImageHosts = ["assets.tarkov.dev", "maps.tarkov.dev"];
    private static readonly string[] WikiHosts = ["escapefromtarkov.fandom.com"];

    /// <summary>The address when it is an image or tile on a tarkov.dev host, otherwise null.</summary>
    public static string? Image(string? url) => Allowed(url, ImageHosts) ? url : null;

    /// <summary>The address when it is a page of the Escape from Tarkov wiki, otherwise null.</summary>
    public static string? Wiki(string? url) => Allowed(url, WikiHosts) ? url : null;

    private static bool Allowed(string? url, string[] hosts) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.IsDefaultPort
        && uri.UserInfo.Length == 0
        && hosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase);
}
