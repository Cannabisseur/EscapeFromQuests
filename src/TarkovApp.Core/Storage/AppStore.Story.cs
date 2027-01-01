namespace TarkovApp.Core;

/// <summary>The story ticks made by hand. The game's logs say nothing about the story, so a re-read keeps them.</summary>
public sealed partial class AppStore
{
    private const string StorySchema = """
        CREATE TABLE IF NOT EXISTS story_chapters (
            account TEXT NOT NULL, mode TEXT NOT NULL, chapter_id TEXT NOT NULL, status TEXT NOT NULL,
            changed_at TEXT NOT NULL, PRIMARY KEY (account, mode, chapter_id));
        CREATE TABLE IF NOT EXISTS story_steps (
            account TEXT NOT NULL, mode TEXT NOT NULL, chapter_id TEXT NOT NULL, step_id TEXT NOT NULL,
            done INTEGER NOT NULL, changed_at TEXT NOT NULL, PRIMARY KEY (account, mode, chapter_id, step_id));
        """;

    public StoryMarks LoadStory() => new(
        Query(
            "SELECT account, mode, chapter_id, status, changed_at FROM story_chapters",
            r => new ChapterMark(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), Time(r.GetString(4)))),
        Query(
            "SELECT account, mode, chapter_id, step_id, done, changed_at FROM story_steps",
            r => new StepMark(
                r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt64(4) != 0, Time(r.GetString(5)))));

    public void SetChapterStatus(string? account, string mode, string chapterId, string status, DateTimeOffset at) =>
        Execute(
            "INSERT OR REPLACE INTO story_chapters (account, mode, chapter_id, status, changed_at) "
            + "VALUES ($account, $mode, $chapter, $status, $at)",
            ("$account", account ?? string.Empty),
            ("$mode", mode),
            ("$chapter", chapterId),
            ("$status", status),
            ("$at", Stamp(at)));

    public void SetStoryStep(string? account, string mode, string chapterId, string stepId, bool done, DateTimeOffset at) =>
        Execute(
            "INSERT OR REPLACE INTO story_steps (account, mode, chapter_id, step_id, done, changed_at) "
            + "VALUES ($account, $mode, $chapter, $step, $done, $at)",
            ("$account", account ?? string.Empty),
            ("$mode", mode),
            ("$chapter", chapterId),
            ("$step", stepId),
            ("$done", done ? 1 : 0),
            ("$at", Stamp(at)));
}
