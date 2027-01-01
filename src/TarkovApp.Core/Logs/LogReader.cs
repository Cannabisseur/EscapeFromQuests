namespace TarkovApp.Core;

public sealed class LogReaderOptions
{
    /// <summary>Zone of log times that carry no offset (every log since game version 1.0).</summary>
    public TimeZoneInfo TimeZone { get; init; } = TimeZoneInfo.Local;

    /// <summary>Salt for the hashed account, profile and server ids; <see cref="AppStore.IdSalt"/>.</summary>
    public byte[] IdSalt { get; init; } = [];
}

/// <summary>What one read of one log session found.</summary>
/// <param name="Session">Session folder name.</param>
/// <param name="Events">New events. Keys repeat when both log channels carry a message.</param>
/// <param name="Positions">How far each file that was read is now done, by "session/file".</param>
/// <param name="SkippedRecords">Records that looked relevant but could not be understood.</param>
/// <param name="Problems">Files that could not be read this time (names only).</param>
public sealed record LogBatch(
    string Session,
    IReadOnlyList<GameEvent> Events,
    IReadOnlyDictionary<string, long> Positions,
    int SkippedRecords,
    IReadOnlyList<string> Problems);

/// <summary>
/// Reads the game's log folders. Read only: files are opened shared, so a running game is not disturbed.
/// </summary>
public sealed class LogReader
{
    private readonly TimeZoneInfo _zone;
    private readonly IdHasher _hasher;

    public LogReader(LogReaderOptions? options = null)
    {
        options ??= new LogReaderOptions();
        _zone = options.TimeZone;
        _hasher = new IdHasher(options.IdSalt);
    }

    /// <summary>Every event in the logs, without duplicates, oldest first.</summary>
    public IReadOnlyList<GameEvent> ReadAll(string gameFolder, CancellationToken cancellationToken = default)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var all = new List<GameEvent>();
        foreach (var batch in ReadNew(gameFolder, new Dictionary<string, long>(), cancellationToken))
        {
            all.AddRange(batch.Events.Where(e => keys.Add(e.Key)));
        }

        return [.. all.OrderBy(e => e.Time)];
    }

    /// <summary>
    /// What was written since the saved <paramref name="positions"/>, one batch per session, oldest first.
    /// Save a batch's events and positions together.
    /// </summary>
    public IEnumerable<LogBatch> ReadNew(
        string gameFolder,
        IReadOnlyDictionary<string, long> positions,
        CancellationToken cancellationToken = default)
    {
        var folder = LogFolders.Find(gameFolder);
        return folder is null ? [] : Read(LogFolders.Sessions(folder), positions, null, cancellationToken);
    }

    /// <summary>
    /// Follows the logs: reads what is new at once and then every <paramref name="interval"/>.
    /// <paramref name="onBatch"/> runs on a background thread; positions advance only when it returns.
    /// </summary>
    public LogWatcher Watch(
        string gameFolder,
        IReadOnlyDictionary<string, long> positions,
        Action<LogBatch> onBatch,
        TimeSpan? interval = null,
        Action<Exception>? onError = null)
    {
        var watcher = new LogWatcher(this, gameFolder, positions, onBatch, onError);
        watcher.Start(interval ?? TimeSpan.FromSeconds(1));
        return watcher;
    }

    internal IEnumerable<LogBatch> Read(
        List<LogSession> sessions,
        IReadOnlyDictionary<string, long> positions,
        DateTime? from,
        CancellationToken cancellationToken)
    {
        for (var i = 0; i < sessions.Count; i++)
        {
            if (from is not null && sessions[i].Start < from)
            {
                continue;
            }

            // only the newest session can still grow
            var batch = ReadSession(sessions[i], positions, i < sessions.Count - 1, cancellationToken);
            if (batch is not null)
            {
                yield return batch;
            }
        }
    }

    private LogBatch? ReadSession(
        LogSession session,
        IReadOnlyDictionary<string, long> positions,
        bool final,
        CancellationToken cancellationToken)
    {
        var events = new List<GameEvent>();
        var done = new Dictionary<string, long>(StringComparer.Ordinal);
        var problems = new List<string>();
        var skipped = 0;
        foreach (var file in LogFolders.Files(session))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var key = session.Name + "/" + file.Name;
            var known = positions.TryGetValue(key, out var position);
            if (final && known && position == file.ListedLength)
            {
                continue;
            }

            try
            {
                using var stream = new FileStream(
                    file.FullPath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete,
                    bufferSize: 1,
                    FileOptions.SequentialScan);
                // the listed size lags for a file the game holds open; the open stream does not
                var length = stream.Length;
                if (length < position)
                {
                    position = 0;
                }
                else if (length == position)
                {
                    continue;
                }

                var parser = new LogParser(session.Name, file.Kind, _zone, _hasher, events);
                var resume = RecordReader.Read(stream, position, final, parser, cancellationToken);
                skipped += parser.Skipped;
                if (!known || resume != position)
                {
                    done[key] = resume;
                }
            }
            catch (IOException)
            {
                problems.Add("cannot read " + file.Name);
            }
            catch (UnauthorizedAccessException)
            {
                problems.Add("no access to " + file.Name);
            }
        }

        return events.Count == 0 && done.Count == 0 && problems.Count == 0
            ? null
            : new LogBatch(session.Name, events, done, skipped, problems);
    }
}
