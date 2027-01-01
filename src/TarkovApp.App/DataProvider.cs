using System.Globalization;
using TarkovApp.Data;

namespace TarkovApp.App;

/// <summary>
/// The quest and map data of each game mode: the copy on disk first, then whatever the server has
/// newer. Each mode is loaded once per run, when it is first asked for.
/// </summary>
internal sealed class DataProvider : IAsyncDisposable
{
    private readonly TarkovDataClient _client;
    private readonly TimeSpan _retry;
    private readonly Action _changed;
    private readonly Action<string> _log;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _gate = new();
    private readonly Dictionary<GameMode, Slot> _slots = [];

    /// <param name="changed">Called on a background thread when a mode's data or warning changed.</param>
    public DataProvider(TarkovDataClient client, TimeSpan retry, Action changed, Action<string> log)
    {
        _client = client;
        _retry = retry;
        _changed = changed;
        _log = log;
    }

    public void Ensure(GameMode mode) => SlotOf(mode);

    public TarkovData? Current(GameMode mode)
    {
        lock (_gate)
        {
            return _slots.GetValueOrDefault(mode)?.Data;
        }
    }

    /// <summary>The data of either mode, for what both share, such as map names.</summary>
    public TarkovData? Any()
    {
        lock (_gate)
        {
            return _slots.Values.Select(s => s.Data).FirstOrDefault(d => d is not null);
        }
    }

    public string? Warning(GameMode mode)
    {
        lock (_gate)
        {
            return _slots.GetValueOrDefault(mode)?.Warning;
        }
    }

    /// <summary>
    /// The data, waiting for the first load or download. Null when that did not give any or takes
    /// longer than <paramref name="timeout"/>.
    /// </summary>
    public async Task<TarkovData?> WaitAsync(GameMode mode, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var slot = SlotOf(mode);
        if (slot is null)
        {
            return null;
        }

        if (Current(mode) is { } ready)
        {
            return ready;
        }

        try
        {
            await slot.FirstTry.Task.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // the caller says that the data is not there yet
        }

        return Current(mode);
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        Task[] work;
        lock (_gate)
        {
            work = [.. _slots.Values.SelectMany(s => new[] { s.Work, s.Borrowing })];
        }

        await Task.WhenAll(work).ConfigureAwait(false);
    }

    /// <summary>
    /// Quests the logs show that the mode's own list lacks are looked for in other modes' lists: in the copies
    /// on disk at once, and from the server only now and then. Cheap to call again and again.
    /// </summary>
    public void Borrow(GameMode mode, IReadOnlyCollection<string> ids, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_stop.IsCancellationRequested || ids.Count == 0
                || !_slots.TryGetValue(mode, out var slot) || slot.Data is null || !slot.Borrowing.IsCompleted
                || (slot.Wanted.IsSupersetOf(ids) && now < slot.NextCheck))
            {
                return;
            }

            var wanted = slot.Wanted = new HashSet<string>(ids, StringComparer.Ordinal);
            slot.Borrowing = Task.Run(() => BorrowAsync(mode, slot, wanted, now));
        }
    }

    /// <summary>Waits for the looking in other modes' lists that is under way. For tests.</summary>
    internal Task SettleAsync()
    {
        lock (_gate)
        {
            return Task.WhenAll(_slots.Values.Select(s => s.Borrowing));
        }
    }

    private async Task BorrowAsync(GameMode mode, Slot slot, IReadOnlyCollection<string> ids, DateTimeOffset now)
    {
        try
        {
            Reapply(mode, slot, ids, changed: false); // what is on disk shows at once
            var result = await _client.BorrowAsync(mode, ids, now, _stop.Token).ConfigureAwait(false);
            slot.NextCheck = result.NextCheck;
            if (result.Changed)
            {
                Reapply(mode, slot, ids, changed: true);
            }
        }
        catch (OperationCanceledException)
        {
            // closing
        }
        catch (Exception error)
        {
            _log($"data ({mode.ApiName()}): other modes' quests: {error.GetType().Name}: {error.Message}");
            slot.NextCheck = now.AddHours(1);
        }
    }

    // the data is put in place anew when it should borrow other quests than it does, or a borrowed list changed
    private void Reapply(GameMode mode, Slot slot, IReadOnlyCollection<string> ids, bool changed)
    {
        lock (slot.Loading)
        {
            var lent = Current(mode)?.Quests.All.Where(q => q.OtherMode is not null).Select(q => q.Id).ToHashSet() ?? [];
            if (_client.Lendable(mode, ids).SetEquals(lent) && !(changed && lent.Count > 0))
            {
                return;
            }

            if (Load(mode) is not { } data)
            {
                return;
            }

            Keep(slot, data, Warning(mode));
        }

        _changed();
    }

    private Slot? SlotOf(GameMode mode)
    {
        lock (_gate)
        {
            if (_slots.TryGetValue(mode, out var slot))
            {
                return slot;
            }

            if (_stop.IsCancellationRequested)
            {
                return null;
            }

            slot = _slots[mode] = new Slot();
            slot.Work = Task.Run(() => LoadAsync(mode, slot));
            return slot;
        }
    }

    private async Task LoadAsync(GameMode mode, Slot slot)
    {
        try
        {
            Reload(mode, slot, null);
            while (true)
            {
                try
                {
                    var report = await _client.RefreshAsync(mode, _stop.Token).ConfigureAwait(false);
                    foreach (var warning in report.Warnings)
                    {
                        _log($"data ({mode.ApiName()}): {warning}");
                    }

                    if (report.Changed || Current(mode) is null)
                    {
                        Reload(mode, slot, report);
                    }
                    else
                    {
                        Update(slot, null, WarningFor(report, Current(mode)));
                    }
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    _log($"data ({mode.ApiName()}): {error.GetType().Name}: {error.Message}");
                    Update(slot, null, WarningFor(null, Current(mode)));
                }

                slot.FirstTry.TrySetResult();
                if (Current(mode) is not null)
                {
                    return;
                }

                await Task.Delay(_retry, _stop.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // closing
        }
        finally
        {
            slot.FirstTry.TrySetResult();
        }
    }

    private TarkovData? Load(GameMode mode)
    {
        try
        {
            HashSet<string>? wanted;
            lock (_gate)
            {
                wanted = _slots.GetValueOrDefault(mode)?.Wanted;
            }

            return _client.TryLoad(mode, wanted);
        }
        catch (Exception error)
        {
            _log($"data ({mode.ApiName()}): the copy on disk cannot be used: {error.GetType().Name}");
            return null;
        }
    }

    // loading and putting in place go together, so that a slower load never undoes a newer one
    private void Reload(GameMode mode, Slot slot, RefreshReport? report)
    {
        lock (slot.Loading)
        {
            var fresh = Load(mode);
            Keep(slot, fresh, report is null ? null : WarningFor(report, fresh ?? Current(mode)));
        }

        _changed();
    }

    private void Update(Slot slot, TarkovData? data, string? warning)
    {
        Keep(slot, data, warning);
        _changed();
    }

    private void Keep(Slot slot, TarkovData? data, string? warning)
    {
        lock (_gate)
        {
            if (data is not null)
            {
                slot.Data = data;
            }

            slot.Warning = warning;
        }

        if (data is not null)
        {
            slot.FirstTry.TrySetResult();
        }
    }

    private static string? WarningFor(RefreshReport? report, TarkovData? data)
    {
        if (data is null)
        {
            return "Quest and map data could not be downloaded. Check the internet connection; the app keeps trying.";
        }

        if (report is { Complete: true })
        {
            return null;
        }

        var from = data.Updated is { } updated
            ? " of " + updated.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture)
            : "";
        return $"Quest and map data could not be updated; the copy{from} is in use.";
    }

    private sealed class Slot
    {
        public TarkovData? Data;
        public string? Warning;
        public Task Work = Task.CompletedTask;

        public readonly Lock Loading = new();

        // quests the logs show that the mode's list lacks, and the looking for them elsewhere
        public HashSet<string> Wanted = [];
        public DateTimeOffset NextCheck;
        public Task Borrowing = Task.CompletedTask;
        public readonly TaskCompletionSource FirstTry = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
