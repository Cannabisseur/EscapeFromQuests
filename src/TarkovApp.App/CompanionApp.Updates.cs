using TarkovApp.Core;

namespace TarkovApp.App;

// Updates of an installed package (docs\CONTRACT.md "Updates"): looked for at start and every few
// hours, downloaded in the background, installed only when the player says so, and never in a raid.
public sealed partial class CompanionApp
{
    private const int MaxNotesLength = 6000;

    // all guarded by _state
    private string _updatePhase = "off";
    private AvailableUpdate? _ready;
    private AvailableUpdate? _downloading;
    private int? _percent;
    private DateTimeOffset? _updateChecked;
    private string? _updateMessage;
    private UpdateState? _sentUpdate;
    private CancellationTokenSource? _updateCancel;
    private Task<bool> _updateWork = Task.FromResult(true); // the one check or download under way
    private bool _installing;
    private Task _updateClock = Task.CompletedTask;

    private void LoadUpdate()
    {
        if (_options.Updater is not { } updater)
        {
            return;
        }

        try
        {
            _ready = updater.Downloaded is { } waiting ? Cleaned(waiting) : null;
        }
        catch (Exception error)
        {
            Write($"update: {error.GetType().Name}: {error.Message}");
        }

        _updatePhase = _ready is null ? "idle" : "ready";
    }

    private void StartUpdates()
    {
        if (_options.Updater is not null)
        {
            _updateClock = Task.Run(UpdateClockAsync);
        }
    }

    private async Task StopUpdatesAsync()
    {
        await _updateClock.ConfigureAwait(false);
        Task work;
        lock (_state)
        {
            work = _updateWork;
        }

        await work.ConfigureAwait(false);
    }

    private async Task UpdateClockAsync()
    {
        try
        {
            var wait = _options.UpdateFirstCheck;
            while (true)
            {
                await Task.Delay(wait, _stop.Token).ConfigureAwait(false);
                // whether a raid is running has to be known before anything goes over the network
                await _logsRead.Task.WaitAsync(_stop.Token).ConfigureAwait(false);
                Task<bool>? started = null;
                lock (_state)
                {
                    if (_settings.AutoUpdate && !InRaid())
                    {
                        started = BeginUpdate();
                    }
                }

                wait = started is null ? _options.UpdatePollInterval
                    : await started.ConfigureAwait(false) ? _options.UpdateCheckInterval
                    : _options.UpdateCheckInterval / 8;
            }
        }
        catch (OperationCanceledException)
        {
            // closing
        }
    }

    // ---- requests

    private UpdateState CurrentUpdate()
    {
        lock (_state)
        {
            return UpdateNow();
        }
    }

    private UpdateState CheckForUpdate()
    {
        lock (_state)
        {
            if (_options.Updater is null)
            {
                return UpdateNow();
            }

            if (InRaid())
            {
                _updateMessage = "Updates wait until the raid is over.";
                RaiseUpdate();
            }
            else
            {
                _ = BeginUpdate();
            }

            return UpdateNow();
        }
    }

    private object? InstallUpdate()
    {
        LogFeed? logs;
        lock (_state)
        {
            logs = _logs;
        }

        logs?.Poll(); // a raid may have started this moment
        lock (_state)
        {
            if (InRaid())
            {
                throw new ContractException("You are in a raid. Install the update after it.");
            }

            if (_options.Updater is not { } updater || _ready is not { } update)
            {
                throw new ContractException("There is no update ready to install.");
            }

            if (_installing)
            {
                return null;
            }

            try
            {
                updater.InstallAfterExit(update);
            }
            catch (Exception error)
            {
                Write($"update: {error.GetType().Name}: {error.Message}");
                throw new ContractException("The update could not be started. The installed version stays as it is.");
            }

            _installing = true;
        }

        _options.Quit?.Invoke(); // closed as by hand: everything is saved on the way out
        return null;
    }

    // ---- check and download

    private bool InRaid() => _settings.ReadLogs && RaidTracker.Build(_events, Now).Current is not null;

    /// <summary>Starts a check, or gives the one under way. Call with _state held.</summary>
    private Task<bool> BeginUpdate()
    {
        if (!_updateWork.IsCompleted || _stop.IsCancellationRequested || _installing)
        {
            return _updateWork;
        }

        var updater = _options.Updater!;
        var cancel = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        _updateCancel = cancel;
        _updateMessage = null;
        if (_ready is null)
        {
            _updatePhase = "checking";
        }

        RaiseUpdate();
        return _updateWork = Task.Run(() => UpdateAsync(updater, cancel));
    }

    private async Task<bool> UpdateAsync(IPackageUpdater updater, CancellationTokenSource cancel)
    {
        var downloading = false;
        try
        {
            var found = await updater.FindAsync(cancel.Token).ConfigureAwait(false);
            lock (_state)
            {
                if (found is null || found.Version == _ready?.Version)
                {
                    EndUpdate(null);
                    return true;
                }

                _downloading = found = Cleaned(found);
                _percent = 0;
                _updatePhase = "downloading";
                RaiseUpdate();
            }

            downloading = true;
            cancel.Token.ThrowIfCancellationRequested();
            await updater.DownloadAsync(found, OnDownloaded, cancel.Token).ConfigureAwait(false);
            lock (_state)
            {
                _ready = found;
                EndUpdate(null);
            }

            return true;
        }
        catch (Exception) when (_stop.IsCancellationRequested)
        {
            return false;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            lock (_state)
            {
                EndUpdate("Downloading waits until the raid is over.");
            }

            return false;
        }
        catch (Exception error)
        {
            Write($"update: {error.GetType().Name}: {error.Message}");
            lock (_state)
            {
                EndUpdate(
                    downloading
                        ? "The update could not be downloaded, or did not pass its check. The installed version stays as it is."
                        : "Could not look for updates: the update source did not answer.",
                    failed: true);
            }

            return false;
        }
        finally
        {
            lock (_state)
            {
                _updateCancel = null;
            }

            cancel.Dispose();
        }
    }

    private void OnDownloaded(int percent)
    {
        lock (_state)
        {
            if (_downloading is not null && percent != _percent)
            {
                _percent = Math.Clamp(percent, 0, 100);
                RaiseUpdate();
            }
        }
    }

    // with _state held
    private void EndUpdate(string? message, bool failed = false)
    {
        _updateChecked = Now;
        _downloading = null;
        _percent = null;
        _updatePhase = _ready is not null ? "ready" : failed ? "failed" : "idle";
        _updateMessage = message;
        RaiseUpdate();
    }

    private UpdateState UpdateNow()
    {
        var newer = _downloading ?? _ready;
        return new UpdateState(
            _options.About.Version,
            _updatePhase,
            newer?.Version,
            newer?.Notes,
            _percent,
            _updateChecked,
            _updateMessage);
    }

    private void RaiseUpdate()
    {
        var update = UpdateNow();
        if (update != _sentUpdate)
        {
            _sentUpdate = update;
            Raise("update.changed", update);
        }
    }

    /// <summary>Release notes come from the internet: plain text, not endless, and with nothing hidden in it.</summary>
    private static AvailableUpdate Cleaned(AvailableUpdate update)
    {
        var notes = new string([.. (update.Notes ?? "").ReplaceLineEndings("\n").Where(c =>
            c is '\n' or '\t' || !(char.IsControl(c) || c is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069'))]).Trim();
        if (notes.Length > MaxNotesLength)
        {
            var end = char.IsHighSurrogate(notes[MaxNotesLength - 1]) ? MaxNotesLength - 1 : MaxNotesLength;
            notes = notes[..end] + "…";
        }

        return update with { Notes = notes.Length == 0 ? null : notes };
    }
}
