using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using TarkovApp.App;

namespace TarkovApp.Shell;

/// <summary>
/// The page area of the wiki screen: a second web view over the part of the window the interface asks
/// for. It has a profile of its own and no way to the app: no messages, no host objects, no virtual
/// host. The one thing added to a page is the ad blocker's style sheet (<see cref="WikiAds"/>). Where
/// it may go, what it is kept from asking for and when it sleeps is decided by
/// <see cref="WikiController"/>; nothing here hands an address to another program. It is made when a
/// page is first wanted.
/// </summary>
internal sealed class WikiPane : IWikiSurface, IDisposable
{
    private static readonly TimeSpan StartLimit = TimeSpan.FromSeconds(60);

    private readonly Grid _window; // the window's content, which the interface fills
    private readonly WebView2 _interface;
    private readonly string _profileFolder;
    private readonly AppLog _log;
    private readonly WikiController _controller;

    private WebView2? _view;
    private bool _shown; // what the controller said last
    private bool _asleep; // suspended, and off the screen whatever _shown says
    private bool _hideAds;
    private string? _adStyle; // the id of the script that adds the style sheet, while it is registered
    private Task _adStyleSet = Task.CompletedTask;

    public WikiPane(Grid window, WebView2 interfaceView, string profileFolder, CompanionApp service, AppLog log)
    {
        _window = window;
        _interface = interfaceView;
        _profileFolder = profileFolder;
        _log = log;
        _controller = service.CreateWiki(this);
        _interface.PreviewKeyDown += OnInterfaceKey;
        // a reloaded interface asks for the page again if it wants it
        _interface.CoreWebView2.ContentLoading += (_, _) => _controller.Hide();
        service.BlockWikiAdsSet += () => _window.Dispatcher.BeginInvoke(_controller.AdSettingChanged);
        if (Window.GetWindow(window) is { } shell)
        {
            shell.StateChanged += (_, _) => _controller.WindowMinimized(shell.WindowState == WindowState.Minimized);
        }
    }

    /// <summary>The answer to a wiki.* request, or null when the message is something else.</summary>
    public string? Handle(string message) => _controller.Handle(message);

    public void Hide() => _controller.Hide();

    public void Dispose() => Remove();

    // ---- what the controller asks of the view

    public async Task StartAsync()
    {
        Remove(); // one whose browser stopped
        var environment = await CoreWebView2Environment.CreateAsync(
            null,
            _profileFolder,
            new CoreWebView2EnvironmentOptions
            {
                IsCustomCrashReportingEnabled = true, // crash dumps stay on this PC
                // what is kept from the wiki is our own short list (WikiAds), which leaves the consent
                // banner and its provider alone; the browser's broader lists stay off
                EnableTrackingPrevention = false,
                AdditionalBrowserArguments = "--disable-background-networking --disable-component-update --disable-domain-reliability",
            });
        var view = new WebView2
        {
            Visibility = Visibility.Hidden,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Width = 1,
            Height = 1,
        };
        _window.Children.Add(view);
        try
        {
            await view.EnsureCoreWebView2Async(environment).WaitAsync(StartLimit);
            Configure(view.CoreWebView2);
        }
        catch
        {
            _window.Children.Remove(view);
            view.Dispose();
            throw;
        }

        view.PreviewKeyDown += OnPageKey;
        _view = view;
        _shown = false;
        _asleep = false;
        await (_adStyleSet = SetAdStyleAsync(_adStyleSet)); // before the first page is asked for
        _log.Step("wiki view ready");
    }

    // not from inside one of the view's own events, which ask for pages too
    public void Navigate(string url) => Later(core => core.Navigate(url));

    public void Reload() => Later(core => core.Reload());

    public void Back() => Later(core => core.GoBack());

    public void Forward() => Later(core => core.GoForward());

    public void Place(WikiArea area)
    {
        if (_view is not { } view)
        {
            return;
        }

        // the interface measures in CSS pixels of its page, which its zoom makes bigger or smaller
        var scale = area.Viewport is { } width && _interface.ActualWidth > 0 ? _interface.ActualWidth / width : 1;
        var left = Math.Clamp(area.X * scale, 0, _window.ActualWidth);
        var top = Math.Clamp(area.Y * scale, 0, _window.ActualHeight);
        view.Margin = new Thickness(left, top, 0, 0);
        view.Width = Math.Clamp(area.Width * scale, 0, _window.ActualWidth - left);
        view.Height = Math.Clamp(area.Height * scale, 0, _window.ActualHeight - top);
    }

    public void Show(bool visible)
    {
        if (_view is not { } view)
        {
            return;
        }

        if (!visible && HasKeyboard(view))
        {
            _interface.Focus();
        }

        _shown = visible;
        Draw(view);
    }

    public void Mute(bool muted) => Now(core => core.IsMuted = muted);

    public void Sleep(bool asleep)
    {
        _asleep = asleep;
        if (_view is not { } view)
        {
            return;
        }

        Draw(view);
        if (asleep)
        {
            // queued, so that the control has told the browser it is hidden: only then can it suspend
            _window.Dispatcher.BeginInvoke(() => _ = SuspendAsync(view));
        }
        else
        {
            Now(core =>
            {
                if (core.IsSuspended)
                {
                    core.Resume();
                }
            });
        }
    }

    public void HideAdBoxes(bool hide)
    {
        _hideAds = hide;
        _adStyleSet = SetAdStyleAsync(_adStyleSet);
    }

    private async Task SuspendAsync(WebView2 view)
    {
        try
        {
            if (view != _view || !_asleep || view.CoreWebView2 is not { } core)
            {
                return;
            }

            if (!await core.TrySuspendAsync())
            {
                _log.Write("wiki view: the page could not be suspended and stays muted");
            }
            else if (!_asleep && core.IsSuspended)
            {
                core.Resume(); // woken while it was going to sleep
            }
        }
        catch (Exception error) when (error is ObjectDisposedException or InvalidOperationException or ArgumentException or COMException)
        {
            _log.Write("wiki view: " + error.Message);
        }
    }

    // One change at a time: registering the script takes a moment, and the setting can be switched
    // again meanwhile.
    private async Task SetAdStyleAsync(Task before)
    {
        await before;
        try
        {
            if (_view?.CoreWebView2 is not { } core)
            {
                return;
            }

            if (_hideAds && _adStyle is null)
            {
                var added = await core.AddScriptToExecuteOnDocumentCreatedAsync(WikiAds.PageScript);
                if (core == _view?.CoreWebView2)
                {
                    _adStyle = added;
                }
            }
            else if (!_hideAds && _adStyle is { } id)
            {
                core.RemoveScriptToExecuteOnDocumentCreated(id);
                _adStyle = null;
            }
        }
        catch (Exception error) // whatever it was, the wiki still works, only with its ad boxes
        {
            _log.Write("wiki view: the ad style sheet was not set: " + error.Message);
        }
    }

    private void Draw(WebView2 view)
    {
        var visible = _shown && !_asleep;
        view.Visibility = visible ? Visibility.Visible : Visibility.Hidden;
        if (visible)
        {
            // While hidden the control does not hand its size to the browser, and becoming visible
            // starts no layout pass: a view placed while hidden would keep its old size.
            view.UpdateLayout();
            view.UpdateWindowPos();
            // the interface is a window of its own as well; the page has to lie on top of it
            _ = SetWindowPos(view.Handle, 0, 0, 0, 0, 0, NoSize | NoMove | NoActivate);
        }
    }

    private void Later(Action<CoreWebView2> action) => _window.Dispatcher.BeginInvoke(() => Now(action));

    private void Now(Action<CoreWebView2> action)
    {
        try
        {
            if (_view?.CoreWebView2 is { } core)
            {
                action(core);
            }
        }
        catch (Exception error) when (error is ObjectDisposedException or InvalidOperationException or ArgumentException or COMException)
        {
            _log.Write("wiki view: " + error.Message);
        }
    }

    private void Configure(CoreWebView2 core)
    {
        var settings = core.Settings;
        settings.IsWebMessageEnabled = false;
        settings.AreHostObjectsAllowed = false;
        settings.AreDevToolsEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsSwipeNavigationEnabled = false;

        // only the page itself is held to the wiki: what it embeds is left alone
        core.NavigationStarting += (_, e) =>
            e.Cancel = _controller.NavigationStarting(e.NavigationId, e.Uri, e.IsUserInitiated, e.IsRedirected);
        // Cancelling does not stop the request: WebView2 sends it while it asks. A refused address is
        // answered here as well, so that no request for it goes out.
        core.AddWebResourceRequestedFilter(
            "*", CoreWebView2WebResourceContext.Document, CoreWebView2WebResourceRequestSourceKinds.Document);
        // The ad blocker: requests to the listed hosts are reported, from frames and workers too, and no
        // others, so that pages stay fast.
        foreach (var pattern in WikiAds.Filters)
        {
            core.AddWebResourceRequestedFilter(
                pattern, CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
        }

        core.WebResourceRequested += (_, e) =>
        {
            if ((e.ResourceContext == CoreWebView2WebResourceContext.Document && _controller.StopsRequest(e.Request.Uri))
                || _controller.BlocksRequest(e.Request.Uri))
            {
                e.Response = core.Environment.CreateWebResourceResponse(null, 204, "No Content", "");
            }
        };
        core.ContentLoading += (_, e) => _controller.ContentLoading(e.NavigationId, e.IsErrorPage);
        core.NavigationCompleted += (_, e) =>
            _controller.NavigationCompleted(e.NavigationId, e.IsSuccess, e.HttpStatusCode, e.WebErrorStatus.ToString());
        core.SourceChanged += (_, _) => _controller.SourceChanged(core.Source);
        core.DocumentTitleChanged += (_, _) => _controller.TitleChanged(core.DocumentTitle);
        core.HistoryChanged += (_, _) => _controller.HistoryChanged(core.CanGoBack, core.CanGoForward);
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true; // never another window
            _controller.NewWindow(e.Uri, e.IsUserInitiated);
        };
        core.LaunchingExternalUriScheme += (_, e) =>
        {
            e.Cancel = true;
            _controller.ExternalScheme(e.IsUserInitiated);
        };
        core.DownloadStarting += (_, e) =>
        {
            e.Cancel = true;
            e.Handled = true;
            _controller.Download();
        };
        core.PermissionRequested += (_, e) =>
        {
            e.State = CoreWebView2PermissionState.Deny;
            e.SavesInProfile = false;
        };
        core.ScreenCaptureStarting += (_, e) => e.Cancel = true;
        core.SaveAsUIShowing += (_, e) => e.Cancel = true;
        core.BasicAuthenticationRequested += (_, e) => e.Cancel = true;
        core.ClientCertificateRequested += (_, e) => e.Handled = true; // and no certificate is sent
        core.ProcessFailed += OnProcessFailed;
    }

    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        _log.Write($"wiki view process failed: {e.ProcessFailedKind} {e.Reason}");
        if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited)
        {
            _controller.Stopped(viewGone: e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited);
        }
    }

    // ---- the keyboard

    // F6 moves the keyboard between the interface and the page
    private void OnInterfaceKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F6 && Keyboard.Modifiers == ModifierKeys.None && _view is { Visibility: Visibility.Visible } view)
        {
            e.Handled = true;
            view.Focus();
        }
    }

    private void OnPageKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        if (modifiers == ModifierKeys.Alt && ScreenNumber(key) is { } screen)
        {
            // the interface's Alt+number shortcuts work from the page too
            e.Handled = true;
            _interface.Focus();
            _controller.AppKey(screen);
        }
        else if (modifiers == ModifierKeys.None && key == Key.F6)
        {
            e.Handled = true;
            _interface.Focus();
        }
        else if (modifiers.HasFlag(ModifierKeys.Control)
            && key is Key.E or Key.H or Key.J or Key.K or Key.L or Key.N or Key.O or Key.P or Key.S or Key.T or Key.U)
        {
            // the browser's own windows and files: search, history, downloads, open, print, save, source
            e.Handled = true;
        }
    }

    private static string? ScreenNumber(Key key) => key switch
    {
        >= Key.D1 and <= Key.D6 => (key - Key.D1 + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
        >= Key.NumPad1 and <= Key.NumPad6 => (key - Key.NumPad1 + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => null,
    };

    private static bool HasKeyboard(WebView2 view)
    {
        var focus = GetFocus();
        return view.IsKeyboardFocusWithin || (focus != 0 && (focus == view.Handle || IsChild(view.Handle, focus)));
    }

    private void Remove()
    {
        if (_view is not { } view)
        {
            return;
        }

        _view = null;
        _adStyle = null; // it went with the view
        _window.Children.Remove(view);
        view.Dispose();
    }

    private const uint NoSize = 0x0001;
    private const uint NoMove = 0x0002;
    private const uint NoActivate = 0x0010;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern nint GetFocus();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsChild(nint parent, nint window);
}
