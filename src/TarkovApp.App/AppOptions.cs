using TarkovApp.Core;
using TarkovApp.Data;
using TarkovApp.TaskScreens;

namespace TarkovApp.App;

/// <summary>What the About part of Settings says (Directory.Build.props, through the window).</summary>
public sealed record AboutInfo(string Name, string Description, string Disclaimer, string Version);

/// <summary>Where the service finds things. Everything except <see cref="DataFolder"/> has a working default.</summary>
public sealed record AppOptions
{
    /// <summary>The app's own folder: database and downloaded data.</summary>
    public required string DataFolder { get; init; }

    public AboutInfo About { get; init; } = new("", "", "", "0.0.0-dev");

    /// <summary>Updates of the installed package; null when there is nothing to update ("off").</summary>
    public IPackageUpdater? Updater { get; init; }

    /// <summary>Closes the app, so that a started install can go on.</summary>
    public Action? Quit { get; init; }

    /// <summary>How long after the start the first look for an update comes.</summary>
    public TimeSpan UpdateFirstCheck { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>The time between two looks; after one that failed, an eighth of it.</summary>
    public TimeSpan UpdateCheckInterval { get; init; } = TimeSpan.FromHours(4);

    /// <summary>How soon a look that had to wait (a raid, or switched off) is considered again.</summary>
    public TimeSpan UpdatePollInterval { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>Looks for the game, when no folder was set by hand. Called in the background.</summary>
    public Func<string?> FindGameFolder { get; init; } = () => null;

    /// <summary>Where the game writes screenshots, when no folder was set by hand.</summary>
    public string? DefaultScreenshotFolder { get; init; } = GameScreenshots();

    /// <summary>Zone of the game's log times.</summary>
    public TimeZoneInfo TimeZone { get; init; } = TimeZoneInfo.Local;

    public TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>For the data downloads; the data library makes its own when this is null.</summary>
    public HttpClient? Http { get; init; }

    public TarkovDataOptions? DataOptions { get; init; }

    public TimeSpan LogPollInterval { get; init; } = TimeSpan.FromSeconds(3);

    public TimeSpan ScreenshotPollInterval { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>How long a request waits for data. Below the 30 seconds after which the interface gives up.</summary>
    public TimeSpan DataWaitTimeout { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>How often a download is tried again while there is no data at all.</summary>
    public TimeSpan DataRetryInterval { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Reads a Tasks screenshot. The file is only read.</summary>
    public Func<string, IReadOnlyList<KnownQuest>, CancellationToken, Task<TaskScreenResult>> ReadTaskScreen { get; init; } =
        TaskScreenReader.ReadAsync;

    /// <summary>The waits before further tries at a screenshot the game may still be writing.</summary>
    public IReadOnlyList<TimeSpan> TaskScreenRetries { get; init; } =
        [TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)];

    /// <summary>Log events to work with; for checking the state of a past moment. Null takes all.</summary>
    public Func<GameEvent, bool>? EventFilter { get; init; }

    /// <summary>
    /// Shows the system's folder dialog (start folder, title) and gives the chosen path, or null when it
    /// was closed. Null when there is no window to show one.
    /// </summary>
    public Func<string?, string, CancellationToken, Task<string?>>? PickFolder { get; init; }

    /// <summary>
    /// Shows the system's file dialog for a picture, starting in the given folder, and gives the chosen path,
    /// or null when it was closed. Null when there is no window to show one.
    /// </summary>
    public Func<string?, CancellationToken, Task<string?>>? PickPicture { get; init; }

    /// <summary>
    /// Shows the system's file dialog for a tarkov.dev profile file, starting in Downloads, and gives the chosen
    /// path, or null when it was closed. Null when there is no window to show one.
    /// </summary>
    public Func<CancellationToken, Task<string?>>? PickProfileFile { get; init; }

    /// <summary>
    /// Opens an https address in the player's normal browser; false when that failed. The address may hold the
    /// account number, so it must not be logged.
    /// </summary>
    public Func<Uri, bool>? OpenLink { get; init; }

    /// <summary>Receives errors, for a log file. Never given log lines or anything about other players.</summary>
    public Action<string>? Log { get; init; }

    private static string? GameScreenshots()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return documents.Length == 0 ? null : Path.Combine(documents, "Escape from Tarkov", "Screenshots");
    }
}
