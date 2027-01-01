using System.Text.Json;
using TarkovApp.Core.Tests;

namespace TarkovApp.App.Tests;

public sealed class UpdateTests
{
    /// <summary>Stands in for Velopack: what the source holds, and what was asked of it.</summary>
    private sealed class FakeUpdater : IPackageUpdater
    {
        public AvailableUpdate? Downloaded { get; set; }

        public AvailableUpdate? Newest { get; set; } = new("0.1.1", "Fixes");

        public Exception? FindError { get; set; }

        public Exception? DownloadError { get; set; }

        /// <summary>Holds a download until it is released or cancelled.</summary>
        public TaskCompletionSource? Hold { get; set; }

        public int Finds;

        public int Downloads;

        public List<string> Installed { get; } = [];

        public int Quits;

        public async Task<AvailableUpdate?> FindAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Finds);
            await Task.Yield();
            return FindError is null ? Newest : throw FindError;
        }

        public async Task DownloadAsync(AvailableUpdate update, Action<int> percent, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Downloads);
            percent(40);
            if (Hold is not null)
            {
                await Hold.Task.WaitAsync(cancellationToken);
            }

            if (DownloadError is not null)
            {
                throw DownloadError;
            }
        }

        public void InstallAfterExit(AvailableUpdate update) => Installed.Add(update.Version);

        public AppOptions On(AppOptions options) => options with
        {
            Updater = this,
            Quit = () => Quits++,
            About = new AboutInfo("App", "", "", "0.1.0"),
            UpdateFirstCheck = TimeSpan.FromHours(1),
        };
    }

    private static Task<JsonElement> ReachesAsync(TestApp app, string state) =>
        app.EventAsync("update.changed", update => update.Text("state") == state);

    [Fact]
    public async Task A_copy_that_cannot_update_says_off()
    {
        await using var app = await TestApp.StartAsync();

        var update = await app.CallAsync("update.check");

        Assert.Equal(("off", "0.0.0-dev"), (update.Text("state"), update.Text("version")));
        Assert.Equal("off", (await app.CallAsync("update.state")).Text("state"));
        Assert.Equal("There is no update ready to install.", await app.ErrorAsync("update.install"));
    }

    [Fact]
    public async Task A_newer_version_is_downloaded_and_installed_only_when_asked()
    {
        var updater = new FakeUpdater { Newest = new("0.1.1", "## New\r\n- <b>maps</b>\u0007\u202E") };
        await using var app = await TestApp.StartAsync(configure: updater.On);
        Assert.Equal("idle", (await app.CallAsync("update.state")).Text("state"));

        await app.CallAsync("update.check");
        var ready = await ReachesAsync(app, "ready");

        Assert.Equal(("0.1.1", "0.1.0", "## New\n- <b>maps</b>"), (ready.Text("newVersion"), ready.Text("version"), ready.Text("notes")));
        Assert.Contains(app.Events("update.changed"), u => u.Text("state") == "downloading" && u.Number("progress") == 40);
        Assert.Empty(updater.Installed);

        await app.CallAsync("update.install");
        await app.CallAsync("update.install"); // the app is closing already

        Assert.Equal(["0.1.1"], updater.Installed);
        Assert.Equal(1, updater.Quits);
    }

    [Fact]
    public async Task Nothing_is_downloaded_or_installed_during_a_raid()
    {
        var updater = new FakeUpdater { Hold = new TaskCompletionSource() };
        var session = (FakeSession?)null;
        await using var app = await TestApp.StartAsync(game => session = Scenario.Menu(game), updater.On);
        await app.CallAsync("update.check");
        await ReachesAsync(app, "downloading");

        // a raid begins while the download runs: it is stopped
        session!.Enter("12:05:00", "12:06:00", "bigmap", "SHORT1");
        await app.App.SyncAsync();
        var stopped = await ReachesAsync(app, "idle");
        Assert.Equal("Downloading waits until the raid is over.", stopped.Text("message"));

        var asked = await app.CallAsync("update.check");
        Assert.Equal("Updates wait until the raid is over.", asked.Text("message"));
        Assert.Equal((1, 1), (updater.Finds, updater.Downloads));

        session.MatchOver("12:20:00", "bigmap", "SHORT1");
        await app.App.SyncAsync();
        updater.Hold = null;
        await app.CallAsync("update.check");
        await ReachesAsync(app, "ready");

        // and a downloaded one waits for the raid to end
        session.Enter("12:24:00", "12:25:00", "bigmap", "SHORT2");
        Assert.Equal("You are in a raid. Install the update after it.", await app.ErrorAsync("update.install"));
        Assert.Empty(updater.Installed);
        Assert.Equal(0, updater.Quits);
    }

    [Fact]
    public async Task A_failed_download_changes_nothing_and_the_next_one_works()
    {
        var updater = new FakeUpdater { DownloadError = new InvalidDataException("checksum") };
        await using var app = await TestApp.StartAsync(configure: updater.On);

        await app.CallAsync("update.check");
        var failed = await ReachesAsync(app, "failed");

        Assert.Contains("installed version stays", failed.Text("message"), StringComparison.Ordinal);
        Assert.True(failed.IsNull("newVersion"));
        Assert.Equal("There is no update ready to install.", await app.ErrorAsync("update.install"));

        updater.DownloadError = null;
        updater.FindError = new HttpRequestException("no route");
        app.ClearEvents();
        await app.CallAsync("update.check");
        failed = await ReachesAsync(app, "failed");
        Assert.Equal("Could not look for updates: the update source did not answer.", failed.Text("message"));

        updater.FindError = null;
        await app.CallAsync("update.check");
        await ReachesAsync(app, "ready");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task It_looks_by_itself_unless_that_is_switched_off(bool automatic)
    {
        var updater = new FakeUpdater();
        await using var app = await TestApp.StartAsync(configure: o => updater.On(o) with
        {
            UpdateFirstCheck = TimeSpan.FromSeconds(1),
            UpdatePollInterval = TimeSpan.FromMilliseconds(50),
        });
        var state = await app.CallAsync("settings.set", new { key = "autoUpdate", value = automatic });
        Assert.Equal(automatic, state.Flag("autoUpdate"));

        if (automatic)
        {
            await ReachesAsync(app, "ready");
        }
        else
        {
            await app.RestartAsync(); // the first look of this start may have come before the switch
            var before = updater.Finds;
            await Task.Delay(1500);
            Assert.Equal(before, updater.Finds);
        }
    }

    [Fact]
    public async Task A_version_downloaded_earlier_is_ready_at_once()
    {
        var updater = new FakeUpdater { Downloaded = new("0.1.1", null) };
        await using var app = await TestApp.StartAsync(configure: updater.On);

        var update = await app.CallAsync("update.state");

        Assert.Equal(("ready", "0.1.1", 0), (update.Text("state"), update.Text("newVersion"), updater.Finds));
    }

    [Theory]
    [InlineData("", UpdateSourceKind.None)]
    [InlineData("# https://github.com/someone/app\n\n", UpdateSourceKind.None)]
    [InlineData("# comment\r\nhttps://github.com/someone/app\r\n", UpdateSourceKind.GitHub)]
    [InlineData("https://example.org/releases", UpdateSourceKind.Web)]
    [InlineData(@"D:\feed", UpdateSourceKind.Folder)]
    [InlineData("http://example.org/releases", UpdateSourceKind.None)]
    [InlineData("https://someone:token@github.com/someone/app", UpdateSourceKind.None)]
    [InlineData("releases", UpdateSourceKind.None)]
    public void The_update_address_is_read_from_one_setting(string text, UpdateSourceKind kind) =>
        Assert.Equal(kind, UpdateSource.Read(text).Kind);
}
