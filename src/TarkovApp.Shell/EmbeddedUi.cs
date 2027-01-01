using System.IO;
using System.Reflection;
using Microsoft.Web.WebView2.Core;

namespace TarkovApp.Shell;

/// <summary>
/// The interface as a release carries it: inside the program, so that the program's folder holds no
/// loose files. A development build has none and reads the folder.
/// </summary>
internal static class EmbeddedUi
{
    private static readonly Assembly Own = typeof(EmbeddedUi).Assembly;

    // resource names are "ui\" and the file's path below wwwroot
    private static readonly Dictionary<string, string> Files = Own.GetManifestResourceNames()
        .Where(name => name.StartsWith(@"ui\", StringComparison.Ordinal))
        .ToDictionary(name => name[3..].Replace('\\', '/'), StringComparer.OrdinalIgnoreCase);

    public static bool Included => Files.ContainsKey("index.html");

    /// <summary>Answers the web view's requests for the app's own host out of the program.</summary>
    public static void Serve(CoreWebView2 core, string host)
    {
        core.AddWebResourceRequestedFilter($"https://{host}/*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) =>
        {
            var asked = new Uri(e.Request.Uri);
            if (!asked.Host.Equals(host, StringComparison.OrdinalIgnoreCase))
            {
                return; // another host's handler answers
            }

            var path = Uri.UnescapeDataString(asked.AbsolutePath).TrimStart('/');
            e.Response = Files.TryGetValue(path, out var name)
                ? core.Environment.CreateWebResourceResponse(Own.GetManifestResourceStream(name), 200, "OK", Headers(path))
                : core.Environment.CreateWebResourceResponse(null, 404, "Not Found", "");
        };
    }

    private static string Headers(string path) =>
        $"Content-Type: {TypeOf(path)}\nCache-Control: no-store\nX-Content-Type-Options: nosniff";

    private static string TypeOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".html" => "text/html; charset=utf-8",
        ".js" => "text/javascript; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".txt" => "text/plain; charset=utf-8",
        ".json" => "application/json",
        ".svg" => "image/svg+xml",
        ".png" => "image/png",
        ".ttf" => "font/ttf",
        _ => "application/octet-stream",
    };
}
