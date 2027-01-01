namespace TarkovApp.TaskScreens;

/// <summary>A quest the caller knows, with its objective texts in English as the game writes them.</summary>
public sealed record KnownQuest(string Id, string Name, IReadOnlyList<KnownObjective> Objectives);

public sealed record KnownObjective(string Id, string Text);

/// <summary>How far a piece of read text could be tied to something the caller knows.</summary>
public enum TextMatch
{
    /// <summary>Exactly one known entry fits.</summary>
    Matched,

    /// <summary>Nothing known is close: the text as read is all there is.</summary>
    Unknown,

    /// <summary>Something is close, several fit, or two readings differ. Show it, but do not import it.</summary>
    Unclear,
}

/// <summary>A fully visible row of the task list.</summary>
/// <param name="Name">The quest name as read from the picture.</param>
/// <param name="QuestId">Set only when <paramref name="Match"/> is <see cref="TextMatch.Matched"/>.</param>
/// <param name="CandidateIds">The quests an unclear name could mean.</param>
/// <param name="Status">"active!", "completed", "failed", or the text as read.</param>
/// <param name="Percent">Measured from the progress bar, 0 to 100; null when the bar could not be measured.</param>
/// <param name="Confidence">0 to 1.</param>
/// <param name="Opened">The row is selected and its details are shown.</param>
/// <param name="Objectives">Empty unless the row is opened.</param>
/// <param name="TraderPicture">A small likeness of the row's trader picture, to tell traders apart; null when not taken.</param>
public sealed record TaskRow(
    string Name,
    TextMatch Match,
    string? QuestId,
    string? QuestName,
    IReadOnlyList<string> CandidateIds,
    string? Location,
    string? Status,
    int? Percent,
    double Confidence,
    bool Opened,
    IReadOnlyList<ObjectiveLine> Objectives,
    byte[]? TraderPicture = null);

/// <summary>An objective of the opened quest whose tick state could be seen.</summary>
/// <param name="Text">As read from the picture.</param>
/// <param name="ObjectiveId">Set only when <paramref name="Match"/> is <see cref="TextMatch.Matched"/>.</param>
public sealed record ObjectiveLine(
    string Text,
    TextMatch Match,
    string? ObjectiveId,
    bool Done,
    double Confidence);

public enum SkipReason
{
    /// <summary>Only part of the row or line is on screen.</summary>
    CutOff,

    /// <summary>No name or objective text could be read.</summary>
    TextNotRead,

    /// <summary>The row is reported, but without a percentage.</summary>
    ProgressBarNotRead,

    /// <summary>The tick and the colour of an objective bar do not agree, or neither can be made out.</summary>
    TickUnclear,

    /// <summary>Objectives are on screen, but not the row of the quest they belong to.</summary>
    QuestRowNotVisible,

    /// <summary>A row or objective line whose outline could not be made out.</summary>
    RowOutlineUnclear,
}

/// <summary>Something on screen that was not reported, or not completely.</summary>
/// <param name="Text">What could be read of it, if anything.</param>
public sealed record SkippedLine(string? Text, SkipReason Reason);

/// <param name="IsTaskScreen">The picture is the character's Tasks screen.</param>
/// <param name="NotRecognised">Why it was not taken for that screen; null when it was.</param>
public sealed record TaskScreenResult(
    bool IsTaskScreen,
    IReadOnlyList<TaskRow> Rows,
    IReadOnlyList<SkippedLine> Skipped,
    string? NotRecognised = null);
