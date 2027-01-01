namespace TarkovApp.TaskScreens;

/// <summary>
/// The filled share of a row's progress bar. The printed percentage is not read: the game's slashed
/// zero defeats text recognition.
/// </summary>
/// <param name="Start">First pixel inside the outline.</param>
/// <param name="Width">Length inside the outline, the same in every row of one picture.</param>
/// <param name="Filled">Filled length, with a blurred last pixel counted in part.</param>
internal sealed record ProgressBar(int Start, int Width, double Filled, bool Full)
{
    /// <summary>
    /// The percentage as the game prints it: cut off after the whole number. The fill is a whole number
    /// of pixels, so two thirds of 225 is a little over 66 and half of it a little under 50; the 0.3
    /// covers that half pixel. Any fill at all is at least 1%.
    /// </summary>
    public int Percent => Full ? 100 : Math.Clamp((int)((Filled * 100 / Width) + 0.3), Filled > 0 ? 1 : 0, 99);

    /// <summary>The fill is a plain grey; a bar that is not found must never count as an empty one.</summary>
    private static bool IsFill(Rgb colour) =>
        colour.Luminance is >= 76 and <= 102 && Math.Abs(colour.R - colour.B) <= 25;

    /// <summary>The fill's own grey, not a blur between two others.</summary>
    private static bool IsSolidFill(Rgb colour) => IsFill(colour) && colour.Luminance is >= 82 and <= 94;

    /// <summary>How much brighter than the empty part a pixel may be and still count as empty.</summary>
    private const double Noise = 4.5;

    /// <summary>Looks for the bar in the lower half of a progress cell; null when there is no clear one.</summary>
    public static ProgressBar? Find(PixelImage image, int left, int right, int top, int bottom, double s)
    {
        var cellWidth = right - left + 1;
        var height = bottom - top + 1;
        var background = Median(Enumerable.Range(top + (height / 2), height / 3).Select(y => image[left + (int)(7 * s), y].Luminance));

        // Lines of the cell with a long stretch of dark or filled pixels. A picture that was resized has
        // a pixel of neither where the fill ends, so a break of a pixel or two is passed over.
        var lines = new List<(int Y, int From, int To)>();
        var blur = Math.Max(2, (int)(2 * s));
        for (var y = top + (height / 2); y <= bottom - (int)(3 * s); y++)
        {
            var (from, to, start, last) = (0, -1, -1, -1);
            for (var x = left + (int)(3 * s); x <= right - (int)(3 * s); x++)
            {
                if (IsFill(image[x, y]) || image[x, y].Luminance < 0.6 * background)
                {
                    start = start < 0 || x - last > blur + 1 ? x : start;
                    last = x;
                    if (last - start > to - from)
                    {
                        (from, to) = (start, last);
                    }
                }
            }

            if (to - from + 1 >= 0.7 * cellWidth)
            {
                lines.Add((y, from, to));
            }
        }

        // Neighbouring lines make up the bar, which is about 14 pixels high at 2560x1440.
        var bars = new List<List<(int Y, int From, int To)>>();
        foreach (var line in lines)
        {
            if (bars.Count == 0 || bars[^1][^1].Y != line.Y - 1)
            {
                bars.Add([]);
            }

            bars[^1].Add(line);
        }

        var bar = bars
            .Where(b => b.Count >= 5 * s && b.Count <= 24 * s)
            .OrderBy(b => Math.Abs(b.Count - (13 * s)))
            .FirstOrDefault();
        if (bar is null)
        {
            return null;
        }

        // The middle line and one above and below it must tell the same.
        var readings = new[] { -(int)(2 * s), 0, (int)(2 * s) }
            .Select(offset => bar[Math.Clamp((bar.Count / 2) + offset, 0, bar.Count - 1)])
            .Select(line => Read(image, line.Y, line.From, line.To, cellWidth, background, s))
            .ToList();
        if (readings.Any(r => r is null))
        {
            return null;
        }

        var middle = readings[1]!;
        return readings.All(r => Math.Abs(r!.Filled - middle.Filled) <= Math.Max(1.5, 1.5 * s) && r.Full == middle.Full)
            ? middle
            : null;
    }

    /// <summary>Reads one line of pixels through the bar: filled from the left, then empty, nothing else.</summary>
    private static ProgressBar? Read(PixelImage image, int y, int from, int to, int cellWidth, double background, double s)
    {
        double Level(int x) => image[x, y].Luminance;
        var run = Math.Max(2, (int)(3 * s));

        // The empty part is nearly black, or on the light selected row still far darker than the cell.
        // The dark padding inside the outline is lighter than this, so it does not count as empty.
        var emptyLimit = Math.Max(11, 0.23 * background);

        // More fill or the empty part must follow: the soft shadow around the bar on the selected row
        // passes through the same grey. At 1% the fill is only a pixel or two.
        var fillStart = Enumerable.Range(from, (int)(8 * s) + 1)
            .Where(x => (IsFill(image[x, y]) && IsFill(image[x + 1, y]))
                || (IsSolidFill(image[x, y]) && (Level(x + 1) <= emptyLimit || Level(x + 2) <= emptyLimit)))
            .Cast<int?>()
            .FirstOrDefault();

        int start, end;
        double filled;
        var full = false;
        if (fillStart is { } first)
        {
            var x = first;
            while (IsFill(image[x, y]) && x <= right())
            {
                x++;
            }

            filled = x - first;
            var fillLevel = Level(first + (filled > 1 ? 1 : 0));

            // A blurred step between the two, a pixel or two wide, is counted in part.
            for (var steps = 0; steps < 2 && Level(x) > emptyLimit && Level(x) < fillLevel
                && (Level(x + 1) <= emptyLimit || Level(x + 2 - steps) <= emptyLimit); steps++, x++)
            {
                var dark = Math.Min(Level(x + 1), Level(x + 2 - steps));
                filled += Math.Clamp((Level(x) - dark) / (fillLevel - dark), 0, 1);
            }

            var emptyStart = x;
            while (x <= right() && Level(x) <= emptyLimit)
            {
                x++;
            }

            // At 2560x1440 a full bar may still end in a dark pixel, and 99% leaves two. In smaller
            // pictures one pixel does not tell them apart, so there only a bar without any counts as full.
            full = x - emptyStart <= (int)(s + 0.1);
            (start, end) = (first, x - 1);
        }
        else
        {
            var level = Median(Enumerable.Range(from + (int)(6 * s), Math.Max(1, to - from - (int)(12 * s))).Select(Level));
            bool Empty(int x) => Math.Abs(Level(x) - level) <= Noise;
            var starts = Enumerable.Range(from, (int)(8 * s) + 1).Where(x => Enumerable.Range(x, run).All(Empty)).ToList();
            var ends = Enumerable.Range(0, (int)(8 * s) + 1).Select(i => to - i).Where(x => Enumerable.Range(x - run + 1, run).All(Empty)).ToList();
            if (starts.Count == 0 || ends.Count == 0)
            {
                return null;
            }

            (start, end) = (starts[0], ends[0]);
            if (Enumerable.Range(start, end - start + 1).Count(Empty) < 0.99 * (end - start + 1))
            {
                return null;
            }

            filled = 0;
        }

        var width = end - start + 1;

        // The bar takes most of the cell: anything shorter is not a whole bar.
        return width < 0.75 * cellWidth || width > 0.95 * cellWidth || filled > width
            ? null
            : new ProgressBar(start, width, filled, full);

        int right() => to + (int)(2 * s);
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToList();
        return sorted.Count == 0 ? 0 : sorted[sorted.Count / 2];
    }
}
