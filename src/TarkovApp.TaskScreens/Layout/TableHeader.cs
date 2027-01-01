namespace TarkovApp.TaskScreens;

/// <summary>
/// The column headers of the character's task list. Their words are what tells this screen apart: a
/// trader's task screen has none. Everything else is laid out from where they are.
/// </summary>
/// <param name="CenterY">Height of the header words in the picture.</param>
/// <param name="Trader">Centre of the header word, when it was read. The same for the other columns.</param>
/// <param name="Scale">Size of the interface; 1 as drawn at 2560x1440.</param>
internal sealed record TableHeader(
    double CenterY,
    double? Trader,
    double? Type,
    double? Class,
    double Task,
    double Location,
    double Status,
    double Progress,
    double Scale)
{
    /// <summary>Distance from "Status" to "Progress" at 2560x1440.</summary>
    private const double StatusToProgress = 234.5;

    /// <summary>Where the first row starts.</summary>
    public double Bottom => CenterY + (24 * Scale);

    public static TableHeader? Find(IReadOnlyList<Word> words)
    {
        foreach (var progress in words.Where(w => Is(w, "progress")))
        {
            // Each header is the nearest of its word to the left on the same line.
            Word? Left(string label, double of) => words
                .Where(w => Is(w, label) && w.CenterX < of && Math.Abs(w.CenterY - progress.CenterY) <= progress.Height)
                .OrderByDescending(w => w.CenterX)
                .Cast<Word?>()
                .FirstOrDefault();

            if (Left("status", progress.X) is not { } status
                || Left("location", status.X) is not { } location
                || Left("task", location.X) is not { } task)
            {
                continue;
            }

            var toProgress = progress.CenterX - status.CenterX;
            var toStatus = status.CenterX - location.CenterX;
            var toLocation = location.CenterX - task.CenterX;
            var scale = toProgress / StatusToProgress;
            if (scale is < 0.3 or > 3
                || toProgress / toStatus is < 0.75 or > 1.6
                || toLocation / toProgress is < 1.2 or > 2.6)
            {
                continue;
            }

            var type = Left("type", task.X);
            return new TableHeader(
                progress.CenterY,
                Left("trader", type?.X ?? task.X)?.CenterX,
                type?.CenterX,
                Left("class", task.X)?.CenterX,
                task.CenterX,
                location.CenterX,
                status.CenterX,
                progress.CenterX,
                scale);
        }

        return null;
    }

    private static bool Is(Word word, string label)
    {
        // Arrows and punctuation go; a sort arrow may still arrive as one letter at the end.
        var letters = new string(word.Text.Where(char.IsLetter).ToArray()).ToLowerInvariant();
        return letters == label
            || (letters.Length == label.Length + 1 && letters.StartsWith(label, StringComparison.Ordinal))
            || (label.Length >= 5 && TextMatcher.Distance(letters, label) <= 1);
    }
}
