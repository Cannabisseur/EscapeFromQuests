namespace TarkovApp.App.Tests;

/// <summary>What happens to a page nobody can see.</summary>
public sealed class WikiRestTests
{
    private static Pane OnShow()
    {
        var pane = new Pane();
        pane.Show(Pane.A);
        pane.Load(Pane.A);
        Assert.True(pane.Surface.Visible);
        Assert.False(pane.Surface.Muted);
        Assert.False(pane.Surface.Asleep);
        pane.Surface.Rest.Clear();
        return pane;
    }

    [Fact]
    public void A_page_that_leaves_the_screen_is_muted_and_sleeps_and_comes_back_as_it_was()
    {
        var pane = OnShow();

        pane.Call("wiki.hide");
        Assert.Equal(["hide", "mute", "sleep"], pane.Surface.Rest); // off the screen before it is suspended

        pane.Surface.Rest.Clear();
        pane.Surface.Calls.Clear();
        pane.Show(Pane.A);
        Assert.Equal(["wake", "show", "unmute"], pane.Surface.Rest);
        Assert.Empty(pane.Surface.Loads); // the place in the page is kept
    }

    [Fact]
    public void A_page_left_before_it_arrived_is_muted_at_once_and_sleeps_once_it_is_there()
    {
        var pane = new Pane();
        pane.Show(Pane.A);
        var id = pane.Begin(Pane.A);

        pane.Call("wiki.hide");
        Assert.True(pane.Surface.Muted);
        Assert.False(pane.Surface.Asleep); // suspending now could keep it from ever arriving

        pane.Controller.ContentLoading(id, errorPage: false);
        Assert.False(pane.Surface.Asleep);
        pane.Controller.NavigationCompleted(id, success: true, 200, "Unknown");
        Assert.True(pane.Surface.Asleep);
        Assert.False(pane.Surface.Visible);

        pane.Show(Pane.A);
        Assert.False(pane.Surface.Asleep);
        Assert.False(pane.Surface.Muted);
        Assert.True(pane.Surface.Visible);
        Assert.Single(pane.Surface.Loads);
    }

    [Fact]
    public void Another_page_wakes_the_view_and_so_does_a_navigation_of_its_own()
    {
        var pane = OnShow();
        pane.Call("wiki.hide");

        pane.Show(Pane.B);
        Assert.False(pane.Surface.Asleep);
        pane.Load(Pane.B);
        Assert.True(pane.Surface.Visible);

        pane.Call("wiki.hide");
        Assert.True(pane.Surface.Asleep);
        var id = pane.Begin(Pane.B, user: true);
        Assert.False(pane.Surface.Asleep);
        pane.Controller.NavigationCompleted(id, success: true, 200, "Unknown");
        Assert.True(pane.Surface.Asleep);
    }

    [Fact]
    public void A_minimized_window_is_silent()
    {
        var pane = OnShow();

        pane.Controller.WindowMinimized(true);
        Assert.Equal(["mute"], pane.Surface.Rest); // not suspended: the view stays where the keyboard left it

        pane.Surface.Rest.Clear();
        pane.Controller.WindowMinimized(false);
        Assert.Equal(["unmute"], pane.Surface.Rest);

        pane.Call("wiki.hide");
        pane.Controller.WindowMinimized(true);
        pane.Surface.Rest.Clear();
        pane.Controller.WindowMinimized(false);
        Assert.Empty(pane.Surface.Rest); // a page left behind stays asleep and silent
    }

    [Fact]
    public void A_view_made_again_starts_awake()
    {
        var pane = OnShow();
        pane.Call("wiki.hide");
        pane.Controller.Stopped(viewGone: true);
        pane.Surface.Rest.Clear();

        pane.Show(Pane.A);
        pane.Load(Pane.A);

        Assert.True(pane.Surface.Visible);
        Assert.False(pane.Surface.Muted);
        Assert.DoesNotContain("sleep", pane.Surface.Rest);
    }
}
