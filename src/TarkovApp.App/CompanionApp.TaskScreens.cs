using System.Text;
using System.Text.Json;
using TarkovApp.Core;
using TarkovApp.Data;
using TarkovApp.TaskScreens;

namespace TarkovApp.App;

/// <summary>
/// Progress from Tasks screenshots. New pictures of the screenshot folder are read while no raid
/// runs; what they say is kept apart from the logs and the player's own changes. The first read waits
/// for a yes, later ones apply and can be undone. The pictures are only read.
/// </summary>
public sealed partial class CompanionApp
{
    private const int OfferDays = 14;

    // The folder whose older files are already set aside; missing while the reading is off.
    private const string ScreenFolderKey = "taskScreensFolder";
    private const string ScreenApprovedKey = "taskScreensApproved";
    private const string ScreenOfferKey = "taskScreensOffer";

    // What became of a screenshot file. "existing" was there before the reading began.
    private const string Existing = "existing";
    private const string Queued = "queued";

    private readonly SemaphoreSlim _screenGate = new(1, 1); // one pass over the files at a time
    private readonly SemaphoreSlim _screenWake = new(0);
    private readonly List<ScreenRead> _screenReads = [];
    private readonly HashSet<string> _recentReads = new(StringComparer.Ordinal);
    private readonly Dictionary<string, StoredScreenFile> _screenFiles = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _screenStop;
    private Task _screenLoop = Task.CompletedTask;
    private string? _screenFolder;
    private bool _noTextRecognition;

    private void LoadScreenReads()
    {
        foreach (var stored in _store.LoadScreenReads())
        {
            _screenReads.Add(new ScreenRead(stored, JsonSerializer.Deserialize<ScreenData>(stored.Data, Messages.Json)!));
        }

        foreach (var file in _store.LoadScreenFiles())
        {
            _screenFiles[file.Name] = file;
        }
    }

    // ---- requests

    private List<TaskScreenRead> PendingReads()
    {
        lock (_state)
        {
            return [.. _screenReads
                .Where(r => r.Stored.State == ScreenRead.Pending)
                .OrderBy(r => r.Stored.TakenAt)
                .Select(Shown)];
        }
    }

    /// <summary>What applied itself since the app started, for a page that was not there to see it.</summary>
    private List<TaskScreenRead> RecentReads()
    {
        lock (_state)
        {
            return [.. _screenReads
                .Where(r => r.Stored.State == ScreenRead.Applied && _recentReads.Contains(r.Stored.Id))
                .OrderBy(r => r.Stored.TakenAt)
                .Select(Shown)];
        }
    }

    /// <summary>"taskscreen.apply" (the yes) and "taskscreen.discard" (no, or undo).</summary>
    private TaskScreenRead DecideRead(Request request, string state)
    {
        var id = request.Text("id");
        TaskScreenRead shown;
        lock (_state)
        {
            var at = _screenReads.FindIndex(r => r.Stored.Id == id);
            if (at < 0)
            {
                throw new ContractException("There is no such screenshot reading.");
            }

            var read = _screenReads[at] with { Stored = _screenReads[at].Stored with { State = state } };
            _store.SaveScreenRead(read.Stored);
            _screenReads[at] = read;
            if (state == ScreenRead.Applied)
            {
                _store.SetSetting(ScreenApprovedKey, "true");
            }

            shown = Shown(read);
        }

        Publish();
        return shown;
    }

    private object? DiscardRead(Request request)
    {
        DecideRead(request, ScreenRead.Discarded);
        return null;
    }

    /// <summary>Screenshots of the last two weeks from before the reading began; null once answered.</summary>
    private async Task<TaskScreenOffer?> ScreenOfferAsync(CancellationToken cancellationToken)
    {
        try
        {
            // which of them were taken in a raid is in the logs
            await _started.Task.WaitAsync(FirstReadWait, cancellationToken).ConfigureAwait(false);
            await _logsRead.Task.WaitAsync(FirstReadWait, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return null; // asked again when the page is opened again
        }

        lock (_state)
        {
            var count = Offered().Count;
            return count > 0 ? new TaskScreenOffer(count, OfferDays) : null;
        }
    }

    private object AnswerScreenOffer(Request request)
    {
        var read = request.Flag("read");
        var count = 0;
        lock (_state)
        {
            var offered = Offered();
            if (read)
            {
                foreach (var file in offered)
                {
                    Keep(file with { Outcome = Queued });
                }

                count = offered.Count;
            }

            _store.SetSetting(ScreenOfferKey, read ? "accepted" : "declined");
        }

        _screenWake.Release();
        return new { count };
    }

    private List<StoredScreenFile> Offered()
    {
        if (_screenFolder is not { } folder || _store.GetSetting(ScreenOfferKey) is not null)
        {
            return [];
        }

        var raids = Raids();
        return [.. _screenFiles.Values.Where(f =>
            f.Outcome == Existing
            && f.WrittenAt >= Now.AddDays(-OfferDays)
            && !DuringRaid(raids, f.WrittenAt)
            && File.Exists(Path.Combine(folder, f.Name)))];
    }

    // ---- the reading

    private void ApplyTaskScreenReader()
    {
        string? wanted;
        lock (_state)
        {
            wanted = _settings.ReadTaskScreens ? ScreenshotFolder : null;
            if (_screenStop is not null && SameFolder(_screenFolder!, wanted))
            {
                return;
            }

            _screenFolder = wanted;
            if (wanted is null)
            {
                _store.SetSetting(ScreenFolderKey, null); // what is taken while it is off is not read later
            }
        }

        _screenStop?.Cancel();
        _screenStop = null;
        if (wanted is null)
        {
            return;
        }

        try
        {
            SetAsideOldScreenshots(wanted);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Report(error); // the loop tries again
        }

        // not linked to _stop: StopTaskScreensAsync cancels it, and it holds nothing to release
        var stop = new CancellationTokenSource();
        var previous = _screenLoop;
        _screenStop = stop;
        _screenLoop = Task.Run(async () =>
        {
            await previous.ConfigureAwait(false);
            await TaskScreenLoopAsync(wanted, stop.Token).ConfigureAwait(false);
        });
    }

    /// <summary>When the reading starts on a folder, what is in it is offered once, not read unasked.</summary>
    private void SetAsideOldScreenshots(string folder)
    {
        lock (_state)
        {
            if (!SameFolder(folder, _screenFolder) || SameFolder(folder, _store.GetSetting(ScreenFolderKey)))
            {
                return;
            }

            foreach (var (name, written) in Screenshots(folder))
            {
                if (!_screenFiles.ContainsKey(name))
                {
                    Keep(new StoredScreenFile(name, written, Existing));
                }
            }

            _store.SetSetting(ScreenFolderKey, folder);
        }
    }

    private async Task TaskScreenLoopAsync(string folder, CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                try
                {
                    await PumpTaskScreensAsync(folder, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    Report(error);
                }

                await _screenWake.WaitAsync(_options.ScreenshotPollInterval, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // closing, or switched off
        }
    }

    /// <summary>Reads the new screenshots there are, oldest first, unless a raid runs.</summary>
    private async Task PumpTaskScreensAsync(string folder, CancellationToken cancellationToken)
    {
        await _screenGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            SetAsideOldScreenshots(folder);
            while (!_noTextRecognition && NextScreenshot(folder) is { } next)
            {
                // whether a raid runs, and in which the file was written, is in the logs
                await _logsRead.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                LogFeed? logs;
                lock (_state)
                {
                    logs = _logs;
                }

                logs?.Poll();
                IReadOnlyList<RaidRecord> raids;
                lock (_state)
                {
                    if (RaidRunning())
                    {
                        return; // read after it
                    }

                    raids = Raids();
                }

                var path = Path.Combine(folder, next.Name);
                var outcome = !File.Exists(path) ? "gone"
                    : DuringRaid(raids, next.WrittenAt) ? "raid"
                    : next.WrittenAt < Now.AddDays(-OfferDays) ? "old"
                    : await ReadScreenshotAsync(path, next, cancellationToken).ConfigureAwait(false);
                if (outcome is null)
                {
                    return; // tried again later
                }

                lock (_state)
                {
                    if (outcome == "gone" && !SameFolder(folder, _screenFolder))
                    {
                        return; // looked for in the folder before
                    }

                    Keep(next with { Outcome = outcome });
                }
            }
        }
        finally
        {
            _screenGate.Release();
        }
    }

    private StoredScreenFile? NextScreenshot(string folder)
    {
        var present = Screenshots(folder);
        lock (_state)
        {
            // the folder was changed meanwhile: what is queued now is not in this one
            if (!SameFolder(folder, _screenFolder))
            {
                return null;
            }

            return present
                .Where(f => !_screenFiles.ContainsKey(f.Name))
                .Select(f => new StoredScreenFile(f.Name, f.Written, Queued))
                .Concat(_screenFiles.Values.Where(f => f.Outcome == Queued))
                .OrderBy(f => f.WrittenAt)
                .ThenBy(f => f.Name, StringComparer.Ordinal)
                .FirstOrDefault();
        }
    }

    private static List<(string Name, DateTimeOffset Written)> Screenshots(string folder) => Directory.Exists(folder)
        ? [.. new DirectoryInfo(folder).EnumerateFiles("*.png")
            .Select(f => (f.Name, new DateTimeOffset(f.LastWriteTimeUtc, TimeSpan.Zero)))]
        : [];

    // The screenshots read as pictures of the Tasks screen. Inside _state.
    private HashSet<string> TaskScreenFiles() =>
        [.. _screenFiles.Values.Where(f => f.Outcome == "read").Select(f => f.Name)];

    private void Keep(StoredScreenFile file)
    {
        _store.SaveScreenFile(file);
        _screenFiles[file.Name] = file;
    }

    /// <summary>What came of the file, or null to try again later.</summary>
    private async Task<string?> ReadScreenshotAsync(
        string path, StoredScreenFile file, CancellationToken cancellationToken)
    {
        GameMode mode;
        lock (_state)
        {
            mode = _settings.GameMode;
        }

        var data = await _data.WaitAsync(mode, _options.DataWaitTimeout, cancellationToken).ConfigureAwait(false);
        if (data is null)
        {
            return null;
        }

        KnownScreenQuests known;
        lock (_state)
        {
            var log = LogFor(data);
            known = KnownScreenQuests.From(data, log, Names(data, log));
        }

        TaskScreenResult result;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                result = await _options.ReadTaskScreen(path, known.Quests, cancellationToken).ConfigureAwait(false);
                break;
            }
            catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                // the game may still be writing it
                if (attempt >= _options.TaskScreenRetries.Count)
                {
                    Report(error);
                    return "unreadable";
                }

                await Task.Delay(_options.TaskScreenRetries[attempt], cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidOperationException error)
            {
                Report(error);
                _noTextRecognition = true;
                Publish();
                return null;
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Report(error);
                return "unreadable";
            }
        }

        if (!result.IsTaskScreen)
        {
            return "not-tasks";
        }

        lock (_state)
        {
            TakeIn(file, data, known, result);
        }

        Publish();
        return "read";
    }

    private void TakeIn(StoredScreenFile file, TarkovData data, KnownScreenQuests known, TaskScreenResult result)
    {
        var mode = data.Mode.ApiName();
        var log = LogFor(data);
        var read = known.Convert(result);

        // Quest ids are the same in both modes: the other mode's screen must not tick this one's quests.
        var (gameMode, account) = _settings.ReadLogs ? GameContext.At(_events, file.WrittenAt) : (null, null);
        var refused = gameMode is not null && gameMode != mode
            ? $"Taken while the game was in {ModeName(gameMode)}, and the app is set to {ModeName(mode)}."
            : account is not null && log.Account is not null && account != log.Account
                ? "Taken on another account."
                : null;
        if (refused is not null)
        {
            read = new ScreenData([], [new TaskScreenSkipped("The whole screenshot", refused)]);
        }

        LearnTraderPictures(result.Rows, data);

        // Something to take, now or once a name is given to a quest. A quest the data does not know shows the
        // lines read here as its steps; a row of a quest taken to be gone or over says that it is not.
        var useful = read.Rows.Any(r => r.Percent is not null || r.Objectives.Any(o => o.ObjectiveId is not null)
            || (r.Objectives.Count > 0 && (r.QuestId is null || data.Quests.Find(r.QuestId) is null or { FromGuides: true }))
            || (r.Status == ScreenRow.Open && r.QuestId is { } gone && SetAside(data, gone)
                && log.Quests.GetValueOrDefault(gone)?.Status is null or QuestStatus.Locked));
        var approved = _store.GetSetting(ScreenApprovedKey) == "true";
        var state = !useful ? ScreenRead.Discarded : approved ? ScreenRead.Applied : ScreenRead.Pending;
        var stored = new StoredScreenRead(
            Guid.NewGuid().ToString("N"),
            log.Account ?? "",
            mode,
            file.Name,
            file.WrittenAt,
            state,
            JsonSerializer.Serialize(read, Messages.Json));
        var kept = new ScreenRead(stored, read);
        if (useful)
        {
            _store.SaveScreenRead(stored);
            _screenReads.Add(kept);
            if (state == ScreenRead.Applied)
            {
                _recentReads.Add(stored.Id);
            }
        }

        Raise("taskscreen.read", Shown(kept));
    }

    private static string ModeName(string mode) => mode switch
    {
        "pve" => "PvE",
        "regular" => "PvP",
        _ => mode,
    };

    /// <summary>A read as the interface gets it, with the choices for names no quest has.</summary>
    private TaskScreenRead Shown(ScreenRead read)
    {
        var log = QuestStateBuilder.Build(_events, read.Stored.Mode, manual: _manual);
        var data = _data.Current(read.Stored.Mode == "regular" ? GameMode.Regular : GameMode.Pve) ?? _data.Any();
        List<(NameChoice Choice, string TraderId)>? unnamed = null;
        var names = data is null ? _names : Names(data, log);
        var pictures = TraderPictures();
        TaskScreenRow Row(ScreenRow row)
        {
            var id = row.QuestId ?? ScreenProgress.Named(names, row.Name);
            if (id is not null || data is null)
            {
                return new TaskScreenRow(id, row.Name, row.Percent, row.Objectives);
            }

            unnamed ??= [.. log.Quests.Values
                .Where(s => s.Status == QuestStatus.Active
                    && data.Quests.Find(s.QuestId) is null
                    && !names.ContainsKey(s.QuestId))
                .OrderByDescending(s => s.Since)
                .Select(s => (new NameChoice(s.QuestId, data.FindTrader(s.TraderId)?.Name ?? "Unknown trader", s.Since), s.TraderId ?? ""))];
            return new TaskScreenRow(null, row.Name, row.Percent, row.Objectives)
            {
                NameFor = OfTheRowsTrader(unnamed, row.TraderPicture, pictures),
            };
        }

        return new TaskScreenRead(
            read.Stored.Id,
            read.Stored.TakenAt,
            read.Stored.State,
            [.. read.Data.Rows.Select(Row)],
            read.Data.Skipped);
    }

    // ---- raids and state

    private IReadOnlyList<RaidRecord> Raids() =>
        _settings.ReadLogs ? RaidTracker.Build(_events, Now).Raids : [];

    private bool RaidRunning() => _settings.ReadLogs && RaidTracker.Build(_events, Now).Current is not null;

    private static bool DuringRaid(IReadOnlyList<RaidRecord> raids, DateTimeOffset time) =>
        raids.Any(r => r.StartedAt <= time && (r.EndedAt is null || time <= r.EndedAt));

    private void AppendScreenReads(StringBuilder key)
    {
        foreach (var read in _screenReads)
        {
            key.Append('|').Append(read.Stored.Id).Append(' ').Append(read.Stored.State);
        }
    }

    private void AddTaskScreenWarnings(List<string> warnings)
    {
        if (!_settings.ReadTaskScreens)
        {
            return;
        }

        if (_noTextRecognition)
        {
            warnings.Add("Tasks screenshots cannot be read: Windows has no text recognition language installed.");
        }

        // with positions on, the same folder is already checked for them
        if (_settings is not { ReadLogs: true, ReadScreenshots: true }
            && _settings.ScreenshotFolder is { } folder && !Directory.Exists(folder))
        {
            warnings.Add($"The screenshot folder does not exist: {folder}");
        }
    }

    private async Task StopTaskScreensAsync()
    {
        _screenStop?.Cancel();
        _screenStop = null;
        await _screenLoop.ConfigureAwait(false);
        await _screenGate.WaitAsync().ConfigureAwait(false);
        _screenGate.Release();
    }

    /// <summary>Reads what is new now, without waiting for the loop. For tests.</summary>
    private async Task SyncTaskScreensAsync()
    {
        if (_screenStop is { } stop && _screenFolder is { } folder)
        {
            await PumpTaskScreensAsync(folder, stop.Token).ConfigureAwait(false);
        }
    }
}
