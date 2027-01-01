using System.Text.Json;
using TarkovApp.Core.Tests;
using TarkovApp.Data.Tests;

namespace TarkovApp.App.Tests;

/// <summary>Stands in for the second web view and remembers what it was told.</summary>
internal sealed class FakeSurface : IWikiSurface
{
    public List<string> Calls { get; } = [];

    /// <summary>Set to hold the start back; completes at once without it.</summary>
    public TaskCompletionSource? Gate { get; set; }

    public bool FailStart { get; set; }

    public bool Visible { get; private set; }

    public WikiArea? Area { get; private set; }

    public bool Muted { get; private set; }

    public bool Asleep { get; private set; }

    /// <summary>What the view was last told about the ad blocker's style sheet.</summary>
    public bool? HidesAds { get; private set; }

    /// <summary>... and what that was when it was asked to start.</summary>
    public bool? HidesAdsAtStart { get; private set; }

    /// <summary>What was shown, muted and put to sleep, in that order.</summary>
    public List<string> Rest { get; } = [];

    public async Task StartAsync()
    {
        HidesAdsAtStart = HidesAds;
        Calls.Add("start");
        if (Gate is { } gate)
        {
            await gate.Task;
        }

        if (FailStart)
        {
            throw new InvalidOperationException("no view");
        }
    }

    public void Navigate(string url) => Calls.Add("go " + url);

    public void Reload() => Calls.Add("reload");

    public void Back() => Calls.Add("back");

    public void Forward() => Calls.Add("forward");

    public void Place(WikiArea area)
    {
        Area = area;
        Calls.Add("place");
    }

    public void Show(bool visible)
    {
        Visible = visible;
        Calls.Add(visible ? "show" : "hide");
        Rest.Add(visible ? "show" : "hide");
    }

    public void Mute(bool muted)
    {
        Muted = muted;
        Rest.Add(muted ? "mute" : "unmute");
    }

    public void Sleep(bool asleep)
    {
        Asleep = asleep;
        Rest.Add(asleep ? "sleep" : "wake");
    }

    public void HideAdBoxes(bool hide) => HidesAds = hide;

    public IEnumerable<string> Loads => Calls.Where(c => c.StartsWith("go ", StringComparison.Ordinal));
}

/// <summary>A controller over a fake view, driven the way the interface and the web view drive it.</summary>
internal sealed class Pane
{
    public const string A = "https://escapefromtarkov.fandom.com/wiki/Delivery";
    public const string B = "https://escapefromtarkov.fandom.com/wiki/Hunter";

    private ulong _navigation;
    private int _requests;

    public Pane()
    {
        Controller = new WikiController(
            Surface,
            url => url == A ? ["quest-a"] : url == B ? ["quest-b"] : [],
            (name, data) => Events.Add((name, data is null ? default : JsonSerializer.SerializeToElement(data, data.GetType(), Messages.Json))),
            Log.Add,
            () => BlockAds);
    }

    /// <summary>The setting blockWikiAds, as the controller finds it.</summary>
    public bool BlockAds { get; set; } = true;

    public FakeSurface Surface { get; } = new();

    public WikiController Controller { get; }

    public List<(string Name, JsonElement Data)> Events { get; } = [];

    public List<string> Log { get; } = [];

    public JsonElement Last => Events.Last(e => e.Name == "wiki.changed").Data;

    public int Refusals => Events.Count(e => e.Name == "wiki.refused");

    public JsonElement Send(string method, object? parameters = null)
    {
        var reply = Controller.Handle(JsonSerializer.Serialize(new { id = ++_requests, method, @params = parameters ?? new { } }));
        using var document = JsonDocument.Parse(reply!);
        Assert.Equal(_requests, document.RootElement.GetProperty("id").GetInt32());
        return document.RootElement.Clone();
    }

    public void Call(string method, object? parameters = null) =>
        Assert.False(Send(method, parameters).TryGetProperty("error", out var error), $"{method}: {error}");

    public void Show(string url) => Call("wiki.show", new { url, x = 10, y = 20, width = 800, height = 600, viewport = 1280 });

    public void Go(string action) => Call("wiki.go", new { action });

    /// <summary>A navigation that reaches the view's own events, as the web view raises them.</summary>
    public ulong Begin(string url, bool user = false, bool redirected = false)
    {
        var id = redirected ? _navigation : ++_navigation;
        Assert.False(Controller.NavigationStarting(id, url, user, redirected), url);
        return id;
    }

    public void Arrive(ulong id, string url)
    {
        Controller.ContentLoading(id, errorPage: false);
        Controller.SourceChanged(url);
        Controller.NavigationCompleted(id, success: true, 200, "Unknown");
    }

    /// <summary>Loads and draws a page that was asked for.</summary>
    public void Load(string url, bool user = false) => Arrive(Begin(url, user), url);
}

public sealed class WikiControllerTests
{
    [Fact]
    public void The_view_is_made_only_when_a_page_is_first_asked_for()
    {
        var pane = new Pane();

        pane.Call("wiki.move", new { x = 1, y = 2, width = 3, height = 4 });
        pane.Call("wiki.hide");
        pane.Go("reload");
        pane.Go("back");
        Assert.Empty(pane.Surface.Calls);

        pane.Show(Pane.A);
        Assert.Equal(["start", "place", "go " + Pane.A], pane.Surface.Calls);
        Assert.Equal(new WikiArea(10, 20, 800, 600, 1280), pane.Surface.Area);
    }

    [Fact]
    public void The_view_is_seen_once_there_is_a_page_to_see()
    {
        var pane = new Pane();
        pane.Show(Pane.A);
        Assert.True(pane.Last.Flag("loading"));

        var id = pane.Begin(Pane.A);
        Assert.False(pane.Surface.Visible);
        pane.Controller.ContentLoading(id, errorPage: false);
        Assert.True(pane.Surface.Visible);

        pane.Controller.NavigationCompleted(id, success: true, 200, "Unknown");
        Assert.False(pane.Last.Flag("loading"));
        Assert.True(pane.Last.IsNull("error"));

        pane.Call("wiki.hide");
        Assert.False(pane.Surface.Visible);
    }

    [Fact]
    public async Task What_is_asked_while_the_view_starts_is_done_afterwards()
    {
        var pane = new Pane();
        pane.Surface.Gate = new TaskCompletionSource();

        pane.Show(Pane.A);
        pane.Call("wiki.move", new { x = 5, y = 6, width = 7, height = 8 });
        pane.Show(Pane.B);
        pane.Call("wiki.hide");
        Assert.Equal(["start"], pane.Surface.Calls); // one view only

        pane.Surface.Gate.SetResult();
        await pane.Controller.Starting;

        Assert.Equal(["start", "place", "go " + Pane.B], pane.Surface.Calls);
        pane.Load(Pane.B);
        Assert.False(pane.Surface.Visible); // hidden meanwhile
    }

    [Fact]
    public void Showing_the_page_that_is_there_does_not_load_it_again()
    {
        var pane = new Pane();
        pane.Show(Pane.A);
        pane.Load(Pane.A);
        pane.Call("wiki.hide");
        pane.Surface.Calls.Clear();

        pane.Show(Pane.A);
        Assert.Equal(["place", "show"], pane.Surface.Calls);
        Assert.Equal(Pane.A, pane.Last.Text("url"));

        pane.Show(Pane.B);
        Assert.Equal(["go " + Pane.B], pane.Surface.Loads);
    }

    [Fact]
    public void The_same_page_written_differently_is_not_loaded_again()
    {
        var pane = new Pane();
        pane.Show("https://escapefromtarkov.fandom.com/wiki/What%E2%80%99s_up");
        pane.Surface.Calls.Clear();

        pane.Show("https://ESCAPEFROMTARKOV.fandom.com:443/wiki/What’s_up");

        Assert.Empty(pane.Surface.Loads);
    }

    [Theory]
    [InlineData("https://example.test/")]
    [InlineData("http://escapefromtarkov.fandom.com/wiki/Delivery")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://tarkov-companion.example/index.html")]
    public void Only_wiki_pages_can_be_asked_for(string url)
    {
        var pane = new Pane();

        var reply = pane.Send("wiki.show", new { url, x = 0, y = 0, width = 10, height = 10 });

        Assert.Equal("That is not a page of the wiki.", reply.GetProperty("error").GetProperty("message").GetString());
        Assert.Empty(pane.Surface.Calls);
    }

    [Theory]
    [InlineData("browser")]
    [InlineData("home")]
    public void The_view_only_goes_back_forward_or_reloads(string action)
    {
        var pane = new Pane();
        pane.Show(Pane.A);
        pane.Load(Pane.A);
        pane.Surface.Calls.Clear();

        var reply = pane.Send("wiki.go", new { action });

        Assert.True(reply.TryGetProperty("error", out _));
        Assert.Empty(pane.Surface.Calls);
    }

    [Fact]
    public void Back_and_forward_work_when_there_is_somewhere_to_go()
    {
        var pane = new Pane();
        pane.Show(Pane.A);
        pane.Load(Pane.A);
        pane.Surface.Calls.Clear();

        pane.Go("back");
        pane.Go("forward");
        Assert.Empty(pane.Surface.Calls);

        pane.Controller.HistoryChanged(canGoBack: true, canGoForward: true);
        Assert.True(pane.Last.Flag("canGoBack"));
        pane.Go("back");
        pane.Go("forward");
        pane.Go("reload");
        Assert.Equal(["back", "forward", "reload"], pane.Surface.Calls);
    }

    public static TheoryData<string> Outside => new()
    {
        "https://example.test/page?secret=1",
        "https://www.fandom.com/terms-of-use",
        "https://escapefromtarkov.gamepedia.com/Delivery",
        "steam://run/1",
        "mailto:someone@example.test",
    };

    [Theory]
    [MemberData(nameof(Outside))]
    public void An_address_outside_the_wiki_is_not_opened_anywhere(string address)
    {
        var pane = new Pane();
        pane.Show(Pane.A);
        pane.Load(Pane.A);
        pane.Surface.Calls.Clear();

        Assert.True(pane.Controller.NavigationStarting(9, address, userInitiated: true, redirected: false));
        pane.Controller.NavigationCompleted(9, success: false, 0, "OperationCanceled");
        pane.Controller.NewWindow(address, userInitiated: true);

        // the view is told nothing, the interface hears no address, and the page stays
        Assert.Empty(pane.Surface.Calls);
        Assert.Equal(2, pane.Refusals);
        Assert.All(pane.Events.Where(e => e.Name == "wiki.refused"), e => Assert.Equal(JsonValueKind.Undefined, e.Data.ValueKind));
        Assert.DoesNotContain(pane.Events, e => e.Data.ValueKind != JsonValueKind.Undefined && e.Data.GetRawText().Contains(address));
        Assert.Equal(Pane.A, pane.Last.Text("url"));
        Assert.True(pane.Last.IsNull("error"));
        Assert.True(pane.Surface.Visible);
    }

    [Fact]
    public void A_refused_address_is_answered_inside_the_app_as_well()
    {
        var pane = new Pane();
        pane.Show(Pane.A);
        pane.Load(Pane.A);

        // cancelling does not stop the request, so the view asks once more before it sends it
        Assert.True(pane.Controller.NavigationStarting(7, "https://example.test/away#part", userInitiated: true, redirected: false));
        Assert.True(pane.Controller.StopsRequest("https://example.test/away"));
        Assert.False(pane.Controller.StopsRequest("https://example.test/away"));
        Assert.False(pane.Controller.StopsRequest("https://example.test/frame")); // what a page embeds

        Assert.True(pane.Controller.NavigationStarting(8, "http://escapefromtarkov.fandom.com/wiki/Old", userInitiated: true, redirected: false));
        Assert.True(pane.Controller.StopsRequest("http://escapefromtarkov.fandom.com/wiki/Old"));

        pane.Begin(Pane.B, user: true);
        Assert.False(pane.Controller.StopsRequest(Pane.B));
    }

    [Fact]
    public void A_refused_redirect_leaves_the_address_of_the_page_on_show()
    {
        var pane = new Pane();
        pane.Show(Pane.A);
        pane.Load(Pane.A);
        var id = pane.Begin(Pane.B, user: true);

        Assert.True(pane.Controller.NavigationStarting(id, "https://example.test/", userInitiated: true, redirected: true));
        pane.Controller.NavigationCompleted(id, success: false, 0, "OperationCanceled");

        Assert.True(pane.Controller.StopsRequest("https://example.test/"));
        Assert.Equal(Pane.A, pane.Last.Text("url"));
        Assert.False(pane.Last.Flag("loading"));
        Assert.Equal(1, pane.Refusals);
        Assert.True(pane.Surface.Visible);
    }

    [Fact]
    public void A_download_the_view_names_after_its_navigation_ended_leaves_the_page()
    {
        var pane = new Pane();
        pane.Show(Pane.A);
        pane.Load(Pane.A);
        pane.Surface.Calls.Clear();

        // the order the real view uses
        var id = pane.Begin("https://escapefromtarkov.fandom.com/wiki/File", user: true);
        pane.Controller.NavigationCompleted(id, success: false, 0, "ConnectionAborted");
        pane.Controller.Download();

        Assert.Empty(pane.Surface.Calls);
        Assert.True(pane.Surface.Visible);
        Assert.True(pane.Last.IsNull("error"));
        Assert.Equal(Pane.A, pane.Last.Text("url"));
    }

    [Fact]
    public void Links_within_the_wiki_stay_in_the_view()
    {
        var pane = new Pane();
        pane.Show(Pane.A);
        pane.Load(Pane.A);
        pane.Surface.Calls.Clear();

        Assert.False(pane.Controller.NavigationStarting(7, Pane.B, userInitiated: true, redirected: false));
        pane.Controller.NewWindow(Pane.B, userInitiated: true);
        pane.Controller.NewWindow(Pane.A, userInitiated: false); // a pop-up
        Assert.True(pane.Controller.NavigationStarting(8, "http://escapefromtarkov.fandom.com/wiki/Old", userInitiated: true, redirected: false));

        Assert.Equal(["go " + Pane.B, "go https://escapefromtarkov.fandom.com/wiki/Old"], pane.Surface.Loads);
        Assert.Equal(0, pane.Refusals);
    }

    [Fact]
    public void Scripts_and_downloads_do_not_disturb_the_page()
    {
        var pane = new Pane();
        pane.Show(Pane.A);
        pane.Load(Pane.A);

        Assert.True(pane.Controller.NavigationStarting(5, "https://example.test/", userInitiated: false, redirected: false));
        pane.Controller.ExternalScheme(userInitiated: false);
        var id = pane.Begin("https://escapefromtarkov.fandom.com/wiki/File", user: true);
        pane.Controller.Download();
        pane.Controller.NavigationCompleted(id, success: false, 0, "ConnectionAborted");

        Assert.Equal(0, pane.Refusals);
        Assert.True(pane.Last.IsNull("error"));
        Assert.True(pane.Surface.Visible);
        pane.Controller.ExternalScheme(userInitiated: true);
        Assert.Equal(1, pane.Refusals);
    }

    [Theory]
    [InlineData(403)]
    [InlineData(503)]
    [InlineData(404)]
    public void An_error_or_challenge_page_is_left_as_it_is(int status)
    {
        var pane = new Pane();
        pane.Show(Pane.A);
        var id = pane.Begin(Pane.A);
        pane.Controller.ContentLoading(id, errorPage: false);

        pane.Controller.NavigationCompleted(id, success: false, status, "Unknown");

        Assert.True(pane.Surface.Visible);
        Assert.Contains($"HTTP {status}", pane.Last.Text("error"));

        pane.Go("reload");
        Assert.Equal("reload", pane.Surface.Calls[^1]);
        var again = pane.Begin(Pane.A);
        Assert.True(pane.Last.IsNull("error"));
        pane.Arrive(again, Pane.A);
        Assert.True(pane.Last.IsNull("error"));
    }

    [Fact]
    public void A_page_that_does_not_arrive_hides_the_view_and_can_be_tried_again()
    {
        var pane = new Pane();
        pane.Show(Pane.A);
        pane.Load(Pane.A);
        pane.Show(Pane.B);
        var id = pane.Begin(Pane.B);

        pane.Controller.ContentLoading(id, errorPage: true);
        pane.Controller.NavigationCompleted(id, success: false, 0, "HostNameNotResolved");

        Assert.False(pane.Surface.Visible);
        Assert.Contains("internet", pane.Last.Text("error"));
        pane.Call("wiki.move", new { x = 0, y = 0, width = 1, height = 1 });
        Assert.False(pane.Surface.Visible);

        pane.Surface.Calls.Clear();
        pane.Go("reload");
        Assert.Equal(["go " + Pane.B], pane.Surface.Calls);
        Assert.True(pane.Last.IsNull("error"));
        Assert.False(pane.Surface.Visible);
        pane.Load(Pane.B);
        Assert.True(pane.Surface.Visible);
    }

    [Fact]
    public void Showing_a_page_that_failed_tries_it_again()
    {
        var pane = new Pane();
        pane.Show(Pane.A);
        var id = pane.Begin(Pane.A);
        pane.Controller.NavigationCompleted(id, success: false, 0, "CannotConnect");
        pane.Surface.Calls.Clear();

        pane.Show(Pane.A);

        Assert.Equal(["go " + Pane.A], pane.Surface.Loads);
    }

    [Fact]
    public void A_page_that_redirects_out_of_the_wiki_says_so()
    {
        var pane = new Pane();
        pane.Show(Pane.A);
        var id = pane.Begin(Pane.A);

        Assert.True(pane.Controller.NavigationStarting(id, "https://example.test/moved", userInitiated: false, redirected: true));
        pane.Controller.NavigationCompleted(id, success: false, 0, "OperationCanceled");

        Assert.False(pane.Last.Flag("loading"));
        Assert.Contains("not opened", pane.Last.Text("error"));
        Assert.False(pane.Surface.Visible);
    }

    [Fact]
    public void A_stopped_or_overtaken_navigation_changes_nothing()
    {
        var pane = new Pane();
        pane.Show(Pane.A);
        var first = pane.Begin(Pane.A);
        var second = pane.Begin(Pane.B, user: true);
        pane.Controller.NavigationCompleted(first, success: false, 0, "ConnectionAborted");
        Assert.True(pane.Last.IsNull("error"));
        Assert.True(pane.Last.Flag("loading"));

        pane.Controller.NavigationCompleted(second, success: false, 0, "OperationCanceled");
        Assert.True(pane.Last.IsNull("error"));
        Assert.False(pane.Last.Flag("loading"));
    }

    [Fact]
    public void Quests_are_named_when_the_view_moves_by_itself_only()
    {
        var pane = new Pane();
        pane.Show(Pane.A);
        pane.Load(Pane.A);
        Assert.Empty(pane.Last.List("questIds"));

        // the wiki renames the address of a page that moved; that is still the page asked for
        pane.Controller.SourceChanged(Pane.B);
        Assert.Empty(pane.Last.List("questIds"));

        // a link
        pane.Load(Pane.B, user: true);
        Assert.Equal(["quest-b"], pane.Last.Texts("questIds"));

        // back
        pane.Load(Pane.A);
        Assert.Equal(["quest-a"], pane.Last.Texts("questIds"));

        // and a new request of the interface
        pane.Show(Pane.B);
        pane.Load(Pane.B);
        Assert.Empty(pane.Last.List("questIds"));
    }

    [Fact]
    public async Task A_page_asked_for_is_not_reported_as_followed_while_the_view_starts()
    {
        var pane = new Pane();
        pane.Surface.Gate = new TaskCompletionSource();

        pane.Show(Pane.A);
        Assert.Empty(pane.Last.List("questIds"));

        pane.Surface.Gate.SetResult();
        await pane.Controller.Starting;
        pane.Load(Pane.A);
        Assert.All(pane.Events, e => Assert.Empty(e.Data.List("questIds")));
    }

    [Fact]
    public void Reload_before_anything_arrived_asks_for_the_page_again()
    {
        var pane = new Pane();
        pane.Show(Pane.A);
        pane.Surface.Calls.Clear();

        pane.Go("reload");

        Assert.Equal(["go " + Pane.A], pane.Surface.Calls);
    }

    [Fact]
    public void A_view_that_cannot_start_says_so_and_is_tried_again()
    {
        var pane = new Pane();
        pane.Surface.FailStart = true;

        pane.Show(Pane.A);
        Assert.Equal("The wiki view could not be started.", pane.Last.Text("error"));
        Assert.Single(pane.Log);

        pane.Surface.FailStart = false;
        pane.Go("reload");
        Assert.Equal(["start", "start", "place", "go " + Pane.A], pane.Surface.Calls);
    }

    [Fact]
    public void A_view_that_is_gone_is_made_again()
    {
        var pane = new Pane();
        pane.Show(Pane.A);
        pane.Load(Pane.A);

        pane.Controller.Stopped(viewGone: true);
        Assert.Contains("stopped", pane.Last.Text("error"));
        Assert.False(pane.Surface.Visible);
        pane.Surface.Calls.Clear();

        pane.Show(Pane.A);
        Assert.Equal(["start", "place", "go " + Pane.A], pane.Surface.Calls);
    }

    [Fact]
    public void A_stopped_page_can_be_reloaded()
    {
        var pane = new Pane();
        pane.Show(Pane.A);
        pane.Load(Pane.A);

        pane.Controller.Stopped(viewGone: false);
        Assert.False(pane.Surface.Visible);
        pane.Surface.Calls.Clear();
        pane.Go("reload");

        Assert.Equal(["go " + Pane.A], pane.Surface.Calls);
        pane.Load(Pane.A);
        Assert.True(pane.Surface.Visible);
    }

    [Theory]
    [InlineData("""{"id":1,"method":"quests.list"}""")]
    [InlineData("""{"id":1,"method":"wikix"}""")]
    [InlineData("""{"method":"wiki.hide"}""")]
    [InlineData("nonsense")]
    public void Other_messages_are_left_to_the_service(string message) => Assert.Null(new Pane().Controller.Handle(message));

    [Theory]
    [InlineData("""{"url":"https://escapefromtarkov.fandom.com/wiki/A","x":0,"y":0,"width":"10","height":10}""")]
    [InlineData("""{"url":"https://escapefromtarkov.fandom.com/wiki/A","x":0,"y":0,"width":10}""")]
    [InlineData("""{"x":0,"y":0,"width":10,"height":10}""")]
    public void A_request_with_something_missing_is_an_error(string parameters)
    {
        var pane = new Pane();

        var reply = pane.Controller.Handle($$"""{"id":1,"method":"wiki.show","params":{{parameters}}}""");

        Assert.Contains("error", reply);
        Assert.Empty(pane.Surface.Calls);
    }

    [Fact]
    public void The_windows_code_for_the_view_can_start_no_program()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "EscapeFromQuests.slnx")))
        {
            folder = folder.Parent;
        }

        var code = File.ReadAllText(Path.Combine(folder!.FullName, "src", "TarkovApp.Shell", "WikiPane.cs"));

        Assert.DoesNotContain("Process.Start", code);
        Assert.DoesNotContain("ShellExecute", code);
        Assert.DoesNotContain("OpenInBrowser", code);
        Assert.DoesNotContain("ExecuteScript", code);
        // one script only: the ad blocker's, which adds its style sheet (WikiAds) and has no way to the app
        var added = System.Text.RegularExpressions.Regex.Matches(code, @"AddScriptToExecuteOnDocumentCreated\w*\(([^)]*)\)");
        Assert.Equal("WikiAds.PageScript", Assert.Single(added.Cast<System.Text.RegularExpressions.Match>()).Groups[1].Value);
        Assert.Contains("IsWebMessageEnabled = false", code);
        Assert.DoesNotContain("SetVirtualHostNameToFolderMapping", code);
        Assert.DoesNotContain("WebMessageReceived", code);

        // and it still answers the request of a refused address itself
        Assert.Contains("_controller.StopsRequest(e.Request.Uri)", code);
        Assert.Contains("EnableTrackingPrevention = false", code); // only our own list is blocked (WikiAds)
    }
}

/// <summary>The wiki screen's parts of the service: unlocks, and the quests of a wiki page.</summary>
public sealed class WikiServiceTests
{
    private const string Root = "bbbbbbbbbbbbbbbbbbbbbbb1";
    private const string Next = "bbbbbbbbbbbbbbbbbbbbbbb2"; // needs Root finished
    private const string Fail = "bbbbbbbbbbbbbbbbbbbbbbb3"; // needs Root failed
    private const string Usec = "bbbbbbbbbbbbbbbbbbbbbbb4"; // USEC, needs Root
    private const string Bear = "bbbbbbbbbbbbbbbbbbbbbbb5"; // BEAR, needs Root
    private const string Own = "bbbbbbbbbbbbbbbbbbbbbbb6"; // a BEAR quest that shows the faction
    private const string Twin = "bbbbbbbbbbbbbbbbbbbbbbb7"; // shares the page of Next

    private static readonly (string Id, string Name, string Faction, string Page, (string Task, string Status)[] Needs)[] Tasks =
    [
        (Root, "Root", "Any", "Root", []),
        (Next, "Next", "Any", "Shared_Page%3F", [(Root, "complete"), (Root, "active")]),
        (Fail, "After failing", "Any", "Fail", [(Root, "failed")]),
        (Usec, "Usec only", "USEC", "Usec", [(Root, "complete")]),
        (Bear, "Bear only", "BEAR", "Bear", [(Root, "complete")]),
        (Own, "Own", "BEAR", "Own", []),
        (Twin, "Twin", "Any", "Shared_Page%3F", []),
    ];

    private static FakeServer Server()
    {
        var server = FakeData.Server();
        var tasks = Tasks.ToDictionary(t => t.Id, t => (object)new
        {
            id = t.Id,
            name = t.Id + " name",
            trader = Ids.Trader,
            wikiLink = "https://escapefromtarkov.fandom.com/wiki/" + t.Page,
            factionName = t.Faction,
            taskRequirements = t.Needs.Select(n => new { task = n.Task, status = new[] { n.Status } }),
            traderRequirements = Array.Empty<object>(),
            objectives = Array.Empty<object>(),
            startRewards = new { },
            finishRewards = new { },
        });
        server.Serve(
            "https://json.tarkov.dev/pve/tasks",
            JsonSerializer.Serialize(new { data = new { tasks, questItems = new { }, achievements = new { } } }),
            "W/\"chain\"");
        server.Serve(
            "https://json.tarkov.dev/pve/tasks_en",
            JsonSerializer.Serialize(new { data = Tasks.ToDictionary(t => t.Id + " name", t => t.Name) }),
            "W/\"chain-en\"");
        return server;
    }

    private static async Task<TestApp> StartAsync(Action<FakeGame>? logs = null)
    {
        var app = new TestApp { Server = Server() };
        logs?.Invoke(app.Game);
        await app.RestartAsync();
        return app;
    }

    private static async Task<List<string?>> UnlocksAsync(TestApp app, string id) =>
        (await app.CallAsync("quests.get", new { id })).List("unlocks").Select(u => u.Text("name")).ToList();

    [Fact]
    public async Task A_quest_unlocks_the_quests_that_need_it()
    {
        await using var app = await StartAsync();

        // once each, whatever they ask of it, in the order of their names
        Assert.Equal(["After failing", "Bear only", "Next", "Usec only"], await UnlocksAsync(app, Root));
        var first = (await app.CallAsync("quests.get", new { id = Root })).List("unlocks")[0];
        Assert.Equal(Fail, first.Text("id"));
        Assert.Empty(await UnlocksAsync(app, Next));
    }

    [Fact]
    public async Task The_other_factions_followers_are_left_out()
    {
        await using var app = await StartAsync(game => Scenario.Menu(game).Started("12:10:00", Own));

        Assert.Equal(["After failing", "Bear only", "Next"], await UnlocksAsync(app, Root));
    }

    [Fact]
    public async Task A_quest_only_the_logs_know_unlocks_nothing()
    {
        await using var app = await StartAsync(game => Scenario.Menu(game).Started("12:10:00", Q.Unknown));

        Assert.Empty(await UnlocksAsync(app, Q.Unknown));
    }

    [Fact]
    public async Task A_wiki_page_reached_by_a_link_names_its_quests()
    {
        await using var app = await StartAsync();
        var wiki = app.App.CreateWiki(new FakeSurface());
        wiki.Handle("""{"id":1,"method":"wiki.show","params":{"url":"https://escapefromtarkov.fandom.com/wiki/Root","x":0,"y":0,"width":9,"height":9}}""");

        // followed from the page, written differently than in the data
        Assert.False(wiki.NavigationStarting(1, "https://escapefromtarkov.fandom.com/wiki/shared page%3f#Guide", true, false));
        var changed = app.Events("wiki.changed")[^1];
        Assert.Equal([Next, Twin], changed.Texts("questIds").Order());

        Assert.False(wiki.NavigationStarting(2, "https://escapefromtarkov.fandom.com/wiki/Nobody", true, false));
        Assert.Empty(app.Events("wiki.changed")[^1].List("questIds"));
    }
}
