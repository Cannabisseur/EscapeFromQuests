using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using TarkovApp.App;
using Velopack;
using Velopack.Locators;

namespace TarkovApp.Shell;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // First of all: the installer and the updater start the program to tell it what they are doing,
        // and it ends here then. A downloaded update is never applied by itself at a start: only the
        // player's yes applies one. Any other copy leaves Velopack alone, which would write to the
        // user profile.
        var packaged = InstallLayout.IsPackaged(AppContext.BaseDirectory);
        if (packaged || args.Any(a => a.StartsWith("--veloapp-", StringComparison.Ordinal)))
        {
            VelopackApp.Build()
                .SetArgs(args)
                .SetAutoApplyOnStartup(false)
                // Setup run over an installed app throws the old folder away, data and all
                .OnAfterInstallFastCallback(_ => InstallLayout.RescueData(AppContext.BaseDirectory))
                .Run();
        }

        using var instance = new SingleInstance(InstanceNames(packaged));
        if (!instance.First)
        {
            instance.ShowFirst();
            return 0;
        }

        var options = ShellOptions.Parse(args, AppContext.BaseDirectory);
        AppLog log;
        try
        {
            // temporary files of this process and the web view stay with the app's data
            var temp = Path.Combine(options.DataFolder, "temp");
            Directory.CreateDirectory(temp);
            Environment.SetEnvironmentVariable("TEMP", temp);
            Environment.SetEnvironmentVariable("TMP", temp);
            // the web view's processes start in this folder and may outlive the window: they must not
            // hold the program's folder while an update replaces it
            Environment.CurrentDirectory = options.DataFolder;
            log = new AppLog(Path.Combine(options.DataFolder, "app.log"));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(
                $"The app cannot write to its data folder:\n{options.DataFolder}\n\n{error.Message}\n\n"
                + "Move the app to a folder you can write to, or start it with --data <folder>.",
                AppInfo.Name,
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return 1;
        }

#if !DEBUG
        // these would let another program's setting change what the web view does
        foreach (var name in new[]
        {
#if !TEST_BUILD
            "WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", // where the update test asks for remote debugging
#endif
            "WEBVIEW2_BROWSER_EXECUTABLE_FOLDER", "WEBVIEW2_USER_DATA_FOLDER", "WEBVIEW2_RELEASE_CHANNEL_PREFERENCE",
        })
        {
            Environment.SetEnvironmentVariable(name, null);
        }
#endif

        log.Write("start");
        // the window itself only draws a background and short messages (the web view draws on its
        // own), so it needs no graphics device next to the game
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        AppDomain.CurrentDomain.UnhandledException += (_, e) => log.Write("unhandled: " + e.ExceptionObject);
        var application = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        var window = new MainWindow(options, log);
        application.DispatcherUnhandledException += (_, e) =>
        {
            log.Write("unhandled: " + e.Exception);
            window.ShowProblem("Something went wrong", "Close the app and start it again. Details are in app.log.");
            e.Handled = true;
        };
        instance.OnShow(() => window.Dispatcher.BeginInvoke(window.BringToFront));
        application.Run(window);
        window.CloseService();
        log.Write("closed");
        return 0;
    }

    // One window at a time, also with a copy that still has the old name. A package with another id
    // than the released one (the update test) keeps to itself.
    private static string[] InstanceNames(bool packaged)
    {
        var installed = packaged && VelopackLocator.Current.CurrentlyInstalledVersion is not null ? VelopackLocator.Current.AppId : null;
        string[] names = installed is null || installed == AppInfo.PackId
            ? [AppInfo.PackId, AppInfo.FormerId]
            : [installed];
        // a build being tried out must not hand over to the installed app, nor keep it from starting
#if DEBUG
        const string suffix = ".Debug";
#elif TEST_BUILD
        const string suffix = ".Test";
#else
        const string suffix = "";
#endif
        return [.. names.Select(name => @"Local\" + name + suffix)];
    }
}
