using TarkovApp.Data;

namespace TarkovApp.App;

public sealed partial class CompanionApp
{
    /// <summary>
    /// The wiki screen's requests, for a view the window provides. They must be handled on the thread
    /// of the view, in the order they arrive, so they do not go through <see cref="HandleAsync"/>.
    /// </summary>
    public WikiController CreateWiki(IWikiSurface surface) =>
        new(surface, QuestsAtWikiPage, Raise, Write, () => BlockWikiAds);

    /// <summary>
    /// The setting blockWikiAds was set. Raised on the thread that took the request; the view's owner
    /// passes it to <see cref="WikiController.AdSettingChanged"/> on the view's thread.
    /// </summary>
    public event Action? BlockWikiAdsSet;

    private bool BlockWikiAds
    {
        get
        {
            lock (_state)
            {
                return _settings.BlockWikiAds;
            }
        }
    }

    /// <summary>The quests of the current mode whose wiki page this address shows.</summary>
    private IReadOnlyList<string> QuestsAtWikiPage(string url)
    {
        if (WikiPolicy.PageTitle(url) is not { } title)
        {
            return [];
        }

        GameMode mode;
        lock (_state)
        {
            mode = _settings.GameMode;
        }

        if (_data.Current(mode) is not { } data)
        {
            return [];
        }

        return data.Quests.All
            .Where(q => string.Equals(WikiPolicy.PageTitle(q.WikiUrl), title, StringComparison.OrdinalIgnoreCase))
            .Select(q => q.Id)
            .ToList();
    }
}
