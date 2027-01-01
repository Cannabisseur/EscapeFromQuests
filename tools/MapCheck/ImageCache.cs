using TarkovApp.Data;

namespace MapCheck;

/// <summary>Map drawings and tiles, kept under the git-ignored local folder. Only tarkov.dev hosts.</summary>
internal sealed class ImageCache(string folder) : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(60) };

    public int Downloaded { get; private set; }

    public int Missing { get; private set; }

    public async Task<string?> GetAsync(string? url)
    {
        if (UrlPolicy.Image(url) is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            Missing++;
            return null;
        }

        // Uri has already resolved any ".." in the path; the check below is for what is left.
        var root = Path.GetFullPath(folder);
        var path = Path.GetFullPath(Path.Combine([root, uri.Host, .. uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)]));
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            Missing++;
            return null;
        }

        if (File.Exists(path))
        {
            return path;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.TryAddWithoutValidation("User-Agent", "TarkovApp-MapCheck/0.1");
            using var response = await _http.SendAsync(request);
            if (!response.IsSuccessStatusCode || response.RequestMessage?.RequestUri?.Host != uri.Host)
            {
                Missing++;
                return null;
            }

            // Written under another name first, so a cut-off download is never taken for the image.
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path + ".part", await response.Content.ReadAsByteArrayAsync());
            File.Move(path + ".part", path, overwrite: true);
            Downloaded++;
            return path;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
        {
            Missing++;
            return null;
        }
    }

    public void Dispose() => _http.Dispose();
}
