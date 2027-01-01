namespace TarkovApp.Core;

/// <summary>A chapter's status set by hand. <paramref name="Account"/> is "" when no account was known.</summary>
public sealed record ChapterMark(string Account, string Mode, string ChapterId, string Status, DateTimeOffset At);

/// <summary>A step ticked or unticked by hand. <paramref name="Account"/> is "" when no account was known.</summary>
public sealed record StepMark(string Account, string Mode, string ChapterId, string StepId, bool Done, DateTimeOffset At);

public sealed record StoryMarks(IReadOnlyList<ChapterMark> Chapters, IReadOnlyList<StepMark> Steps);

/// <summary>What the player has marked of the story in one mode, for the present character.</summary>
public sealed record StoryProgress(
    IReadOnlyDictionary<string, string> Statuses, IReadOnlySet<(string Chapter, string Step)> Done)
{
    /// <summary>The same entries count as for the stash: see <see cref="Stash.For"/>.</summary>
    public static StoryProgress For(StoryMarks marks, string mode, string? account, DateTimeOffset? resetAt)
    {
        ArgumentNullException.ThrowIfNull(marks);
        bool Holds(string entryAccount, string entryMode, DateTimeOffset at) =>
            entryMode == mode
            && (account is null || entryAccount == account || entryAccount.Length == 0)
            && (resetAt is null || at >= resetAt);

        return new StoryProgress(
            marks.Chapters.Where(mark => Holds(mark.Account, mark.Mode, mark.At))
                .GroupBy(mark => mark.ChapterId, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.MaxBy(mark => mark.At)!.Status, StringComparer.Ordinal),
            marks.Steps.Where(mark => Holds(mark.Account, mark.Mode, mark.At))
                .GroupBy(mark => (mark.ChapterId, mark.StepId))
                .Where(group => group.MaxBy(mark => mark.At)!.Done)
                .Select(group => group.Key)
                .ToHashSet());
    }
}
