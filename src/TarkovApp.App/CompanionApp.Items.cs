using TarkovApp.Core;
using TarkovApp.Data;

namespace TarkovApp.App;

/// <summary>The contract's NeededItem: what is asked for, and what the player says they have of it.</summary>
public sealed record NeededItem(
    Item Item, int Need, int NeedFir, int Have, int HaveFir, IReadOnlyList<NeededSource> Sources);

/// <summary>The contract's NeededItems; <paramref name="Faction"/> is null while the logs have not shown it.</summary>
public sealed record NeededItems(
    IReadOnlyList<NeededItem> Items,
    IReadOnlyList<NeededChoice> Choices,
    IReadOnlyList<NeededItem> IntoRaid,
    IReadOnlyList<NeededItem> Keys,
    IReadOnlyList<NeededItem> Currency,
    string? Faction);

/// <summary>What the player says they have of an item; <paramref name="Have"/> leaves out found-in-raid ones.</summary>
public sealed record OwnedCount(int Have, int HaveFir);

/// <summary>The contract's MapBring: what to take to one map, and what is owned of it, by item id.</summary>
public sealed record MapBring(IReadOnlyList<BringLine> Lines, IReadOnlyDictionary<string, OwnedCount> Owned);

/// <summary>A station and its built level; <paramref name="MinLevel"/> is 1 for the stash, which everyone starts with.</summary>
public sealed record HideoutRow(string Id, string Name, string? ImageUrl, int Level, int MinLevel, int MaxLevel);

// The needed items and the hideout (docs\CONTRACT.md, "Needed items"). What is counted is decided in
// TarkovApp.Data (NeededBuilder); what the player owns and has built is stored per mode, apart from the logs.
public sealed partial class CompanionApp
{
    /// <summary>More than any stash holds, roubles included, and far from overflowing a sum.</summary>
    private const int MostOwned = 1_000_000_000;

    private sealed record Player(TarkovData Data, QuestLog Log, QuestView View, Stash Stash);

    private async Task<NeededItems> NeededAsync(Request request, CancellationToken cancellationToken)
    {
        var scope = request.Text("scope") switch
        {
            "active" => NeededScope.Active,
            "all" => NeededScope.All,
            _ => throw new ContractException("There is no such scope."),
        };

        return Needed(await PlayerAsync(cancellationToken).ConfigureAwait(false), scope);
    }

    private async Task<NeededItem> SetHaveAsync(Request request, CancellationToken cancellationToken)
    {
        var id = request.Text("id");
        var have = Count(request, "have");
        var haveFir = Count(request, "haveFir");
        var player = await PlayerAsync(cancellationToken).ConfigureAwait(false);
        var item = player.Data.Items.Find(id) ?? throw new ContractException("There is no such item.");

        lock (_state)
        {
            _store.SetOwnedItem(player.Log.Account, player.Log.Mode, id, have, haveFir, ChangeTime(player.Log, id));
            Raise("items.changed", null);
        }

        // The reply has no scope to go by, so it says what everything left would take of the item.
        var all = Needed(await PlayerAsync(cancellationToken).ConfigureAwait(false), NeededScope.All);
        return all.Items.Concat(all.IntoRaid).Concat(all.Keys).Concat(all.Currency).FirstOrDefault(n => n.Item.Id == id)
            ?? new NeededItem(player.Data.Items.Get(item.Id, 0), 0, 0, have, haveFir, []);
    }

    private async Task<MapBring> BringAsync(string map, CancellationToken cancellationToken)
    {
        var player = await PlayerAsync(cancellationToken).ConfigureAwait(false);
        var lines = player.View.Bring(map) ?? throw new ContractException("There is no such map.");
        var owned = lines.SelectMany(line => line.Items)
            .Select(item => item.Id)
            .Distinct(StringComparer.Ordinal)
            .Where(player.Stash.Items.ContainsKey)
            .ToDictionary(
                id => id,
                id => new OwnedCount(player.Stash.Items[id].Have, player.Stash.Items[id].HaveFir),
                StringComparer.Ordinal);
        return new MapBring(lines, owned);
    }

    private async Task<IReadOnlyList<HideoutRow>> HideoutAsync(CancellationToken cancellationToken) =>
        Hideout(await PlayerAsync(cancellationToken).ConfigureAwait(false));

    private async Task<IReadOnlyList<HideoutRow>> SetHideoutAsync(Request request, CancellationToken cancellationToken)
    {
        var id = request.Text("id");
        var level = request.NumberOrNull("level") ?? throw new ContractException("\"level\" must be a whole number.");
        var player = await PlayerAsync(cancellationToken).ConfigureAwait(false);
        var station = player.Data.Items.Hideout.FirstOrDefault(s => s.Id == id)
            ?? throw new ContractException("There is no such station.");
        if (level < station.StartLevel || level > MaxLevel(station))
        {
            throw new ContractException("That station has no such level.");
        }

        lock (_state)
        {
            _store.SetHideoutLevel(player.Log.Account, player.Log.Mode, id, level, ChangeTime(player.Log, id));
            Raise("items.changed", null);
        }

        return Hideout(await PlayerAsync(cancellationToken).ConfigureAwait(false));
    }

    /// <summary>The data and what is known about the player, at one moment.</summary>
    private async Task<Player> PlayerAsync(CancellationToken cancellationToken)
    {
        try
        {
            // the first answer should already say what the logs say
            await _logsRead.Task.WaitAsync(FirstReadWait, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // an items.changed follows when they are read
        }

        var data = await DataAsync(cancellationToken).ConfigureAwait(false);
        lock (_state)
        {
            var log = LogFor(data);
            var stash = Stash.For(_store.LoadOwned(), log.Mode, log.Account, log.ResetAt);
            return new Player(data, log, View(data), stash);
        }
    }

    private static NeededItems Needed(Player player, NeededScope scope)
    {
        var input = player.View.NeededInput(station => player.Stash.Hideout.TryGetValue(station, out var level) ? level : null);
        // a quest borrowed from another mode counts only for who has it, one probably gone or over only while active
        var quests = player.Data.Quests.All.Where(q =>
            (q.OtherMode is null || player.Log.Quests.ContainsKey(q.Id))
            && (!q.SetAside || player.Log.Quests.GetValueOrDefault(q.Id)?.Status == QuestStatus.Active));
        var lists = NeededBuilder.Build(quests, player.Data.Items.Hideout, input, scope);

        IReadOnlyList<NeededItem> WithOwned(IReadOnlyList<NeededRow> rows) =>
            [.. rows.Select(row =>
            {
                var owned = player.Stash.Items.GetValueOrDefault(row.Item.Id);
                return new NeededItem(row.Item, row.Need, row.NeedFir, owned.Have, owned.HaveFir, row.Sources);
            })];

        return new NeededItems(
            WithOwned(lists.Items), lists.Choices, WithOwned(lists.IntoRaid), WithOwned(lists.Keys),
            WithOwned(lists.Currency), input.Faction);
    }

    private static List<HideoutRow> Hideout(Player player) =>
        [.. player.Data.Items.Hideout.Select(station => new HideoutRow(
            station.Id,
            station.Name,
            station.ImageUrl,
            Math.Clamp(player.Stash.Hideout.GetValueOrDefault(station.Id, station.StartLevel), station.StartLevel, MaxLevel(station)),
            station.StartLevel,
            MaxLevel(station)))];

    private static int MaxLevel(HideoutStation station) =>
        Math.Max(station.StartLevel, station.Levels.Count == 0 ? 0 : station.Levels.Max(level => level.Level));

    private static int Count(Request request, string name) =>
        request.NumberOrNull(name) is { } count && count is >= 0 and <= MostOwned
            ? count
            : throw new ContractException($"\"{name}\" must be a whole number from 0 to {MostOwned}.");
}
