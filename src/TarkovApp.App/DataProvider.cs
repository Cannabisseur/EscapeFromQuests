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
            work = [.. _slots.Values.Select(s => s.Work)];
        }

        await Task.WhenAll(work).ConfigureAwait(false);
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
            Update(slot, Load(mode), null);
            while (true)
            {
                try
                {
                    var report = await _client.RefreshAsync(mode, _stop.Token).ConfigureAwait(false);
                    foreach (var warning in report.Warnings)
                    {
                        _log($"data ({mode.ApiName()}): {warning}");
                    }

                    var fresh = report.Changed || Current(mode) is null ? Load(mode) : null;
                    Update(slot, fresh, WarningFor(report, fresh ?? Current(mode)));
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
            return _client.TryLoad(mode);
        }
        catch (Exception error)
        {
            _log($"data ({mode.ApiName()}): the copy on disk cannot be used: {error.GetType().Name}");
            return null;
        }
    }

    private void Update(Slot slot, TarkovData? data, string? warning)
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

        _changed();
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
        public readonly TaskCompletionSource FirstTry = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
