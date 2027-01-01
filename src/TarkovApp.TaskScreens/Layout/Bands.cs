namespace TarkovApp.TaskScreens;

/// <summary>A stretch of pixels of one colour down a column, Top and Bottom included.</summary>
internal readonly record struct Band(int Top, int Bottom, Rgb Colour)
{
    public int Height => Bottom - Top + 1;

    public double Middle => (Top + Bottom) / 2.0;

    /// <summary>
    /// Splits a column of the picture into stretches of one colour. A sudden change starts a new one;
    /// a slow one, such as the shading at the ends of a list, does not.
    /// </summary>
    public static List<Band> Find(PixelImage image, int x, int top, int bottom, double minHeight) =>
        Find(y => Sample(image, x, y), top, Math.Min(bottom, image.Height - 1), minHeight);

    /// <summary>
    /// The same for something wide, looked at in several columns at once: the middle value of each line
    /// is not thrown by a spot in one of them, such as a background showing through.
    /// </summary>
    public static List<Band> Find(PixelImage image, IReadOnlyList<int> columns, int top, int bottom, double minHeight) =>
        Find(
            y =>
            {
                var samples = columns.Select(x => Sample(image, x, y)).ToList();
                int Middle(Func<Rgb, int> channel) => samples.Select(channel).Order().ElementAt(samples.Count / 2);
                return new Rgb(Middle(c => c.R), Middle(c => c.G), Middle(c => c.B));
            },
            top,
            Math.Min(bottom, image.Height - 1),
            minHeight);

    /// <summary>
    /// The bands seen in two columns alike. One column alone could run through text or a picture.
    /// </summary>
    public static List<Band> Agreeing(PixelImage image, int x, int otherX, int top, int bottom, double minHeight, double tolerance)
    {
        var other = Find(image, otherX, top, bottom, minHeight);
        return Find(image, x, top, bottom, minHeight)
            .Where(a => other.Any(b => Math.Abs(a.Top - b.Top) <= tolerance && Math.Abs(a.Bottom - b.Bottom) <= tolerance))
            .ToList();
    }

    private static List<Band> Find(Func<int, Rgb> colourAt, int top, int bottom, double minHeight)
    {
        var bands = new List<Band>();
        var start = Math.Max(top, 0);
        var previous = colourAt(start);
        for (var y = start + 1; y <= bottom + 1; y++)
        {
            var colour = y <= bottom ? colourAt(y) : default;
            if (y > bottom || colour.Difference(previous) > 15)
            {
                if (y - start >= Math.Max(minHeight, 1))
                {
                    bands.Add(new Band(start, y - 1, colourAt((start + y - 1) / 2)));
                }

                start = y;
            }

            previous = colour;
        }

        return bands;
    }

    private static Rgb Sample(PixelImage image, int x, int y)
    {
        Rgb a = image[x - 1, y], b = image[x, y], c = image[x + 1, y];
        return new Rgb((a.R + b.R + c.R) / 3, (a.G + b.G + c.G) / 3, (a.B + b.B + c.B) / 3);
    }
}
