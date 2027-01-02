using TarkovApp.Core;
using TarkovApp.Data;

namespace TarkovApp.App;

// The main story (docs\CONTRACT.md, "Main story"). The facts come with the app (Story\story.json); what is done
// is only what the player ticks, per mode and apart from the logs, which say nothing about the story.
public sealed partial class CompanionApp
{
    private const string OpenChapter = "open";
    private const string ActiveChapter = "active";
    private const string DoneChapter = "done";

    private async Task<IReadOnlyList<Chapter>> StoryAsync(CancellationToken cancellationToken)
    {
        var player = await PlayerAsync(cancellationToken).ConfigureAwait(false);
        lock (_state)
        {
            return Chapters(player.Data, player.Log);
        }
    }

    private async Task<IReadOnlyList<Chapter>> SetStoryAsync(Request request, CancellationToken cancellationToken)
    {
        var chapter = ChapterOf(request);
        var status = request.TextOrNull("status");
        if (status is not (OpenChapter or ActiveChapter or DoneChapter))
        {
            throw new ContractException("There is no such status.");
        }

        var player = await PlayerAsync(cancellationToken).ConfigureAwait(false);
        lock (_state)
        {
            _store.SetChapterStatus(player.Log.Account, player.Log.Mode, chapter.Id, status, ChangeTime(player.Log, chapter.Id));
            Raise("story.changed", null);
            return Chapters(player.Data, player.Log);
        }
    }

    private async Task<IReadOnlyList<Chapter>> SetStoryStepAsync(Request request, CancellationToken cancellationToken)
    {
        var chapter = ChapterOf(request);
        var stepId = request.Text("stepId");
        var done = request.Flag("done");
        if (chapter.Steps.All(step => step.Id != stepId))
        {
            throw new ContractException("The chapter has no such step.");
        }

        var player = await PlayerAsync(cancellationToken).ConfigureAwait(false);
        lock (_state)
        {
            var at = ChangeTime(player.Log, chapter.Id);
            _store.SetStoryStep(player.Log.Account, player.Log.Mode, chapter.Id, stepId, done, at);
            // whoever has done a step of it has begun the chapter
            if (done && StatusOf(chapter, Progress(player.Log)) == OpenChapter)
            {
                _store.SetChapterStatus(player.Log.Account, player.Log.Mode, chapter.Id, ActiveChapter, at);
            }

            Raise("story.changed", null);
            return Chapters(player.Data, player.Log);
        }
    }

    private static StoryChapter ChapterOf(Request request) =>
        StoryBook.Shipped.Find(request.Text("id")) ?? throw new ContractException("There is no such chapter.");

    private StoryProgress Progress(QuestLog log) =>
        StoryProgress.For(_store.LoadStory(), log.Mode, log.Account, log.ResetAt);

    // a chapter that starts by itself is under way from the beginning, until the player says otherwise
    private static string StatusOf(StoryChapter chapter, StoryProgress progress) =>
        progress.Statuses.GetValueOrDefault(chapter.Id) ?? (chapter.Automatic ? ActiveChapter : OpenChapter);

    private IReadOnlyList<Chapter> Chapters(TarkovData data, QuestLog log)
    {
        var book = StoryBook.Shipped;
        var progress = Progress(log);
        var status = book.Chapters.ToDictionary(chapter => chapter.Id, chapter => StatusOf(chapter, progress));
        return [.. book.Chapters.Select(chapter => new Chapter(
            chapter.Id,
            chapter.Name,
            status[chapter.Id],
            chapter.Automatic,
            chapter.HowToStart.Text,
            chapter.HowToStart.Confirmed,
            [.. chapter.Requires.Select(need => new ChapterNeed(
                need.Id,
                book.Find(need.Id)!.Name,
                status[need.Id] == DoneChapter || (need.When == "started" && status[need.Id] == ActiveChapter)))],
            [.. chapter.Keys.Select(key => data.Items.Get(key.Item))],
            [.. chapter.Starts.Select(start => new ChapterStart(
                StoryPins.Id(start),
                start.Map,
                data.Maps.Find(start.Map)?.Name ?? start.Map,
                start.At?[0],
                start.At?[1],
                start.At?[2],
                start.Title,
                start.Text,
                Approximate: true,
                start.Radius,
                start.Area,
                start.Confirmed))],
            [.. chapter.Steps.Select(step => new ChapterStep(
                step.Id, step.Text, step.Map, progress.Done.Contains((chapter.Id, step.Id)), step.Confirmed,
                [.. (step.Places ?? []).Select((place, index) => new StepPlace(
                    StoryPins.Id(chapter, step, index), place.Map, place.Title, place.Radius, place.Confirmed))]))],
            // the WIKI screen shows the page of a quest of the list; a chapter is none
            WikiUrl: null))];
    }

    /// <summary>The map with the places where chapters not yet begun start, and where those begun go on.</summary>
    private MapDetail WithStory(MapDetail map)
    {
        lock (_state)
        {
            var log = QuestStateBuilder.Build(_events, _settings.Mode);
            var progress = Progress(log);
            var begun = StoryBook.Shipped.Chapters
                .Where(chapter => StatusOf(chapter, progress) != OpenChapter)
                .Select(chapter => chapter.Id)
                .ToHashSet();
            var active = StoryBook.Shipped.Chapters
                .Where(chapter => StatusOf(chapter, progress) == ActiveChapter)
                .Select(chapter => chapter.Id)
                .ToHashSet();
            return map with
            {
                Pins =
                [
                    .. map.Pins,
                    .. StoryPins.On(StoryBook.Shipped, map.Map, begun),
                    .. StoryPins.Next(StoryBook.Shipped, map.Map, active, progress.Done),
                ],
            };
        }
    }
}
