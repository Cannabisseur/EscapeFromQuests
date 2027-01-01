using System.Text.Json;
using TarkovApp.Core;
using TarkovApp.Data;
using TarkovApp.TaskScreens;

namespace TarkovApp.App;

/// <summary>
/// Which trader a screenshot row belongs to, told by the picture at its start: it is compared with the
/// pictures seen beside quests whose trader the quest data gives. Nothing is downloaded for this.
/// </summary>
public sealed partial class CompanionApp
{
    private const string TraderPicturesKey = "traderPictures";

    /// <summary>Trader id to the likeness last seen, in base 64.</summary>
    private Dictionary<string, string> TraderPictures() => _store.GetSetting(TraderPicturesKey) is { } json
        ? JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? []
        : [];

    private void LearnTraderPictures(IReadOnlyList<TaskRow> rows, TarkovData data)
    {
        var known = TraderPictures();
        var learned = false;
        foreach (var row in rows)
        {
            // Only sure matches with quests of the data: a name given by hand may be on another trader's quest.
            if (row.Match == TextMatch.Matched
                && row.TraderPicture is { } picture
                && row.QuestId is { } id
                && data.Quests.Find(id) is { } quest)
            {
                known[quest.Trader.Id] = Convert.ToBase64String(picture);
                learned = true;
            }
        }

        if (learned)
        {
            _store.SetSetting(TraderPicturesKey, JsonSerializer.Serialize(known));
        }
    }

    /// <summary>
    /// The quests without a name that a row's name may belong to: those of the trader whose picture the
    /// row shows. When it is no picture seen so far, those of the traders not seen yet.
    /// </summary>
    private static IReadOnlyList<NameChoice> OfTheRowsTrader(
        IReadOnlyList<(NameChoice Choice, string TraderId)> unnamed,
        string? picture,
        IReadOnlyDictionary<string, string> known)
    {
        if (picture is null)
        {
            return [.. unnamed.Select(u => u.Choice)];
        }

        var shown = Convert.FromBase64String(picture);
        var traders = known
            .Where(k => TraderPicture.Alike(shown, Convert.FromBase64String(k.Value)))
            .Select(k => k.Key)
            .ToHashSet(StringComparer.Ordinal);
        return [.. unnamed
            .Where(u => traders.Count > 0 ? traders.Contains(u.TraderId) : !known.ContainsKey(u.TraderId))
            .Select(u => u.Choice)];
    }
}
