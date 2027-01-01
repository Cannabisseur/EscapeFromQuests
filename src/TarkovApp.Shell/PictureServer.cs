using System.IO;
using Microsoft.Web.WebView2.Core;
using TarkovApp.App;

namespace TarkovApp.Shell;

/// <summary>
/// Answers the web view's requests for the player's own pictures and the screenshot previews, which the
/// service holds or makes. The host exists nowhere else, so nothing of them leaves the PC.
/// </summary>
internal static class PictureServer
{
    public static void Serve(CoreWebView2 core, Func<CompanionApp?> service, AppLog log)
    {
        core.AddWebResourceRequestedFilter($"https://{NavigationPolicy.PicturesHost}/*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += async (_, e) =>
        {
            var address = e.Request.Uri;
            if (!new Uri(address).Host.Equals(NavigationPolicy.PicturesHost, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var deferral = e.GetDeferral();
            try
            {
                var picture = service() is { } app ? await Task.Run(() => app.PictureAsync(address)) : null;
                e.Response = picture is null
                    ? core.Environment.CreateWebResourceResponse(null, 404, "Not Found", "")
                    : core.Environment.CreateWebResourceResponse(
                        new MemoryStream(picture), 200, "OK", "Content-Type: image/jpeg\nX-Content-Type-Options: nosniff");
            }
            catch (Exception error)
            {
                log.Write("picture: " + error.Message);
            }
            finally
            {
                deferral.Complete();
            }
        };
    }
}
