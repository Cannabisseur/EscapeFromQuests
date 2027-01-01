using TarkovApp.Core;

namespace TarkovApp.App;

/// <summary>
/// Reads one game folder's logs into the store: everything new at once in the background, then by
/// polling. Disposing it stops the reading and waits until it has stopped.
/// </summary>
internal sealed class LogFeed : IDisposable
{
    private readonly AppStore _store;
    private readonly LogReader _reader;
    private readonly TimeSpan _interval;
    private readonly Action<int, bool> _onRead;
    private readonly Action<Exception> _onError;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _gate = new();
    private LogWatcher? _watcher;

    /// <param name="onRead">After a read: the number of new events and whether a file could not be read.</param>
    public LogFeed(
        string gameFolder,
        AppStore store,
        LogReader reader,
        TimeSpan interval,
        Action<int, bool> onRead,
        Action<Exception> onError)
    {
        Folder = gameFolder;
        _store = store;
        _reader = reader;
        _interval = interval;
        _onRead = onRead;
        _onError = onError;
        FirstRead = Task.Run(Start);
    }

    public string Folder { get; }

    /// <summary>Done when what was in the logs at the start has been stored.</summary>
    public Task FirstRead { get; }

    /// <summary>Reads whatever is new, now.</summary>
    public void Poll()
    {
        LogWatcher? watcher;
        lock (_gate)
        {
            watcher = _watcher;
        }

        watcher?.Poll();
    }

    public void Dispose()
    {
        _stop.Cancel();
        FirstRead.Wait();
        LogWatcher? watcher;
        lock (_gate)
        {
            watcher = _watcher;
            _watcher = null;
        }

        watcher?.Dispose();
    }

    private void Start()
    {
        try
        {
            // one report for the whole history, not one per session
            var added = 0;
            var problems = false;
            foreach (var batch in _reader.ReadNew(Folder, _store.LoadPositions(), _stop.Token))
            {
                added += _store.Save(batch);
                problems |= batch.Problems.Count > 0;
            }

            _onRead(added, problems);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception error)
        {
            _onError(error);
        }

        try
        {
            lock (_gate)
            {
                if (!_stop.IsCancellationRequested)
                {
                    _watcher = _reader.Watch(
                        Folder,
                        _store.LoadPositions(),
                        batch => _onRead(_store.Save(batch), batch.Problems.Count > 0),
                        _interval,
                        _onError);
                }
            }
        }
        catch (Exception error)
        {
            _onError(error);
        }
    }
}
