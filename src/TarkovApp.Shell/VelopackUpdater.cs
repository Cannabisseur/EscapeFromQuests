using System.IO;
using TarkovApp.App;
using Velopack;
using Velopack.Sources;

namespace TarkovApp.Shell;

/// <summary>The app's updates through Velopack, for an installed or portable package.</summary>
internal sealed class VelopackUpdater : IPackageUpdater
{
    private readonly UpdateManager _manager;
    private readonly string[] _restartArgs;
    private readonly string? _folder;
    private VelopackAsset? _agreed;

    private VelopackUpdater(UpdateManager manager, string[] restartArgs, string? folder)
    {
        _manager = manager;
        _restartArgs = restartArgs;
        _folder = folder;
    }

    /// <summary>
    /// Null when this copy has nothing to update: no update address (update-source.txt), or not a
    /// package. After an update the app starts again with the same arguments.
    /// </summary>
    public static VelopackUpdater? Create(IEnumerable<string> args)
    {
        var source = UpdateSource.Read(Setting());
        if (source.Kind == UpdateSourceKind.None)
        {
            return null;
        }

        var manager = new UpdateManager(SourceOf(source));
        return manager.IsInstalled
            ? new VelopackUpdater(
                manager,
                [.. args.Where(a => !a.StartsWith("--veloapp", StringComparison.Ordinal))],
                source.Kind == UpdateSourceKind.Folder ? source.Address : null)
            : null;
    }

    public AvailableUpdate? Downloaded =>
        _manager.UpdatePendingRestart is { } asset ? new(asset.Version.ToString(), asset.NotesMarkdown, asset) : null;

    public async Task<AvailableUpdate?> FindAsync(CancellationToken cancellationToken)
    {
        if (_folder is not null && !Directory.Exists(_folder))
        {
            throw new DirectoryNotFoundException(_folder); // Velopack would call this "nothing newer"
        }

        return await _manager.CheckForUpdatesAsync().WaitAsync(cancellationToken).ConfigureAwait(false) is { } found
            ? new(found.TargetFullRelease.Version.ToString(), found.TargetFullRelease.NotesMarkdown, found)
            : null;
    }

    // Velopack checks what it downloaded against the feed's checksums, and builds a full package out
    // of deltas where it can.
    public Task DownloadAsync(AvailableUpdate update, Action<int> percent, CancellationToken cancellationToken) =>
        _manager.DownloadUpdatesAsync((UpdateInfo)update.Package!, percent, cancellationToken);

    // Only notes it. Velopack's updater does not get to wait for the program that started it (it is
    // refused access), and ends whatever still runs from the package: so it is started when everything
    // here has been saved and closed.
    public void InstallAfterExit(AvailableUpdate update) =>
        _agreed = update.Package is UpdateInfo found ? found.TargetFullRelease : (VelopackAsset)update.Package!;

    /// <summary>The last thing before this process ends: installs what the player agreed to, if anything.</summary>
    public void StartAgreedInstall()
    {
        if (_agreed is { } agreed)
        {
            _manager.WaitExitThenApplyUpdates(agreed, silent: false, restart: true, _restartArgs);
        }
    }

    private static string Setting()
    {
#if TEST_BUILD
        // the update test points one package at different sources
        if (Environment.GetEnvironmentVariable("EFQ_UPDATE_SOURCE") is { Length: > 0 } test)
        {
            return test;
        }
#endif
        using var reader = new StreamReader(typeof(VelopackUpdater).Assembly.GetManifestResourceStream("update-source.txt")!);
        return reader.ReadToEnd();
    }

    private static IUpdateSource SourceOf(UpdateSource source) => source.Kind switch
    {
        UpdateSourceKind.GitHub => new GithubSource(source.Address, null, prerelease: false), // public: no token
        UpdateSourceKind.Web => new SimpleWebSource(source.Address),
        _ => new SimpleFileSource(new DirectoryInfo(source.Address)),
    };
}
