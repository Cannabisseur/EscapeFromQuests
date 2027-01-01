namespace TarkovApp.TaskScreens;

/// <summary>
/// Reads quest progress from a screenshot of the character's Tasks screen. The picture is only read,
/// nothing leaves the PC, and only what stands in the task list is ever returned.
/// </summary>
public static class TaskScreenReader
{
    /// <summary>Room around each name on the sheet that is read a second time.</summary>
    private const int Margin = 40;

    /// <param name="imagePath">A screenshot file. It is opened for reading only.</param>
    /// <param name="knownQuests">The quests names are matched against, with their objective texts.</param>
    /// <exception cref="InvalidDataException">
    /// The file is not a readable picture, for example because the game is still writing it.
    /// </exception>
    /// <exception cref="InvalidOperationException">Windows has no text recognition language.</exception>
    public static async Task<TaskScreenResult> ReadAsync(
        string imagePath, IReadOnlyList<KnownQuest> knownQuests, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(knownQuests);
        var image = await PixelImage.LoadAsync(imagePath, cancellationToken);
        return await ReadAsync(image, knownQuests, cancellationToken);
    }

    internal static async Task<TaskScreenResult> ReadAsync(
        PixelImage image, IReadOnlyList<KnownQuest> knownQuests, CancellationToken cancellationToken = default)
    {
        var words = await TextRecognition.ReadAsync(image, cancellationToken);
        if (TableHeader.Find(words) is not { } header)
        {
            return NotRecognised("The headers of the task list are not on screen.");
        }

        var rows = TableRows.Find(image, header);
        var title = ObjectivePanel.FindTitle(words, header);
        if (rows.Full.Count == 0 && rows.Partial.Count == 0 && title is null)
        {
            return NotRecognised("There are no rows below the headers.");
        }

        var s = header.Scale;
        var columns = TableColumns.Find(image, header, rows.Full);
        var quests = knownQuests.DistinctBy(q => q.Id).ToDictionary(q => q.Id);
        var entries = quests.Values.Select(q => new Entry(q.Id, q.Name)).ToList();

        string Cell(Band row, int left, int right) =>
            Word.Join(words.Where(w => w.CentredIn(left, row.Top, right, row.Bottom)));

        // A second look at every name, and at the status words the first one did not make out.
        var statuses = rows.Full.Select(row => Status(Cell(row, columns.StatusLeft, columns.ProgressLeft))).ToList();
        var unsure = Enumerable.Range(0, rows.Full.Count).Where(i => !IsStatus(statuses[i])).ToList();
        var inset = (int)(10 * s);
        Area Within(Band row, int left, int right) => new(
            left + (int)(6 * s), row.Top + inset, Math.Max(1, right - left - (int)(12 * s)), Math.Max(1, row.Height - (2 * inset)));
        var again = await ReadAgainAsync(
            image,
            [
                .. rows.Full.Select(row => Within(row, columns.NameLeft, columns.LocationLeft)),
                .. unsure.Select(i => Within(rows.Full[i], columns.StatusLeft, columns.ProgressLeft)),
            ],
            s,
            cancellationToken);
        for (var n = 0; n < unsure.Count; n++)
        {
            var second = Status(again[rows.Full.Count + n]);
            if (IsStatus(second) || statuses[unsure[n]].Length == 0)
            {
                statuses[unsure[n]] = second;
            }
        }

        var skipped = new List<SkippedLine>();
        foreach (var row in rows.Partial)
        {
            var name = Cell(row, columns.NameLeft, columns.LocationLeft);
            skipped.Add(new SkippedLine(name.Length > 0 ? name : null, SkipReason.CutOff));
        }

        // A status word outside every row found belongs to a row that was missed, for example because
        // something lies over part of it. It stands alone and in the middle of its column, unlike the
        // same word in the opened quest's description, which runs right through there.
        bool InStatusColumn(Word w) =>
            w.CentredIn(columns.StatusLeft, header.Bottom, columns.ProgressLeft, image.Height - (50 * s));
        foreach (var word in words.Where(w =>
            InStatusColumn(w)
            && Math.Abs(w.CenterX - header.Status) <= 20 * s
            && IsStatus(Status(w.Text))
            && !words.Any(o => o != w && InStatusColumn(o) && o.Text.Any(char.IsLetterOrDigit)
                && Math.Abs(o.CenterY - w.CenterY) <= 12 * s)
            && !rows.Full.Concat(rows.Partial).Any(b => w.CenterY >= b.Top && w.CenterY <= b.Bottom)))
        {
            var name = Word.Join(words.Where(w => w.CentredIn(
                columns.NameLeft, word.CenterY - (30 * s), columns.LocationLeft, word.CenterY + (30 * s))));
            skipped.Add(new SkippedLine(name.Length > 0 ? name : null, SkipReason.RowOutlineUnclear));
        }

        var found = new List<(TaskRow Row, ProgressBar? Bar, Band Band)>();
        for (var i = 0; i < rows.Full.Count; i++)
        {
            var row = rows.Full[i];
            var name = Cell(row, columns.NameLeft, columns.LocationLeft);
            var location = Cell(row, columns.LocationLeft, columns.StatusLeft);
            var status = statuses[i];
            var bar = ProgressBar.Find(image, columns.ProgressLeft, columns.ProgressRight, row.Top, row.Bottom, s);
            if (name.Length == 0 && again[i].Length == 0)
            {
                skipped.Add(new SkippedLine(null, SkipReason.TextNotRead));
                continue;
            }

            var result = TextMatcher.Combine(name, again[i], entries);
            if (status.Length == 0 && bar is null)
            {
                // Neither a status nor a bar: whatever this is, it is not taken for a task.
                skipped.Add(new SkippedLine(result.Text, SkipReason.RowOutlineUnclear));
                continue;
            }

            // The selected row is light; the others are nearly black.
            var opened = Enumerable.Range(1, 5)
                .Select(n => image[columns.LocationLeft - (int)(30 * s), row.Top + (row.Height * n / 6)].Luminance)
                .Order()
                .ElementAt(2) > 80;

            found.Add((
                new TaskRow(
                    result.Text,
                    result.Match,
                    result.Id,
                    result.Id is null ? null : quests[result.Id].Name,
                    result.CandidateIds,
                    location.Length > 0 ? location : null,
                    status.Length > 0 ? status : null,
                    bar?.Percent,
                    result.Confidence,
                    opened,
                    [],
                    TraderPicture.Likeness(image, header, row)),
                bar,
                row));
        }

        var checkedRows = CheckBars(found, s, skipped);
        var panelEnd = rows.Full
            .Where(b => title is { } t && b.Top > t.Y)
            .Select(b => (double)b.Top)
            .Append(image.Height - (50 * s))
            .Min();
        ReadObjectives(image, words, header, title, panelEnd, checkedRows, quests, skipped);
        return new TaskScreenResult(true, checkedRows, skipped);
    }

    private static TaskScreenResult NotRecognised(string reason) => new(false, [], [], reason);

    /// <summary>All bars start and end at the same place; one that does not was not measured right.</summary>
    private static List<TaskRow> CheckBars(
        List<(TaskRow Row, ProgressBar? Bar, Band Band)> found, double s, List<SkippedLine> skipped)
    {
        var bars = found.Where(f => f.Bar is not null).Select(f => f.Bar!).ToList();
        int Middle(Func<ProgressBar, int> value) => bars.Select(value).Order().ElementAt(bars.Count / 2);
        var start = bars.Count > 0 ? Middle(b => b.Start) : 0;
        var width = bars.Count > 0 ? Middle(b => b.Width) : 0;

        var rows = new List<TaskRow>();
        foreach (var (row, bar, _) in found)
        {
            var sound = bar is not null
                && (bars.Count < 3 || (Math.Abs(bar.Start - start) <= 3 * s && Math.Abs(bar.Width - width) <= 3 * s));
            if (!sound)
            {
                skipped.Add(new SkippedLine(row.Name, SkipReason.ProgressBarNotRead));
            }

            rows.Add(sound ? row : row with { Percent = null, Confidence = Math.Min(row.Confidence, 0.5) });
        }

        return rows;
    }

    /// <summary>Adds the objectives to the opened row, or lists them as skipped when it cannot be told.</summary>
    private static void ReadObjectives(
        PixelImage image,
        IReadOnlyList<Word> words,
        TableHeader header,
        Word? title,
        double panelEnd,
        List<TaskRow> rows,
        Dictionary<string, KnownQuest> quests,
        List<SkippedLine> skipped)
    {
        if (title is not { } found)
        {
            return;
        }

        var opened = rows.Where(r => r.Opened).ToList();
        var (bars, strays) = ObjectivePanel.Find(image, words, header, found, panelEnd);
        skipped.AddRange(strays.Select(text => new SkippedLine(
            text, opened.Count != 1 ? SkipReason.QuestRowNotVisible : SkipReason.RowOutlineUnclear)));
        var lines = new List<(string Text, bool Done)>();
        foreach (var bar in bars)
        {
            SkipReason? reason = opened.Count != 1 ? SkipReason.QuestRowNotVisible
                : bar.Cut ? SkipReason.CutOff
                : bar.Done is null ? SkipReason.TickUnclear
                : bar.Text.Length == 0 ? SkipReason.TextNotRead
                : null;
            if (reason is { } why)
            {
                skipped.Add(new SkippedLine(bar.Text.Length > 0 ? bar.Text : null, why));
            }
            else
            {
                lines.Add((bar.Text, bar.Done!.Value));
            }
        }

        if (opened.Count != 1)
        {
            return;
        }

        var row = opened[0];
        var quest = row.QuestId is { } id ? quests[id] : null;
        rows[rows.IndexOf(row)] = row with { Objectives = Match(lines, quest, row.Match) };
    }

    private static List<ObjectiveLine> Match(List<(string Text, bool Done)> lines, KnownQuest? quest, TextMatch row)
    {
        if (quest is null)
        {
            // Without a sure quest there is nothing to match against.
            return lines.Select(l => new ObjectiveLine(l.Text, row, null, l.Done, 0.5)).ToList();
        }

        var entries = quest.Objectives.Select(o => new Entry(o.Id, o.Text)).ToList();
        var results = lines.Select(l => TextMatcher.MatchObjective(l.Text, entries)).ToList();
        var matched = lines
            .Select((l, i) => new ObjectiveLine(l.Text, results[i].Match, results[i].Id, l.Done, results[i].Confidence))
            .ToList();

        // Objectives with the same text can only be told apart when it makes no difference: as many
        // lines as objectives, all ticked alike.
        foreach (var twins in entries.GroupBy(e => e.Key).Where(g => g.Count() > 1))
        {
            var ids = twins.Select(e => e.Id).ToList();
            var at = Enumerable.Range(0, lines.Count).Where(i => results[i].CandidateIds.Intersect(ids).Any()).ToList();
            if (at.Count == ids.Count && at.Select(i => lines[i].Done).Distinct().Count() == 1)
            {
                for (var n = 0; n < at.Count; n++)
                {
                    matched[at[n]] = matched[at[n]] with { Match = TextMatch.Matched, ObjectiveId = ids[n], Confidence = 0.7 };
                }
            }
        }

        // Two lines cannot be the same objective.
        var repeated = matched.Where(m => m.ObjectiveId is not null).GroupBy(m => m.ObjectiveId).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        return matched
            .Select(m => m.ObjectiveId is not null && repeated.Contains(m.ObjectiveId)
                ? m with { Match = TextMatch.Unclear, ObjectiveId = null, Confidence = 0.3 }
                : m)
            .ToList();
    }

    /// <summary>A part of the picture to be read on its own.</summary>
    private readonly record struct Area(int Left, int Top, int Width, int Height);

    /// <summary>
    /// Reads areas of the picture once more, each cut out, enlarged and made dark on light. A name the
    /// two readings disagree on is not trusted.
    /// </summary>
    private static async Task<List<string>> ReadAgainAsync(
        PixelImage image, IReadOnlyList<Area> areas, double s, CancellationToken cancellationToken)
    {
        if (areas.Count == 0)
        {
            return [];
        }

        // Twice the size of the text at 2560x1440, as far as the recogniser takes it.
        var limit = TextRecognition.LargestSide - ((areas.Count + 1) * Margin);
        var widest = areas.Max(a => a.Width);
        var zoom = Math.Min(Math.Clamp(2 / s, 1, 3), Math.Min((double)limit / areas.Sum(a => a.Height), (double)limit / widest));

        var sheet = PixelImage.Blank(
            (int)(widest * zoom) + (2 * Margin), areas.Sum(a => (int)(a.Height * zoom) + Margin) + Margin, 255);
        var slots = new List<(int Top, int Bottom)>();
        var y = Margin;
        foreach (var area in areas)
        {
            // Light text on a dark cell is turned over; the selected row is already dark on light.
            var dark = image[area.Left + (int)(2 * s), area.Top + (area.Height / 2)].Luminance < 80;
            image.DrawInto(sheet, area.Left, area.Top, area.Width, area.Height, Margin, y, zoom, invert: dark);
            slots.Add((y, y + (int)(area.Height * zoom)));
            y += (int)(area.Height * zoom) + Margin;
        }

        var words = await TextRecognition.ReadAsync(sheet, cancellationToken);
        return slots
            .Select(slot => Word.Join(words.Where(w => w.CenterY >= slot.Top - (Margin / 2) && w.CenterY <= slot.Bottom + (Margin / 2))))
            .ToList();
    }

    private static bool IsStatus(string status) => status is "active!" or "completed" or "failed";

    /// <summary>"active!" is often read with the mark as a letter.</summary>
    private static string Status(string read)
    {
        var letters = new string(read.Where(char.IsLetter).ToArray()).ToLowerInvariant();
        if (letters is "active" or "activel" or "activei" or "activ")
        {
            return "active!";
        }

        foreach (var known in new[] { "completed", "failed" })
        {
            if (TextMatcher.Distance(letters, known) <= 1)
            {
                return known;
            }
        }

        return read;
    }
}
