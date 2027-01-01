using System.Text.Json;

namespace TarkovApp.App;

/// <summary>
/// The second web view, the one that shows the wiki, as the window provides it. It can go to pages
/// and be placed in the window; it has no way to reach the app's code or to open anything outside
/// itself.
/// </summary>
public interface IWikiSurface
{
    /// <summary>
    /// Makes the view, not yet shown. Asked for when a page is first wanted, and again after a failure.
    /// </summary>
    Task StartAsync();

    void Navigate(string url);

    void Reload();

    void Back();

    void Forward();

    /// <summary>Puts the view over this area of the interface's page.</summary>
    void Place(WikiArea area);

    void Show(bool visible);

    /// <summary>Silences the page, or lets it be heard again.</summary>
    void Mute(bool muted);

    /// <summary>
    /// Suspends a page nobody can see, which keeps its place, or wakes it. A view that sleeps is not
    /// on screen, whatever <see cref="Show"/> said last.
    /// </summary>
    void Sleep(bool asleep);

    /// <summary>Whether pages loaded from now on get the ad blocker's style sheet.</summary>
    void HideAdBoxes(bool hide);
}

/// <summary>
/// A rectangle of the interface's page in CSS pixels, with how wide that page is in the same unit, so
/// that the window can convert whatever the zoom and scaling are.
/// </summary>
public sealed record WikiArea(double X, double Y, double Width, double Height, double? Viewport = null);

/// <summary>
/// The data of wiki.changed. <paramref name="QuestIds"/> names the quests whose wiki page the view has
/// moved to by itself (a link, back or forward); it is empty for a page the interface asked for.
/// </summary>
public sealed record WikiState(
    string Url,
    string Title,
    bool Loading,
    bool CanGoBack,
    bool CanGoForward,
    string? Error,
    IReadOnlyList<string> QuestIds);

/// <summary>
/// The wiki screen's half of the contract: the wiki.* requests, the rules of the view and what it
/// tells the interface. Everything runs on the window's thread, in the order of the calls. Pages are
/// only shown: nothing of them is read or stored, and nothing is changed but what the ad blocker
/// hides (<see cref="WikiAds"/>).
/// </summary>
public sealed class WikiController
{
    private readonly IWikiSurface _surface;
    private readonly Func<string, IReadOnlyList<string>> _questsAt;
    private readonly Action<string, object?> _raise;
    private readonly Action<string> _log;
    private readonly Func<bool> _blockAds;
    private readonly HashSet<string> _stopped = new(StringComparer.Ordinal); // ad hosts named in the log

    private bool _ready;
    private bool _wanted; // the interface asks for the view to be seen
    private bool _shown;
    private bool _muted;
    private bool _asleep;
    private bool _minimized; // the window is, and so nothing in it is seen or to be heard
    private WikiArea? _area;

    private string? _url; // the page asked for, loading or shown
    private string _title = "";
    private bool _loading;
    private bool _canGoBack;
    private bool _canGoForward;
    private string? _error;
    private bool _hasPage; // the view has a page to show
    private bool _failed; // ... or the last one did not arrive, so it has nothing

    private string? _asked; // an address the app told the view to load, not started yet
    private ulong _navigation; // the navigation whose outcome counts
    private bool _ours; // the app asked for that one, so the interface keeps its quest
    private bool _download;
    private bool _aborted; // the last navigation ended the way a download's does
    private string? _reported;
    private string? _committed; // the last wiki address the view really went to
    private readonly HashSet<string> _refused = new(StringComparer.Ordinal); // cancelled, request not yet seen

    public WikiController(
        IWikiSurface surface,
        Func<string, IReadOnlyList<string>> questsAt,
        Action<string, object?> raise,
        Action<string> log,
        Func<bool>? blockAds = null)
    {
        _surface = surface;
        _questsAt = questsAt;
        _raise = raise;
        _log = log;
        _blockAds = blockAds ?? (() => true);
    }

    /// <summary>The starting of the view, for tests to wait for.</summary>
    internal Task Starting { get; private set; } = Task.CompletedTask;

    // ---- requests of the interface

    /// <summary>The answer to a wiki.* request, or null when the message is not one.</summary>
    public string? Handle(string message)
    {
        if (!Messages.TryParse(message, out var request) || !request.Method.StartsWith("wiki.", StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            switch (request.Method)
            {
                case "wiki.show":
                    ShowPage(request.Text("url"), Area(request));
                    break;
                case "wiki.move":
                    Move(Area(request));
                    break;
                case "wiki.hide":
                    Hide();
                    break;
                case "wiki.go":
                    Go(request.Text("action"));
                    break;
                default:
                    throw new ContractException($"The app does not know \"{request.Method}\".");
            }

            return Messages.Reply(request.Id, null);
        }
        catch (ContractException error)
        {
            return Messages.Error(request.Id, error.Message);
        }
        catch (Exception error)
        {
            _log($"wiki view: {error.GetType().Name}: {error.Message}");
            return Messages.Error(request.Id, "Something went wrong in the app.");
        }
    }

    /// <summary>Takes the view off the screen; the page stays loaded.</summary>
    public void Hide()
    {
        _wanted = false;
        Apply();
    }

    private void ShowPage(string url, WikiArea area)
    {
        if (!WikiPolicy.IsWikiPage(url))
        {
            throw new ContractException("That is not a page of the wiki.");
        }

        _wanted = true;
        _area = area;
        if (!_ready)
        {
            _url = url; // loaded once the view is there
            _title = "";
            _ours = true;
            _error = null;
            _loading = true;
            Start();
        }
        else
        {
            _surface.Place(area);
            if (!SameAddress(url, _url) || (_failed && !_loading))
            {
                Load(url);
            }

            Apply();
        }

        Report(always: true); // a reloaded interface learns where the view is
    }

    private void Move(WikiArea area)
    {
        _area = area;
        if (_ready)
        {
            _surface.Place(area);
        }
    }

    private void Go(string action)
    {
        if (action is not ("back" or "forward" or "reload"))
        {
            throw new ContractException("The wiki view can only go back, go forward or reload.");
        }

        if (!_ready)
        {
            if (action == "reload" && _url is not null)
            {
                _ours = true;
                _error = null;
                _loading = true;
                Start();
                Report();
            }

            return;
        }

        switch (action)
        {
            case "back" when _canGoBack:
                _surface.Back();
                break;
            case "forward" when _canGoForward:
                _surface.Forward();
                break;
            case "reload" when _url is not null:
                if (_failed || !_hasPage)
                {
                    Load(_url);
                }
                else
                {
                    _surface.Reload();
                }

                Report();
                break;
        }
    }

    // ---- the view

    private void Start()
    {
        if (Starting.IsCompleted)
        {
            Starting = StartAsync();
        }
    }

    private async Task StartAsync()
    {
        try
        {
            _surface.HideAdBoxes(_blockAds()); // in place before the first page
            await _surface.StartAsync(); // stays on the window's thread
        }
        catch (Exception error)
        {
            _log("wiki view did not start: " + error);
            _loading = false;
            _error = "The wiki view could not be started.";
            Report();
            return;
        }

        _ready = true;
        _shown = false;
        _muted = false;
        _asleep = false;
        if (_area is not null)
        {
            _surface.Place(_area);
        }

        if (_url is not null)
        {
            Load(_url);
        }

        Apply();
        Report();
    }

    private void Load(string url)
    {
        _url = url;
        _title = "";
        _asked = url;
        _ours = true;
        _loading = true;
        _error = null;
        _surface.Navigate(url);
    }

    /// <summary>A navigation of the view begins, or is redirected. True when the view must not go there.</summary>
    public bool NavigationStarting(ulong id, string url, bool userInitiated, bool redirected)
    {
        var ours = redirected
            ? _ours && id == _navigation
            : _asked is not null && SameAddress(url, _asked);
        var decision = WikiPolicy.Decide(url, userInitiated, newWindow: false);
        if (decision.Verdict == WikiVerdict.Allow)
        {
            _navigation = id;
            _ours = ours;
            _asked = null;
            _download = false;
            _aborted = false;
            _url = url;
            _loading = true;
            _error = null;
            _refused.Remove(Unmarked(url));
            Apply(); // a page on its way is not left asleep
            Report();
            return false;
        }

        _refused.Add(Unmarked(url));

        // a redirect is not upgraded: a server that insisted on http would loop
        if (decision.Verdict == WikiVerdict.LoadHere && !redirected)
        {
            if (ours)
            {
                Load(decision.Url!);
            }
            else
            {
                _surface.Navigate(decision.Url!);
            }
        }
        else if (ours)
        {
            _asked = null;
            _loading = false;
            _error = "That page sends you away from the wiki, so it was not opened.";
            Apply(); // nothing is on its way any more
            Report();
        }
        else
        {
            if (redirected && id == _navigation)
            {
                _url = _committed ?? _url; // the view stays where it was
                Report();
            }

            if (decision.Verdict == WikiVerdict.Refuse)
            {
                Refused();
            }
        }

        return true;
    }

    /// <summary>
    /// The view is about to request a document. True, once, for an address just refused: cancelling a
    /// navigation does not stop its request, so the window has to answer that itself.
    /// </summary>
    public bool StopsRequest(string url) => _refused.Remove(Unmarked(url));

    private static string Unmarked(string url) => url.IndexOf('#') is var mark && mark < 0 ? url : url[..mark];

    /// <summary>True for a request the view answers itself, with nothing: one for an ad, while ads are blocked.</summary>
    public bool BlocksRequest(string url)
    {
        if (!_blockAds() || WikiAds.Covering(url) is not { } host)
        {
            return false;
        }

        if (_stopped.Add(host))
        {
            _log($"wiki view: stopping requests to {host}");
        }

        return true;
    }

    /// <summary>
    /// The setting blockWikiAds was set. Requests follow it at once, the style sheet with the next
    /// page load, a reload included.
    /// </summary>
    public void AdSettingChanged() => _surface.HideAdBoxes(_blockAds());

    /// <summary>The window was minimized, or is back.</summary>
    public void WindowMinimized(bool minimized)
    {
        _minimized = minimized;
        Apply();
    }

    /// <summary>The view starts to draw a new document.</summary>
    public void ContentLoading(ulong id, bool errorPage)
    {
        if (id != _navigation || errorPage)
        {
            return;
        }

        _hasPage = true;
        _failed = false;
        Apply();
    }

    /// <summary>A navigation is over. <paramref name="status"/> is the name of the web view's error status.</summary>
    public void NavigationCompleted(ulong id, bool success, int httpStatus, string status)
    {
        if (id != _navigation)
        {
            return; // overtaken by another, or one that was stopped before it began
        }

        _loading = false;
        if (success)
        {
            _hasPage = true;
            _failed = false;
        }
        else if (_download || status == "OperationCanceled")
        {
            _url = _committed ?? _url; // stopped on purpose: what was there stays
        }
        else if (httpStatus >= 400)
        {
            // an error or challenge page of the server: it stays as it is, with a note above it
            _hasPage = true;
            _failed = false;
            _error = $"The wiki answered with an error (HTTP {httpStatus}). The page is left as it came.";
        }
        else if (httpStatus == 0)
        {
            // a download ends like this as well, before the view says it is one: a page on show stays
            _aborted = _hasPage && !_failed && status == "ConnectionAborted";
            _failed = !_aborted;
            _error = Reason(status);
        }

        Apply();
        Report();
    }

    /// <summary>A link or script asks for a new window or tab; the view never opens one.</summary>
    public void NewWindow(string url, bool userInitiated)
    {
        var decision = WikiPolicy.Decide(url, userInitiated, newWindow: true);
        if (decision.Verdict == WikiVerdict.LoadHere)
        {
            _surface.Navigate(decision.Url!);
        }
        else if (decision.Verdict == WikiVerdict.Refuse)
        {
            Refused();
        }
    }

    /// <summary>A link to another program (mail, a launcher) was stopped.</summary>
    public void ExternalScheme(bool userInitiated)
    {
        if (userInitiated)
        {
            Refused();
        }
    }

    /// <summary>A download was stopped; the page it came from stays.</summary>
    public void Download()
    {
        _download = true;
        if (_aborted) // said only after its navigation ended: take the failure back
        {
            _aborted = false;
            _url = _committed ?? _url;
            _error = null;
            Report();
        }
    }

    public void SourceChanged(string url)
    {
        if (WikiPolicy.IsWikiPage(url))
        {
            _url = url;
            _committed = url;
            Report();
        }
    }

    public void TitleChanged(string title)
    {
        _title = title;
        Report();
    }

    public void HistoryChanged(bool canGoBack, bool canGoForward)
    {
        _canGoBack = canGoBack;
        _canGoForward = canGoForward;
        Report();
    }

    /// <summary>The page's process stopped. When the whole view is gone, the next request makes another.</summary>
    public void Stopped(bool viewGone)
    {
        _loading = false;
        _failed = true;
        _error = "The wiki page stopped working.";
        if (viewGone)
        {
            if (_shown)
            {
                _shown = false;
                _surface.Show(false);
            }

            _ready = false;
            _hasPage = false;
            _canGoBack = false;
            _canGoForward = false;
        }

        Apply();
        Report();
    }

    /// <summary>A shortcut of the app was pressed while the wiki page had the keyboard.</summary>
    public void AppKey(string key) => _raise("wiki.key", new { key });

    // ---- telling the interface

    private void Apply()
    {
        if (!_ready)
        {
            return;
        }

        var visible = _wanted && _hasPage && !_failed;
        // a page still on its way is left to arrive, or it might never be there to see
        // A minimized window only silences its page: suspending would mean taking the view off the
        // window, and the keyboard would lose its place.
        var asleep = !_wanted && !_loading;
        if (!asleep)
        {
            Sleep(false); // awake before it is seen again
        }

        if (visible != _shown)
        {
            _shown = visible;
            _surface.Show(visible);
        }

        var muted = !visible || _minimized;
        if (muted != _muted)
        {
            _muted = muted;
            _surface.Mute(muted);
        }

        if (asleep)
        {
            Sleep(true); // once it is off the screen
        }
    }

    private void Sleep(bool asleep)
    {
        if (asleep != _asleep)
        {
            _asleep = asleep;
            _surface.Sleep(asleep);
        }
    }

    private void Report(bool always = false)
    {
        var state = new WikiState(
            _url ?? "",
            _title,
            _loading,
            _canGoBack,
            _canGoForward,
            _error,
            _url is null || _ours ? [] : _questsAt(_url));
        var json = Messages.Serialize(state);
        if (json != _reported || always)
        {
            _reported = json;
            _raise("wiki.changed", state);
        }
    }

    // without any address: the interface must not be able to open it either
    private void Refused() => _raise("wiki.refused", null);

    private static string Reason(string status) => status switch
    {
        "Disconnected" or "HostNameNotResolved" => "The wiki could not be reached. Check the internet connection.",
        "Timeout" => "The wiki did not answer in time.",
        _ when status.StartsWith("Certificate", StringComparison.Ordinal) =>
            "The connection to the wiki is not safe, so the page was not loaded.",
        _ => "The wiki could not be reached.",
    };

    private static bool SameAddress(string url, string? other) =>
        Uri.TryCreate(url, UriKind.Absolute, out var a)
        && Uri.TryCreate(other, UriKind.Absolute, out var b)
        && a.AbsoluteUri == b.AbsoluteUri;

    private static WikiArea Area(Request request) => new(
        Number(request, "x"),
        Number(request, "y"),
        Math.Max(0, Number(request, "width")),
        Math.Max(0, Number(request, "height")),
        request.Params.ValueKind == JsonValueKind.Object
            && request.Params.TryGetProperty("viewport", out var value)
            && value.ValueKind == JsonValueKind.Number
            && value.GetDouble() > 0
                ? value.GetDouble()
                : null);

    private static double Number(Request request, string name) =>
        request.Value(name) is { ValueKind: JsonValueKind.Number } value && double.IsFinite(value.GetDouble())
            ? value.GetDouble()
            : throw new ContractException($"\"{name}\" must be a number.");
}
