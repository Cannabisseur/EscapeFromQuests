namespace TarkovApp.Core;

/// <summary>
/// Polls the newest log sessions. Polling, because a file system watcher reports files that the game
/// holds open late or not at all.
/// </summary>
public sealed class LogWatcher : IDisposable
{
    private readonly LogReader _reader;
    private readonly string _gameFolder;
    private readonly Dictionary<string, long> _positions;
    private readonly Action<LogBatch> _onBatch;
    private readonly Action<Exception>? _onError;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _gate = new();
    private DateTime? _newest;
    private Task? _loop;

    internal LogWatcher(
        LogReader reader,
        string gameFolder,
        IReadOnlyDictionary<string, long> positions,
        Action<LogBatch> onBatch,
        Action<Exception>? onError)
    {
        _reader = reader;
        _gameFolder = gameFolder;
        _positions = new Dictionary<string, long>(positions, StringComparer.Ordinal);
        _onBatch = onBatch;
        _onError = onError;
    }

    /// <summary>
    /// Reads whatever is new, now. Call it before placing a screenshot, so the raid state is current.
    /// </summary>
    public void Poll()
    {
        lock (_gate)
        {
            var folder = _stop.IsCancellationRequested ? null : LogFolders.Find(_gameFolder);
            if (folder is null)
            {
                return;
            }

            var sessions = LogFolders.Sessions(folder);
            // from the newest one seen last time: when a new folder appears, the old one is drained first
            foreach (var batch in _reader.Read(sessions, _positions, _newest, _stop.Token))
            {
                _onBatch(batch);
                foreach (var (file, position) in batch.Positions)
                {
                    _positions[file] = position;
                }
            }

            if (sessions.Count > 0)
            {
                _newest = sessions[^1].Start;
            }
        }
    }

    internal void Start(TimeSpan interval) => _loop = Task.Run(() => RunAsync(interval));

    public void Dispose()
    {
        _stop.Cancel();
        // the callback runs under the gate: waiting there would wait for itself
        if (!_gate.IsHeldByCurrentThread)
        {
            _loop?.Wait(TimeSpan.FromSeconds(10));
        }
    }

    private async Task RunAsync(TimeSpan interval)
    {
        using var timer = new PeriodicTimer(interval);
        try
        {
            do
            {
                try
                {
                    Poll();
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    _onError?.Invoke(error);
                }
            }
            while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            // disposed
        }
    }
}
