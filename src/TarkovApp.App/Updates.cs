namespace TarkovApp.App;

/// <summary>A version that can be installed. The notes come from the internet: untrusted text.</summary>
public sealed record AvailableUpdate(string Version, string? Notes, object? Package = null);

/// <summary>The updates of an installed package; in the app's window, Velopack's.</summary>
public interface IPackageUpdater
{
    /// <summary>A newer version downloaded earlier and not installed yet.</summary>
    AvailableUpdate? Downloaded { get; }

    /// <summary>The newest version, when it is newer than this one.</summary>
    Task<AvailableUpdate?> FindAsync(CancellationToken cancellationToken);

    /// <summary>Downloads a found version and checks it against the source's checksums.</summary>
    Task DownloadAsync(AvailableUpdate update, Action<int> percent, CancellationToken cancellationToken);

    /// <summary>
    /// The player said yes: install a downloaded version once the app has closed, and start it again.
    /// </summary>
    void InstallAfterExit(AvailableUpdate update);
}

/// <summary>The contract's UpdateState.</summary>
public sealed record UpdateState(
    string Version,
    string State,
    string? NewVersion,
    string? Notes,
    int? Progress,
    DateTimeOffset? CheckedAt,
    string? Message);

public enum UpdateSourceKind
{
    None,
    GitHub,
    Web,
    Folder,
}

/// <summary>Where updates come from: the one setting, in the Shell's update-source.txt.</summary>
public sealed record UpdateSource(UpdateSourceKind Kind, string Address)
{
    public static UpdateSource None { get; } = new(UpdateSourceKind.None, "");

    /// <summary>
    /// The first line that is neither empty nor a comment: a GitHub repository or another https
    /// address, or the full path of a folder. Anything else, and an address with a login or a query
    /// in it, counts as none.
    /// </summary>
    public static UpdateSource Read(string text)
    {
        var line = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && !l.StartsWith('#')) ?? "";
        if (Uri.TryCreate(line, UriKind.Absolute, out var address) && address.Scheme == Uri.UriSchemeHttps)
        {
            if (address.UserInfo.Length > 0 || address.Query.Length > 0)
            {
                return None;
            }

            return new(address.IdnHost == "github.com" ? UpdateSourceKind.GitHub : UpdateSourceKind.Web, line);
        }

        return Path.IsPathFullyQualified(line) ? new(UpdateSourceKind.Folder, line) : None;
    }
}
