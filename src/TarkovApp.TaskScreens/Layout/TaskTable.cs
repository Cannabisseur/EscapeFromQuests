namespace TarkovApp.TaskScreens;

/// <summary>The rows of the list: those fully on screen and those cut off at its top or bottom.</summary>
internal sealed record TableRows(IReadOnlyList<Band> Full, IReadOnlyList<Band> Partial)
{
    /// <summary>Height of a row, without the gap, at 2560x1440.</summary>
    private const double RowHeight = 133.5;

    public static TableRows Find(PixelImage image, TableHeader header)
    {
        var s = header.Scale;
        var expected = RowHeight * s;

        // The status column: each cell is one even colour, also in the selected row, and the strips on
        // both sides of its word are free of text.
        var bands = Band.Agreeing(
            image,
            (int)(header.Status - (80 * s)),
            (int)(header.Status + (80 * s)),
            (int)(header.CenterY + (14 * s)),
            image.Height - 1,
            minHeight: 0.15 * expected,
            tolerance: 4 * s);

        // Nearly black is the gap between cells or the background of the opened quest, not a cell. The
        // game's bottom bar covers the last part of the picture.
        var cells = bands.Where(b => b.Colour.Max > 14 && b.Top < image.Height - (50 * s)).ToList();

        var likely = cells.Where(b => b.Height >= 0.9 * expected && b.Height <= 1.1 * expected).Select(b => b.Height).Order().ToList();
        var height = likely.Count > 0 ? likely[likely.Count / 2] : expected;

        var full = cells.Where(b => b.Height >= 0.95 * height && b.Height <= 1.06 * height).ToList();
        var partial = cells
            .Where(b => b.Height < 0.95 * height
                && (b.Top <= header.Bottom + (8 * s) || full.Any(f => b.Top > f.Bottom && b.Top - f.Bottom <= 12 * s)))
            .ToList();
        return new TableRows(full, partial);
    }
}

/// <summary>Where the columns that are read start and end.</summary>
internal sealed record TableColumns(int NameLeft, int LocationLeft, int StatusLeft, int ProgressLeft, int ProgressRight)
{
    public static TableColumns Find(PixelImage image, TableHeader header, IReadOnlyList<Band> rows)
    {
        var s = header.Scale;

        // Where the headers put them: the middle columns are centred under their words.
        var statusLeft = (header.Location + header.Status) / 2;
        var locationLeft = (2 * header.Location) - statusLeft;
        var progressLeft = (2 * header.Status) - statusLeft;
        var progressRight = (2 * header.Progress) - progressLeft;
        var nameLeft = (header.Class ?? header.Type) is { } icon ? icon + (37 * s) : header.Task - (340 * s);

        // Where the picture shows the line between two cells, take that.
        int Line(double estimate) => FindLine(image, rows, estimate, s) ?? (int)Math.Round(estimate);

        return new TableColumns(Line(nameLeft), Line(locationLeft), Line(statusLeft), Line(progressLeft), Line(progressRight));
    }

    private static int? FindLine(PixelImage image, IReadOnlyList<Band> rows, double estimate, double s)
    {
        if (rows.Count == 0)
        {
            return null;
        }

        var heights = rows
            .SelectMany(row => Enumerable.Range(1, 9).Select(i => row.Top + (row.Height * i / 10)))
            .ToList();

        // How much a column differs from what lies on both sides of it, row by row: the selected row is
        // light and the others dark, so their colours must not be mixed. The middle value leaves out
        // text and the bar's own outline, which only some heights run into.
        var reach = Math.Max(3, (int)(5 * s));
        var found = Enumerable.Range((int)(estimate - (16 * s)), (int)(32 * s) + 1)
            .Select(x => (X: x, Contrast: heights
                .Select(y => Math.Min(image[x, y].Difference(image[x - reach, y]), image[x, y].Difference(image[x + reach, y])))
                .Order()
                .ElementAt(heights.Count / 2)))
            .ToList();
        var strongest = found.Count > 0 ? found.Max(f => f.Contrast) : 0;
        return strongest < 12 ? null : (int)Math.Round(found.Where(f => f.Contrast >= 0.8 * strongest).Average(f => f.X));
    }
}
