using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;
using TarkovApp.App;

namespace TarkovApp.Shell;

/// <summary>
/// The one window: the interface in a WebView2, served from a virtual host, and the messages between
/// it and the service. Until the interface is up, and whenever it cannot be, a plain message says why.
/// </summary>
internal sealed class MainWindow : Window
{
    private const string RuntimeDownload = "https://developer.microsoft.com/microsoft-edge/webview2/";
    private static readonly TimeSpan WebViewStartLimit = TimeSpan.FromSeconds(60);
    private static readonly Color Ground = Color.FromRgb(0x0e, 0x0e, 0x0e);

    private readonly ShellOptions _options;
    private readonly AppLog _log;
    private readonly string _placementFile;
    private readonly WindowPlacement.Saved? _placement;
    private readonly Grid _root = new();
    private readonly StackPanel _message = new()
    {
        MaxWidth = 560,
        Margin = new Thickness(24),
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center,
    };

    private WebView2? _view;
    private Task<CompanionApp>? _starting;
    private CompanionApp? _service;
    private bool _pageShown;
    private WikiPane? _wiki;
    private VelopackUpdater? _updater;

    public MainWindow(ShellOptions options, AppLog log)
    {
        _options = options;
        _log = log;
        _placementFile = Path.Combine(options.DataFolder, "window.json");
        _placement = WindowPlacement.Load(_placementFile);

        Title = AppInfo.Name;
        Width = 1280;
        Height = 800;
        MinWidth = 900;
        MinHeight = 600;
        WindowStartupLocation = _placement is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.Manual;
        Background = new SolidColorBrush(Ground);
        _root.Children.Add(_message);
        Content = _root;
        ShowProblem(AppInfo.Name, "Starting…");

        SourceInitialized += (_, _) =>
        {
            DarkTitleBar();
            if (_placement is not null)
            {
                WindowPlacement.Apply(this, _placement);
            }
        };
        ContentRendered += OnShown;
        Closing += (_, _) => WindowPlacement.Save(this, _placementFile);
        Closed += (_, _) =>
        {
            _wiki?.Dispose();
            _view?.Dispose();
        };
    }

    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized)
        {
            SystemCommands.RestoreWindow(this); // to what it was before, maximized too
        }

        Activate();
    }

    /// <summary>Shows a message in place of the interface.</summary>
    public void ShowProblem(string title, string text, string? link = null)
    {
        _message.Children.Clear();
        _message.Children.Add(new TextBlock
        {
            Text = title,
            Foreground = Brushes.White,
            FontSize = 22,
            Margin = new Thickness(0, 0, 0, 12),
            TextWrapping = TextWrapping.Wrap,
        });
        _message.Children.Add(new TextBlock
        {
            Text = text,
            Foreground = Brushes.Gainsboro,
            FontSize = 14,
            TextWrapping = TextWrapping.Wrap,
        });
        if (link is not null)
        {
            var open = new Hyperlink(new Run(link)) { Foreground = Brushes.LightSkyBlue };
            open.Click += (_, _) => OpenInBrowser(link);
            _message.Children.Add(new TextBlock(open) { Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap });
        }

        // the web views are windows of their own and would cover the message
        _wiki?.Hide();
        if (_view is not null)
        {
            _view.Visibility = Visibility.Hidden;
        }

        _message.Visibility = Visibility.Visible;
    }

    /// <summary>Stops the service and then starts an update the player agreed to. Call after the window has closed.</summary>
    public void CloseService()
    {
        var starting = _starting;
        if (starting is null)
        {
            return;
        }

        // not on this thread: its dispatcher no longer runs continuations
        var closed = Task.Run(async () => await (await starting.ConfigureAwait(false)).DisposeAsync().ConfigureAwait(false));
        try
        {
            if (!closed.Wait(TimeSpan.FromSeconds(10)))
            {
                _log.Write("the service did not stop in time");
            }
        }
        catch (AggregateException error)
        {
            _log.Write("closing: " + error.InnerException);
        }

        try
        {
            _updater?.StartAgreedInstall();
        }
        catch (Exception error)
        {
            _log.Write("update: " + error);
            MessageBox.Show(
                "The update could not be started. The installed version stays as it is.",
                AppInfo.Name,
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private async void OnShown(object? sender, EventArgs e)
    {
        ContentRendered -= OnShown;
        _log.Step("window shown");
        // The game comes first: the log and screenshot readers run in this process. Done once the
        // window is up, so that it appears quickly, and before the web view starts, most of whose
        // processes take over the priority.
        using (var self = Process.GetCurrentProcess())
        {
            self.PriorityClass = ProcessPriorityClass.BelowNormal;
        }

        try
        {
            await StartAsync();
        }
        catch (Exception error)
        {
            _log.Write("start failed: " + error);
            ShowProblem("The app did not start", error.Message + "\n\nDetails are in " + Path.Combine(_options.DataFolder, "app.log"));
        }
    }

    private async Task StartAsync()
    {
        var index = Path.Combine(_options.UiFolder, "index.html");
        if (!EmbeddedUi.Included && !File.Exists(index))
        {
            ShowProblem("The interface's files are missing", $"There is no {index}. Put the app's files back, or build it again.");
            return;
        }

        if (RuntimeVersion() is not { } runtime)
        {
            ShowProblem(
                "Microsoft Edge WebView2 is missing",
                "The app shows its pages with it. Install the \"Evergreen\" WebView2 runtime from Microsoft, then start the app again.",
                RuntimeDownload);
            return;
        }

        _log.Write("WebView2 " + runtime);
        // reading the logs and downloading happen off the window's thread
        _starting = Task.Run(StartService);

        var environment = await CoreWebView2Environment.CreateAsync(
            null,
            Path.Combine(_options.DataFolder, "webview2"),
            new CoreWebView2EnvironmentOptions
            {
                IsCustomCrashReportingEnabled = true, // crash dumps stay on this PC
                AdditionalBrowserArguments = "--disable-background-networking --disable-component-update --disable-domain-reliability",
            });
        _view = new WebView2
        {
            Visibility = Visibility.Hidden,
            DefaultBackgroundColor = System.Drawing.Color.FromArgb(Ground.R, Ground.G, Ground.B),
        };
        _root.Children.Add(_view);
        await _view.EnsureCoreWebView2Async(environment).WaitAsync(WebViewStartLimit);
        _log.Step("web view ready");
        Configure(_view.CoreWebView2);

        _service = await _starting;
        _service.EventRaised += Post;
        _wiki = new WikiPane(_root, _view, Path.Combine(_options.DataFolder, "webview2-wiki"), _service, _log);
        _view.CoreWebView2.Navigate(NavigationPolicy.StartPage(_options.Page));
    }

    private CompanionApp StartService()
    {
        var service = new CompanionApp(new AppOptions
        {
            DataFolder = _options.DataFolder,
            About = new AboutInfo(AppInfo.Name, AppInfo.Description, AppInfo.Disclaimer, AppInfo.Version),
            Updater = _updater = CreateUpdater(),
            Quit = () => Dispatcher.BeginInvoke(Close),
            FindGameFolder = GameLocator.Find,
            PickFolder = PickFolderAsync,
            PickPicture = PickPictureAsync,
            PickProfileFile = cancel => Dispatcher.InvokeAsync(() => ProfileWindows.PickFile(this), DispatcherPriority.Normal, cancel).Task,
            OpenLink = address => ProfileWindows.OpenPage(address, _log),
            Log = _log.Write,
        });
        service.Start();
        _log.Step("service started");
        return service;
    }

    private VelopackUpdater? CreateUpdater()
    {
        try
        {
            return InstallLayout.IsPackaged(AppContext.BaseDirectory)
                ? VelopackUpdater.Create(Environment.GetCommandLineArgs().Skip(1))
                : null;
        }
        catch (Exception error)
        {
            _log.Write("updates are off: " + error.Message);
            return null;
        }
    }

    // Queued, never run inside the page's own message handler: a modal dialog there would let the web
    // view call back into it.
    private Task<string?> PickFolderAsync(string? start, string title, CancellationToken cancellationToken) =>
        Dispatcher.InvokeAsync(
            () =>
            {
                var dialog = new OpenFolderDialog { Title = title };
                if (Directory.Exists(start))
                {
                    dialog.InitialDirectory = start;
                }

                return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
            },
            DispatcherPriority.Normal,
            cancellationToken).Task;

    private Task<string?> PickPictureAsync(string? start, CancellationToken cancellationToken) =>
        Dispatcher.InvokeAsync(
            () =>
            {
                var dialog = new OpenFileDialog
                {
                    Title = "Choose a picture",
                    Filter = "Pictures (*.png, *.jpg)|*.png;*.jpg;*.jpeg",
                    CheckFileExists = true,
                };
                if (Directory.Exists(start))
                {
                    dialog.InitialDirectory = start;
                }

                return dialog.ShowDialog(this) == true ? dialog.FileName : null;
            },
            DispatcherPriority.Normal,
            cancellationToken).Task;

    private static string? RuntimeVersion()
    {
        try
        {
            return CoreWebView2Environment.GetAvailableBrowserVersionString();
        }
        catch (WebView2RuntimeNotFoundException)
        {
            return null;
        }
    }

    private void Configure(CoreWebView2 core)
    {
#if DEBUG
        const bool developing = true;
#else
        const bool developing = false;
#endif
        var settings = core.Settings;
        settings.AreDevToolsEnabled = developing;
        settings.AreDefaultContextMenusEnabled = developing;
        settings.AreBrowserAcceleratorKeysEnabled = developing;
        settings.AreHostObjectsAllowed = false;
        settings.IsStatusBarEnabled = false;
        settings.IsBuiltInErrorPageEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsSwipeNavigationEnabled = false;
        settings.IsReputationCheckingRequired = false; // no addresses sent to SmartScreen: only own pages load

        PictureServer.Serve(core, () => _service, _log);
        if (EmbeddedUi.Included)
        {
            EmbeddedUi.Serve(core, NavigationPolicy.Host);
        }
        else
        {
            core.SetVirtualHostNameToFolderMapping(
                NavigationPolicy.Host, _options.UiFolder, CoreWebView2HostResourceAccessKind.Deny);
        }

        // this view shows the app's own pages only; https links go to the normal browser
        core.NavigationStarting += (_, e) =>
        {
            if (!NavigationPolicy.IsAppPage(e.Uri))
            {
                e.Cancel = true;
                if (e.IsUserInitiated)
                {
                    OpenInBrowser(e.Uri);
                }
            }
        };
        core.FrameNavigationStarting += (_, e) => e.Cancel = !NavigationPolicy.IsAppPage(e.Uri);
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (e.IsUserInitiated)
            {
                OpenInBrowser(e.Uri);
            }
        };
        core.DownloadStarting += (_, e) => e.Cancel = true;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.LaunchingExternalUriScheme += (_, e) => e.Cancel = true;
        core.WebMessageReceived += OnMessage;
        core.NavigationCompleted += OnNavigationCompleted;
        core.ProcessFailed += OnProcessFailed;
    }

    private async void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            if (_service is not { } service || !NavigationPolicy.IsAppPage(e.Source))
            {
                return;
            }

            var message = e.WebMessageAsJson;
            // the wiki view lives on this thread, and its requests have to keep their order
            if (_wiki?.Handle(message) is { } answer)
            {
                Post(answer);
                return;
            }

            if (await Task.Run(() => service.HandleAsync(message)) is { } reply)
            {
                Post(reply);
            }
        }
        catch (Exception error)
        {
            _log.Write("message: " + error);
        }
    }

    /// <summary>Sends a reply or event to the page. Called from any thread; keeps the order of the calls.</summary>
    private void Post(string json) => Dispatcher.BeginInvoke(() =>
    {
        try
        {
            if (_view?.CoreWebView2 is { } core && NavigationPolicy.IsAppPage(core.Source))
            {
                core.PostWebMessageAsJson(json);
            }
        }
        catch (Exception error) when (error is ObjectDisposedException or InvalidOperationException or COMException)
        {
            // the window is closing, or the page's process just failed
        }
    });

    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (_pageShown)
        {
            return;
        }

        if (e.IsSuccess)
        {
            _pageShown = true;
            _view!.Visibility = Visibility.Visible;
            _message.Visibility = Visibility.Collapsed;
            _log.Step("page loaded");
        }
        else if (e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
        {
            ShowProblem("The interface did not load", $"The web view reported: {e.WebErrorStatus} {e.HttpStatusCode}.");
        }
    }

    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        _log.Write($"web view process failed: {e.ProcessFailedKind} {e.Reason}");
        switch (e.ProcessFailedKind)
        {
            case CoreWebView2ProcessFailedKind.BrowserProcessExited:
                ShowProblem("The web view stopped", "Close the app and start it again.");
                break;
            case CoreWebView2ProcessFailedKind.RenderProcessExited:
                _view?.CoreWebView2.Reload();
                break;
        }
    }

    private void OpenInBrowser(string url)
    {
        if (NavigationPolicy.ExternalLink(url) is not { } link)
        {
            return;
        }

        try
        {
            using var started = Process.Start(new ProcessStartInfo(link.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Win32Exception error)
        {
            _log.Write("no browser for a link: " + error.Message);
        }
    }

    private void DarkTitleBar()
    {
        const int useImmersiveDarkMode = 20;
        var on = 1;
        _ = DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, useImmersiveDarkMode, in on, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, in int value, int size);
}
