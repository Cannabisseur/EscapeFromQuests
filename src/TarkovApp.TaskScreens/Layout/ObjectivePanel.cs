namespace TarkovApp.TaskScreens;

/// <summary>One objective bar of the opened quest.</summary>
/// <param name="Done">Null when tick and colour do not say the same.</param>
/// <param name="Cut">Only part of the bar is on screen.</param>
internal sealed record ObjectiveBar(string Text, bool? Done, bool Cut);

/// <summary>The objectives shown under the selected row. Ticks come from colour and shape, not from text.</summary>
internal static class ObjectivePanel
{
    /// <summary>Height of a one-line bar at 2560x1440.</summary>
    private const double BarHeight = 66;

    /// <summary>The "Objective(s)" title of the panel, when it is on screen.</summary>
    public static Word? FindTitle(IReadOnlyList<Word> words, TableHeader header) => words
        .Where(w => w.CenterY > header.Bottom
            && w.CenterX < header.Task
            && w.Text.StartsWith("Objective", StringComparison.OrdinalIgnoreCase))
        .OrderBy(w => w.Y)
        .Cast<Word?>()
        .FirstOrDefault();

    /// <param name="end">Where the next row of the list, or its bottom, begins.</param>
    /// <returns>The bars, and the lines of text under the title that stand on none of them.</returns>
    public static (List<ObjectiveBar> Bars, List<string> Strays) Find(
        PixelImage image, IReadOnlyList<Word> words, TableHeader header, Word title, double end)
    {
        var s = header.Scale;

        // Columns well inside the two ends of the bars, which are much wider than any objective text.
        var left = (int)(header.Type ?? (header.Task - (465 * s)));
        var right = (int)(header.Progress + (60 * s));
        var columns = new[] { 0, 30, 60 }.SelectMany(n => new[] { left + (int)(n * s), right - (int)(n * s) }).ToList();
        var bands = Band.Find(image, columns, (int)(title.Y + title.Height + (2 * s)), image.Height - 1, 0.2 * BarHeight * s);

        var bars = new List<Band>();
        var below = title.Y + title.Height;
        foreach (var band in bands.Where(b => b.Colour.Max > 14))
        {
            // Below the last bar comes the title of the next section, and more space than between bars.
            if (band.Top - below > (bars.Count == 0 ? 60 : 22) * s || band.Height > 4 * BarHeight * s)
            {
                break;
            }

            bars.Add(band);
            below = band.Bottom;
        }

        // Text that stands on no bar is a line that was missed, and has to be said so. The title of the
        // next section, at the same margin as this one, ends the search; objective texts are centred.
        var nextSection = words
            .Where(w => w.Y > title.Y + title.Height && Math.Abs(w.X - title.X) <= 20 * s)
            .Select(w => w.Y)
            .Append(end)
            .Min();
        var strays = Word.Lines(words.Where(w =>
                w.CentredIn(title.X + (150 * s), title.Y + title.Height, header.Progress + (115 * s), nextSection)
                && !bars.Any(bar => w.CenterY >= bar.Top && w.CenterY <= bar.Bottom)))
            .Where(line => line.Count(char.IsLetter) >= 4)
            .ToList();

        return (bars.Select(bar => Read(image, words, bar, left, right, s)).ToList(), strays);
    }

    private static ObjectiveBar Read(PixelImage image, IReadOnlyList<Word> words, Band bar, int left, int right, double s)
    {
        var (count, minX, maxX, minY, maxY) = (0, int.MaxValue, 0, int.MaxValue, 0);
        for (var y = bar.Top; y <= bar.Bottom; y++)
        {
            for (var x = left; x <= right; x++)
            {
                // The light blue of the tick; nothing else on a bar is this blue.
                var colour = image[x, y];
                if (colour.B >= 150 && colour.B - colour.R >= 60)
                {
                    count++;
                    minX = Math.Min(minX, x);
                    maxX = Math.Max(maxX, x);
                    minY = Math.Min(minY, y);
                    maxY = Math.Max(maxY, y);
                }
            }
        }

        var tick = count >= 40 * s * s && maxX - minX <= 55 * s && maxY - minY <= 40 * s;
        var noTick = count < 10 * s * s;
        var blue = bar.Colour.B - bar.Colour.R >= 10;
        var grey = Math.Abs(bar.Colour.B - bar.Colour.R) < 10;
        bool? done = tick && blue ? true : noTick && grey ? false : null;

        var text = words
            .Where(w => w.CentredIn(left, bar.Top, right, bar.Bottom))
            .Where(w => count == 0 || w.Right < minX - (2 * s) || w.X > maxX + (2 * s))
            .OrderBy(w => w.X)
            .ToList();

        // The icon in front of the text is sometimes read as a letter of its own.
        if (text.Count > 1 && text[0].Text.Length <= 2 && text[1].X - text[0].Right > 16 * s)
        {
            text.RemoveAt(0);
        }

        return new ObjectiveBar(Word.Join(text), done, bar.Height < 0.85 * BarHeight * s);
    }
}
