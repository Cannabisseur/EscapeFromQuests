using System.Text.Json;
using TarkovApp.Data.Download;
using TarkovApp.Data.Payloads;

namespace TarkovApp.Data;

/// <summary>What looking in the other modes' lists gave, and when asking again could be worthwhile.</summary>
public sealed record BorrowResult(bool Changed, DateTimeOffset NextCheck);

// Quests a player's logs show that the mode's list does not have, while another mode's has: they are borrowed
// from there. The maps, items and traders are the same across modes, so only the quest list and its words are
// taken. The other list is asked for when it is needed, and rarely.
public sealed partial class TarkovDataClient
{
    private static readonly TimeSpan Weekly = TimeSpan.FromDays(7);
    private static readonly TimeSpan Daily = TimeSpan.FromDays(1);
    private static readonly TimeSpan AfterFailure = TimeSpan.FromHours(1);

    // the lists a mode may borrow from, in the order they are looked through
    private static string[] Lenders(GameMode mode) =>
        mode == GameMode.Pve ? ["pvp-season", "regular"] : ["pvp-season", "pve"];

    /// <summary>Which of these quests the copy on disk of another mode's list has.</summary>
    public IReadOnlySet<string> Lendable(GameMode mode, IEnumerable<string> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var theirs = Held(mode);
        return ids.Where(theirs.Contains).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// Asks for the other modes' lists when one of these quests, which the mode's own list lacks, may be in them:
    /// at first; again a week later; and a day later at the earliest for a quest not looked for yet.
    /// </summary>
    public async Task<BorrowResult> BorrowAsync(
        GameMode mode, IReadOnlyCollection<string> ids, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
        {
            return new(false, DateTimeOffset.MaxValue);
        }

        await _refreshing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var looked = ReadLooked(mode);
            if (looked is not null && looked.CheckedAt <= now)
            {
                var held = Held(mode);
                // a copy that had a quest and can no longer be read (an older format) is fetched again at once
                if (!ids.Any(id => looked.Found.Contains(id) && !held.Contains(id)))
                {
                    var unseen = ids.Any(id => !held.Contains(id) && !looked.Ids.Contains(id));
                    var due = looked.CheckedAt + (unseen ? Daily : Weekly);
                    if (now < due)
                    {
                        return new(false, due);
                    }
                }
            }

            var wanted = ids.ToHashSet(StringComparer.Ordinal);
            var (changed, answered) = (false, false);
            foreach (var lender in Lenders(mode))
            {
                if (wanted.Count == 0)
                {
                    break;
                }

                foreach (var endpoint in Endpoints.All(_options).Where(e => e.Name is Endpoints.Tasks or Endpoints.TasksEn))
                {
                    var url = new Uri(_options.ApiBase, $"{lender}/{endpoint.Name}");
                    var (result, connectionFailed) = await RefreshEndpointAsync(
                        endpoint, PathOf(lender, endpoint.Name, shared: false), url, cancellationToken).ConfigureAwait(false);
                    changed |= result.Status == EndpointStatus.Updated;
                    answered |= result.Status is EndpointStatus.Updated or EndpointStatus.NotModified;
                    if (connectionFailed)
                    {
                        return new(changed, now + AfterFailure);
                    }
                }

                wanted.ExceptWith(IdsOf(lender));
            }

            if (!answered)
            {
                return new(false, now + AfterFailure);
            }

            var asked = ids.Order(StringComparer.Ordinal).ToList();
            PayloadStore.Write(
                LookedPath(mode), new Looked { CheckedAt = now, Ids = asked, Found = [.. asked.Where(Held(mode).Contains)] });
            return new(changed, now + Weekly);
        }
        finally
        {
            _refreshing.Release();
        }
    }

    // The mode's own list with the wanted quests it lacks added from the first other list that has them.
    private (TasksData Tasks, Dictionary<string, string> Words, Dictionary<string, string> From) Borrow(
        GameMode mode, TasksData own, Dictionary<string, string> words, IReadOnlyCollection<string> wanted)
    {
        var missing = wanted.ToHashSet(StringComparer.Ordinal);
        missing.ExceptWith(own.Tasks?.Values.Select(task => task.Id!) ?? []);
        var from = new Dictionary<string, string>(StringComparer.Ordinal);
        if (missing.Count == 0)
        {
            return (own, words, from);
        }

        var tasks = new Dictionary<string, TaskDto>(own.Tasks ?? [], StringComparer.Ordinal);
        var questItems = new Dictionary<string, QuestItemDto>(own.QuestItems ?? [], StringComparer.Ordinal);
        var all = new Dictionary<string, string>(words, StringComparer.Ordinal);
        foreach (var lender in Lenders(mode))
        {
            if (missing.Count == 0)
            {
                break;
            }

            var theirs = Read<TasksData>(lender, Endpoints.Tasks)?.Data;
            var theirWords = Read<Dictionary<string, string>>(lender, Endpoints.TasksEn)?.Data;
            var lent = theirs?.Tasks?.Where(task => task.Value.Id is { } id && missing.Contains(id)).ToList();
            if (theirWords is null || lent is not { Count: > 0 })
            {
                continue;
            }

            foreach (var (key, task) in lent)
            {
                tasks[key] = task;
                from[task.Id!] = lender;
                missing.Remove(task.Id!);
            }

            // the mode's own words and quest items stand where both have them
            foreach (var (key, value) in theirWords)
            {
                all.TryAdd(key, value);
            }

            foreach (var (key, value) in theirs!.QuestItems ?? [])
            {
                questItems.TryAdd(key, value);
            }
        }

        return (
            new TasksData { Tasks = tasks, QuestItems = questItems, Achievements = own.Achievements },
            all,
            from);
    }

    private HashSet<string> Held(GameMode mode) =>
        Lenders(mode).SelectMany(IdsOf).ToHashSet(StringComparer.Ordinal);

    private IEnumerable<string> IdsOf(string lender) =>
        Read<TasksData>(lender, Endpoints.Tasks)?.Data?.Tasks?.Values.Select(task => task.Id).OfType<string>() ?? [];

    private string LookedPath(GameMode mode) => Path.Combine(_cacheDirectory, mode.ApiName(), "borrowed.json");

    private Looked? ReadLooked(GameMode mode)
    {
        try
        {
            var path = LookedPath(mode);
            return File.Exists(path)
                ? JsonSerializer.Deserialize<Looked>(File.ReadAllText(path), PayloadStore.Json)
                : null;
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // when the other lists were last asked for, for which quests, and which of them they had
    private sealed class Looked
    {
        public DateTimeOffset CheckedAt { get; set; }
        public List<string> Ids { get; set; } = [];
        public List<string> Found { get; set; } = [];
    }
}
