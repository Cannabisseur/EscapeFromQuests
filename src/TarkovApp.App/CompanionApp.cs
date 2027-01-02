using System.Runtime.CompilerServices;
using System.Text;
using TarkovApp.Core;
using TarkovApp.Data;

namespace TarkovApp.App;

/// <summary>
/// The app without its window: it answers the interface's requests and raises its events
/// (docs\CONTRACT.md) from the game's logs and screenshot names, the downloaded data and what the
/// player set. The game's folders are only read.
/// </summary>
public sealed partial class CompanionApp : IAsyncDisposable
{
    private const int MaxNameLength = 80;
    private static readonly TimeSpan RaidCheck = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan FirstReadWait = TimeSpan.FromSeconds(5);

    private readonly AppOptions _options;
    private readonly AppStore _store;
    private readonly LogReader _reader;
    private readonly DataProvider _data;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _readers = new(1, 1);
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _logsRead = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Guards everything below. Events are raised under it, so that they arrive in order.
    private readonly Lock _state = new();
    private Settings _settings;
    private IReadOnlyList<GameEvent> _events = [];
    private ManualData _manual;
    private IReadOnlyDictionary<string, string> _names;
    private string? _foundGameFolder;
    private LogFeed? _logs;
    private bool _logProblem;
    private ScreenshotWatcher? _screenshots;
    private string? _screenshotsOf;
    private int _screenshotGeneration;
    private bool _screenshotProblem;
    private string? _sentState;
    private RaidInfo? _sentRaid;
    private string? _sentQuests;
    private Task _work = Task.CompletedTask;

    /// <summary>Opens the database in the data folder. Nothing is read or downloaded before <see cref="Start"/>.</summary>
    public CompanionApp(AppOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        var folder = Path.GetFullPath(options.DataFolder);
        Directory.CreateDirectory(folder);
        _store = AppStore.Open(Path.Combine(folder, "app.db"));
        _reader = _store.CreateLogReader(options.TimeZone);
        _data = new DataProvider(
            new TarkovDataClient(Path.Combine(folder, "cache"), options.Http, options.DataOptions),
            options.DataRetryInterval,
            Publish,
            Write);
        _settings = Settings.Load(_store);
        _manual = _store.LoadManual();
        _dismissed = _store.LoadDismissedSuggestions();
        _names = _store.LoadQuestNames();
        LoadScreenReads();
        LoadUpdate();
    }

    /// <summary>One event for the interface, as JSON. A handler must not block.</summary>
    public event Action<string>? EventRaised;

    private DateTimeOffset Now => _options.Clock.GetUtcNow();

    private string? GameFolder => _settings.GameFolder ?? _foundGameFolder;

    private string? ScreenshotFolder => _settings.ScreenshotFolder ?? _options.DefaultScreenshotFolder;

    /// <summary>Takes in what is stored; reading the logs and downloading happen in the background.</summary>
    public void Start()
    {
        var found = FindGame();
        var events = LoadEvents();
        lock (_state)
        {
            _foundGameFolder = found;
            _events = events;
        }

        _data.Ensure(_settings.GameMode);
        _work = Task.Run(RunAsync);
        StartUpdates();
    }

    /// <summary>
    /// The answer to one message of the interface, or null when it is not a request. Safe to call
    /// for several requests at once.
    /// </summary>
    public async Task<string?> HandleAsync(string message, CancellationToken cancellationToken = default)
    {
        if (!Messages.TryParse(message, out var request))
        {
            return null;
        }

        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);
        var token = cancel.Token;
        try
        {
            object? result = request.Method switch
            {
                "app.about" => _options.About,
                "app.state" => State(),
                "settings.set" => await SetAsync(request).ConfigureAwait(false),
                "settings.pickFolder" => await PickFolderAsync(request, token).ConfigureAwait(false),
                "quests.list" => (await ViewAsync(token).ConfigureAwait(false)).Rows(),
                "quests.get" => await DetailAsync(request.Text("id"), token).ConfigureAwait(false),
                "quests.override" => await OverrideAsync(request, token).ConfigureAwait(false),
                "objectives.set" => await TickAsync(request, token).ConfigureAwait(false),
                "quests.name" => await NameAsync(request, token).ConfigureAwait(false),
                "quests.suggestions" => (await ViewAsync(token).ConfigureAwait(false)).Suggestions(),
                "quests.dismissSuggestion" => await DismissSuggestionAsync(request, token).ConfigureAwait(false),
                "maps.list" => (await ViewAsync(token).ConfigureAwait(false)).Maps(),
                "maps.get" => await MapAsync(request.Text("map"), token).ConfigureAwait(false),
                "maps.shots" => await MapShotsAsync(request.Text("map"), token).ConfigureAwait(false),
                "maps.bring" => await BringAsync(request.Text("map"), token).ConfigureAwait(false),
                "taskscreen.pending" => PendingReads(),
                "taskscreen.recent" => RecentReads(),
                "taskscreen.apply" => DecideRead(request, ScreenRead.Applied),
                "taskscreen.discard" => DiscardRead(request),
                "taskscreen.existing" => await ScreenOfferAsync(token).ConfigureAwait(false),
                "taskscreen.readExisting" => AnswerScreenOffer(request),
                "update.state" => CurrentUpdate(),
                "update.check" => CheckForUpdate(),
                "update.install" => InstallUpdate(),
                "items.needed" => await NeededAsync(request, token).ConfigureAwait(false),
                "items.setHave" => await SetHaveAsync(request, token).ConfigureAwait(false),
                "hideout.list" => await HideoutAsync(token).ConfigureAwait(false),
                "hideout.set" => await SetHideoutAsync(request, token).ConfigureAwait(false),
                "story.list" => await StoryAsync(token).ConfigureAwait(false),
                "story.set" => await SetStoryAsync(request, token).ConfigureAwait(false),
                "story.setStep" => await SetStoryStepAsync(request, token).ConfigureAwait(false),
                "operational.get" => await OperationalAsync(token).ConfigureAwait(false),
                var method when IsGuideRequest(method) => await GuideRequestAsync(request, token).ConfigureAwait(false),
                var method when method.StartsWith("stats.", StringComparison.Ordinal) => await StatsRequestAsync(request, token).ConfigureAwait(false),
                _ => throw new ContractException($"The app does not know \"{request.Method}\"."),
            };
            return Messages.Reply(request.Id, result);
        }
        catch (ContractException error)
        {
            return Messages.Error(request.Id, error.Message);
        }
        catch (OperationCanceledException)
        {
            return Messages.Error(request.Id, "The app is closing.");
        }
        catch (Exception error)
        {
            Report(error);
            return Messages.Error(request.Id, "Something went wrong in the app.");
        }
    }

    /// <summary>Stops the readers and downloads and closes the database.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_stop.IsCancellationRequested)
        {
            return;
        }

        await _stop.CancelAsync().ConfigureAwait(false);
        await _work.ConfigureAwait(false);
        await StopUpdatesAsync().ConfigureAwait(false);
        await _readers.WaitAsync().ConfigureAwait(false); // none is being started now
        LogFeed? logs;
        ScreenshotWatcher? screenshots;
        lock (_state)
        {
            logs = _logs;
            screenshots = _screenshots;
            _logs = null;
            _screenshots = null;
            _screenshotGeneration++;
        }

        await StopTaskScreensAsync().ConfigureAwait(false);
        screenshots?.Dispose();
        logs?.Dispose();
        _readers.Release();
        await _data.DisposeAsync().ConfigureAwait(false);
        _store.Dispose();
    }

    /// <summary>Takes in what the game folders hold at this moment, without waiting for a poll. For tests.</summary>
    internal async Task SyncAsync()
    {
        await _started.Task.ConfigureAwait(false);
        LogFeed? logs;
        ScreenshotWatcher? screenshots;
        lock (_state)
        {
            logs = _logs;
            screenshots = _screenshots;
        }

        if (logs is not null)
        {
            await logs.FirstRead.ConfigureAwait(false);
            logs.Poll();
        }

        screenshots?.Poll();
        await SyncTaskScreensAsync().ConfigureAwait(false);
        Publish();
        await _data.SettleAsync().ConfigureAwait(false);
    }

    private async Task RunAsync()
    {
        try
        {
            await ApplyReadersAsync().ConfigureAwait(false);
            _started.TrySetResult();
            Publish();

            // a raid without an end signal times out by the clock, not by a new log line
            using var timer = new PeriodicTimer(RaidCheck);
            while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false))
            {
                bool inRaid;
                lock (_state)
                {
                    inRaid = _sentRaid is not null;
                }

                if (inRaid)
                {
                    Publish();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // closing
        }
        catch (Exception error)
        {
            Report(error);
        }
        finally
        {
            _started.TrySetResult();
            _logsRead.TrySetResult();
        }
    }

    // ---- requests

    private AppState State()
    {
        lock (_state)
        {
            return BuildState();
        }
    }

    private async Task<AppState> SetAsync(Request request)
    {
        var key = request.Text("key");
        var value = request.Value("value");
        bool look;
        GameMode mode;
        lock (_state)
        {
            var (settings, stored) = _settings.With(key, value);
            _store.SetSetting(key, stored);
            _settings = settings;
            look = key == "gameFolder" && stored is null;
            mode = settings.GameMode;
        }

        if (look)
        {
            var found = FindGame();
            lock (_state)
            {
                _foundGameFolder = found;
            }
        }

        if (key == "blockWikiAds")
        {
            BlockWikiAdsSet?.Invoke();
        }

        _data.Ensure(mode);
        await ApplyReadersAsync().ConfigureAwait(false);
        Publish();
        return State();
    }

    private async Task<QuestDetail> DetailAsync(string id, CancellationToken cancellationToken) =>
        (await ViewAsync(cancellationToken).ConfigureAwait(false)).Detail(id)
        ?? throw new ContractException("There is no such quest.");

    private async Task<MapDetail> MapAsync(string map, CancellationToken cancellationToken) =>
        WithStory((await ViewAsync(cancellationToken).ConfigureAwait(false)).Map(map)
        ?? throw new ContractException("There is no such map."));

    private async Task<QuestRow> OverrideAsync(Request request, CancellationToken cancellationToken)
    {
        var id = request.Text("id");
        var status = request.TextOrNull("status") switch
        {
            null => (QuestStatus?)null,
            "active" => QuestStatus.Active,
            "complete" => QuestStatus.Complete,
            "failed" => QuestStatus.Failed,
            "available" => QuestStatus.Available,
            "locked" => QuestStatus.Locked,
            _ => throw new ContractException("There is no such status."),
        };

        var data = await DataAsync(cancellationToken).ConfigureAwait(false);
        QuestRow row;
        lock (_state)
        {
            var mode = data.Mode.ApiName();
            var logs = QuestStateBuilder.Build(_events, mode);
            if (data.Quests.Find(id) is null
                && !logs.Quests.ContainsKey(id)
                && !QuestStateBuilder.Build(_events, mode, manual: _manual).Quests.ContainsKey(id))
            {
                throw new ContractException("There is no such quest.");
            }

            _store.SetQuestStatus(logs.Account, mode, id, status, ChangeTime(logs, id));
            _manual = _store.LoadManual();
            // a quest only the player had set is gone once that is taken back
            row = View(data).Find(id) ?? new QuestRow { Id = id, Name = "Unknown quest", Status = QuestStatus.Locked };
        }

        Publish();
        return row;
    }

    private async Task<QuestDetail> TickAsync(Request request, CancellationToken cancellationToken)
    {
        var questId = request.Text("questId");
        var objectiveId = request.Text("objectiveId");
        var done = request.Flag("done");
        var count = request.NumberOrNull("count");

        var data = await DataAsync(cancellationToken).ConfigureAwait(false);
        // a step read from a screenshot, of a quest without steps of the data's own
        if (data.Quests.Find(questId) is not { } quest
            || (quest.FromGuides && quest.Objectives.All(o => o.Id != objectiveId)))
        {
            return TickRead(data, questId, objectiveId, done);
        }

        var objective = quest.Objectives.FirstOrDefault(o => o.Id == objectiveId)
            ?? throw new ContractException("The quest has no such objective.");
        if (count is { } number)
        {
            count = Math.Clamp(number, 0, objective.Target ?? int.MaxValue);
        }
        else if (done)
        {
            count = objective.Target;
        }

        QuestDetail detail;
        lock (_state)
        {
            var mode = data.Mode.ApiName();
            var logs = QuestStateBuilder.Build(_events, mode);
            _store.SetObjective(logs.Account, mode, questId, objectiveId, done, count, ChangeTime(logs, questId));
            _manual = _store.LoadManual();
            detail = View(data).Detail(questId)!;
        }

        Publish();
        return detail;
    }

    private async Task<QuestRow> NameAsync(Request request, CancellationToken cancellationToken)
    {
        var id = request.Text("id");
        var name = request.TextOrNull("name")?.Trim() ?? "";
        if (name.Length > MaxNameLength || name.Any(char.IsControl))
        {
            throw new ContractException($"A name is one line of at most {MaxNameLength} characters.");
        }

        var data = await DataAsync(cancellationToken).ConfigureAwait(false);
        QuestRow row;
        lock (_state)
        {
            if (data.Quests.Find(id) is { FromGuides: false })
            {
                throw new ContractException("tarkov.dev names this quest.");
            }

            if (data.Quests.Find(id) is not null || OldQuests.Known.ContainsKey(id))
            {
                throw new ContractException("The app already has this quest's name.");
            }

            if (View(data).Find(id) is null)
            {
                throw new ContractException("There is no such quest.");
            }

            _store.SetQuestName(id, name, Now);
            _names = _store.LoadQuestNames();
            row = View(data).Find(id)!;
        }

        Publish();
        return row;
    }

    private async Task<QuestView> ViewAsync(CancellationToken cancellationToken)
    {
        try
        {
            // the first answer should already say what the logs say
            await _logsRead.Task.WaitAsync(FirstReadWait, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // a quests.changed follows when they are read
        }

        var data = await DataAsync(cancellationToken).ConfigureAwait(false);
        lock (_state)
        {
            return View(data);
        }
    }

    private async Task<TarkovData> DataAsync(CancellationToken cancellationToken)
    {
        GameMode mode;
        lock (_state)
        {
            mode = _settings.GameMode;
        }

        return await _data.WaitAsync(mode, _options.DataWaitTimeout, cancellationToken).ConfigureAwait(false)
            ?? throw new ContractException("The quest data is not there yet. Check the internet connection.");
    }

    /// <summary>
    /// The quests as the logs and the player's own changes have them: those probably gone from the game that a
    /// screenshot shows as open, and no past event's quest active by an old message.
    /// </summary>
    private QuestLog LogFor(TarkovData data)
    {
        var log = ScreenProgress.Revive(
            QuestStateBuilder.Build(_events, data.Mode.ApiName(), manual: _manual),
            _screenReads,
            (id, at) => data.Quests.Find(id) is { Removed: true } || at >= OverAsOf(data, id));
        return ScreenProgress.Close(log, _screenReads, id => OverAsOf(data, id), Names(data, log));
    }

    // Since when the app takes a quest's event to be over: by the quest, or else by the list of old names.
    private static DateTimeOffset? OverAsOf(TarkovData data, string id) =>
        data.Quests.Find(id) is { } quest ? quest.EventOverAsOf
        : OldQuests.Known.GetValueOrDefault(id) is { Event: true } ? OldQuests.Checked
        : null;

    // probably gone from the game or of a past event, by the data or by the list of old names
    private static bool SetAside(TarkovData data, string id) =>
        data.Quests.Find(id) is { } quest ? quest.SetAside : OldQuests.Known.ContainsKey(id);

    // The names the player gave, the old quests' names for those of the log that the data does not know, and the
    // added quests' own: a screenshot read before the app knew them has the name alone.
    private IReadOnlyDictionary<string, string> Names(TarkovData data, QuestLog log)
    {
        var names = new Dictionary<string, string>(_names, StringComparer.Ordinal);
        foreach (var id in log.Quests.Keys)
        {
            if (data.Quests.Find(id) is { } quest)
            {
                if (quest.FromGuides)
                {
                    names[id] = quest.Name;
                }
            }
            else if (OldQuests.Known.TryGetValue(id, out var old))
            {
                names[id] = old.Name;
            }
        }

        return names;
    }

    private QuestView View(TarkovData data)
    {
        var log = LogFor(data);
        var names = Names(data, log);
        return new QuestView(data, log, names, ScreenProgress.From(_screenReads, log, names), DismissedIn(log, data.Mode.ApiName()))
        {
            Saved = Spots,
            Notes = Notes,
            Pictures = Pictures,
            ScreenReads = [.. _screenReads],
        };
    }

    /// <summary>
    /// The time to record for a change by hand: now, but later than what it corrects. A change counts
    /// only after the quest's last message and the character's creation, and the game server's clock
    /// may be ahead of this PC's.
    /// </summary>
    private DateTimeOffset ChangeTime(QuestLog logs, string questId)
    {
        var time = Now;
        foreach (var earlier in new[] { logs.Quests.GetValueOrDefault(questId)?.Since, logs.ResetAt })
        {
            if (earlier is { } at && at >= time)
            {
                time = at.AddMilliseconds(1);
            }
        }

        return time;
    }

    // ---- readers

    private async Task ApplyReadersAsync()
    {
        await _readers.WaitAsync(_stop.Token).ConfigureAwait(false);
        try
        {
            ApplyLogReader();
            ApplyScreenshotReader();
            ApplyTaskScreenReader();
        }
        finally
        {
            _readers.Release();
        }
    }

    private void ApplyLogReader()
    {
        string? wanted;
        LogFeed? old;
        lock (_state)
        {
            wanted = _settings.ReadLogs ? GameFolder : null;
            if (_logs is not null && SameFolder(_logs.Folder, wanted))
            {
                return;
            }

            old = _logs;
            _logs = null;
            _logProblem = false;
        }

        old?.Dispose();
        if (wanted is null)
        {
            _logsRead.TrySetResult();
            return;
        }

        var feed = new LogFeed(wanted, _store, _reader, _options.LogPollInterval, OnLogsRead, OnLogError);
        lock (_state)
        {
            _logs = feed;
        }

        _ = feed.FirstRead.ContinueWith(_ => _logsRead.TrySetResult(), TaskScheduler.Default);
    }

    private void ApplyScreenshotReader()
    {
        string? wanted;
        ScreenshotWatcher? old;
        int generation;
        lock (_state)
        {
            // a position needs a raid, and raids come from the logs
            wanted = _settings is { ReadScreenshots: true, ReadLogs: true } ? ScreenshotFolder : null;
            if (_screenshots is not null && SameFolder(_screenshotsOf!, wanted))
            {
                return;
            }

            old = _screenshots;
            _screenshots = null;
            _screenshotProblem = false;
            generation = ++_screenshotGeneration;
        }

        old?.Dispose();
        if (wanted is null)
        {
            return;
        }

        try
        {
            var watcher = ScreenshotWatcher.Watch(
                wanted,
                screenshot => OnScreenshot(screenshot, generation),
                _options.ScreenshotPollInterval,
                OnScreenshotError);
            lock (_state)
            {
                _screenshots = watcher;
                _screenshotsOf = wanted;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            OnScreenshotError(error);
        }
    }

    private static bool SameFolder(string folder, string? other) =>
        string.Equals(folder, other, StringComparison.OrdinalIgnoreCase);

    private void OnLogsRead(int added, bool problems)
    {
        var events = added > 0 ? LoadEvents() : null;
        lock (_state)
        {
            if (events is null && problems == _logProblem)
            {
                return;
            }

            _events = events ?? _events;
            _logProblem = problems;
        }

        Publish();
    }

    private void OnLogError(Exception error)
    {
        Report(error);
        lock (_state)
        {
            _logProblem = true;
        }

        Publish();
    }

    private void OnScreenshot(Screenshot screenshot, int generation)
    {
        LogFeed? logs;
        lock (_state)
        {
            if (generation != _screenshotGeneration)
            {
                return; // the switch was turned off meanwhile
            }

            logs = _logs;
        }

        // the raid state has to be current before the position can be placed in it
        logs?.Poll();
        lock (_state)
        {
            if (generation != _screenshotGeneration)
            {
                return;
            }

            // menu screenshots carry positions too: only one taken during the running raid counts
            var history = RaidTracker.Build(_events, Now);
            if (history.Current is { } raid
                && screenshot.WrittenAt >= raid.StartedAt
                && history.Place(screenshot) is { Map: { } map } position)
            {
                Raise("position.changed", new PositionInfo(
                    MapName(map), position.X, position.Y, position.Z, position.Yaw, position.TakenAt));
                OfferSpot(screenshot);
            }
        }
    }

    private void OnScreenshotError(Exception error)
    {
        Report(error);
        lock (_state)
        {
            _screenshotProblem = true;
        }

        Publish();
    }

    // ---- state and events

    /// <summary>Raises what has changed since the last time.</summary>
    private void Publish()
    {
        if (_stop.IsCancellationRequested)
        {
            return;
        }

        lock (_state)
        {
            var state = BuildState();
            var json = Messages.Serialize(state);
            var log = QuestStateBuilder.Build(_events, _settings.Mode, manual: _manual);
            var quests = QuestKey(log);
            if (state.Raid is not null)
            {
                _ = _updateCancel?.CancelAsync(); // nothing is downloaded during a raid
            }

            if (_data.Current(_settings.GameMode) is { } data)
            {
                // quests of the logs that the mode's own list does not have, also those borrowed for it already
                _data.Borrow(
                    data.Mode,
                    [.. log.Quests.Keys.Where(id => data.Quests.Find(id) is not { OtherMode: null, FromGuides: false })],
                    Now);
            }

            if (state.Raid != _sentRaid)
            {
                _sentRaid = state.Raid;
                Raise("raid.changed", state.Raid);
            }

            if (quests != _sentQuests)
            {
                _sentQuests = quests;
                Raise("quests.changed", null);
                Raise("items.changed", null);
            }

            if (json != _sentState)
            {
                _sentState = json;
                Raise("state.changed", state);
            }
        }
    }

    private void Raise(string name, object? data)
    {
        try
        {
            EventRaised?.Invoke(Messages.Event(name, data));
        }
        catch (Exception error)
        {
            Report(error);
        }
    }

    private AppState BuildState()
    {
        var summary = LogSummary.From(_events);
        var raid = _settings.ReadLogs ? RaidTracker.Build(_events, Now).Current : null;
        return new AppState(
            _settings.Mode,
            _settings.ReadLogs,
            _settings.ReadScreenshots,
            _settings.ReadTaskScreens,
            _settings.AutoUpdate,
            _settings.BlockWikiAds,
            GameFolder ?? "",
            ScreenshotFolder ?? "",
            _data.Current(_settings.GameMode)?.Updated,
            summary.ReadUntil,
            raid is null ? null : new RaidInfo(MapName(raid.Map), raid.Side, raid.StartedAt, raid.Online),
            Warnings(summary));
    }

    /// <summary>The contract's name of a map the logs call by the game's own name ("bigmap").</summary>
    private string MapName(string? gameName) =>
        gameName is null
            ? "unknown"
            : (_data.Current(_settings.GameMode) ?? _data.Any())?.Maps.Find(gameName)?.Map ?? gameName;

    private List<string> Warnings(LogSummary summary)
    {
        var warnings = new List<string>();
        if (_settings.ReadLogs)
        {
            if (GameFolder is not { } game)
            {
                warnings.Add("Escape from Tarkov was not found. Set the game folder in Settings.");
            }
            else if (!Directory.Exists(game))
            {
                warnings.Add($"The game folder does not exist: {game}");
            }
            else if (!HasLogs(game))
            {
                warnings.Add($"No game logs were found in {game}.");
            }

            if (_logProblem)
            {
                warnings.Add("Some game log files could not be read.");
            }
        }
        else if (_settings.ReadScreenshots)
        {
            warnings.Add("Positions need the game logs too: turn on \"Read game logs\".");
        }

        if (_settings is { ReadLogs: true, ReadScreenshots: true })
        {
            // the default folder appears with the first screenshot; only a chosen one is checked
            if (_settings.ScreenshotFolder is { } shots && !Directory.Exists(shots))
            {
                warnings.Add($"The screenshot folder does not exist: {shots}");
            }

            if (_screenshotProblem)
            {
                warnings.Add("The screenshot folder could not be read.");
            }
        }

        if (_data.Warning(_settings.GameMode) is { } data)
        {
            warnings.Add(data);
        }

        warnings.AddRange(summary.UnknownModes.Select(m => $"The logs name a game mode the app does not know: {m}."));
        AddTaskScreenWarnings(warnings);
        return warnings;
    }

    // The same places the log reader looks in.
    private static bool HasLogs(string gameFolder)
    {
        try
        {
            string[] places = [Path.Combine(gameFolder, "Logs"), Path.Combine(gameFolder, "build", "Logs"), gameFolder];
            return places.Any(p => Directory.Exists(p) && Directory.EnumerateDirectories(p, "log_*").Any());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Changes when quests.list or maps.* would answer differently.</summary>
    private string QuestKey(QuestLog log)
    {
        var key = new StringBuilder(_settings.Mode)
            .Append('|').Append(RuntimeHelpers.GetHashCode(_data.Current(_settings.GameMode)))
            .Append('|').Append(log.Repeatables.Count); // a completed daily or weekly task is news too
        foreach (var quest in log.Quests.Values.OrderBy(q => q.QuestId, StringComparer.Ordinal))
        {
            key.Append('|').Append(quest.QuestId).Append(' ').Append((int)quest.Status).Append((int)quest.Source)
                .Append(' ').Append(quest.Since.UtcTicks);
        }

        foreach (var tick in log.Objectives.OrderBy(o => o.ObjectiveId, StringComparer.Ordinal))
        {
            key.Append('|').Append(tick.ObjectiveId).Append(' ').Append(tick.Done).Append(tick.Count);
        }

        foreach (var (id, name) in _names.OrderBy(n => n.Key, StringComparer.Ordinal))
        {
            key.Append('|').Append(id).Append(' ').Append(name);
        }

        AppendScreenReads(key);
        AppendSpots(key);

        return key.ToString();
    }

    private IReadOnlyList<GameEvent> LoadEvents()
    {
        var events = _store.LoadEvents();
        return _options.EventFilter is { } keep ? [.. events.Where(keep)] : events;
    }

    private string? FindGame()
    {
        try
        {
            return _options.FindGameFolder();
        }
        catch (Exception error)
        {
            Report(error);
            return null;
        }
    }

    // Messages of file errors name paths; others could quote what was being read, so only their place.
    private void Report(Exception error) => Write(error is IOException or UnauthorizedAccessException
        ? $"{error.GetType().Name}: {error.Message}"
        : $"{error.GetType().Name}{Environment.NewLine}{error.StackTrace}");

    private void Write(string line) => _options.Log?.Invoke(line);
}
