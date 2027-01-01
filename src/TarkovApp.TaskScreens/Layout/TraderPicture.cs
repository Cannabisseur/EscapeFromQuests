namespace TarkovApp.TaskScreens;

/// <summary>
/// A small likeness of the trader's picture at the start of a row: rows of one trader give nearly the
/// same, those of different traders differ clearly. It says nothing but which trader it is.
/// </summary>
public static class TraderPicture
{
    /// <summary>Cells along each side of the likeness, three colour values each.</summary>
    private const int Cells = 12;

    /// <summary>
    /// The mean difference per colour value up to which two likenesses are of one trader. On real
    /// screenshots, at three sizes, one trader differed by at most 14 and two traders by at least 36.
    /// </summary>
    private const double Same = 22;

    // At 2560x1440 the picture is about 116 pixels square, its middle this far from the middles of the
    // header words around it. Only the inner part is taken, so that a small error stays inside it.
    private const double FromTrader = 5;
    private const double FromType = -107;
    private const double FromClass = -181;
    private const double Taken = 80;

    /// <summary>Whether two likenesses show the same trader.</summary>
    public static bool Alike(byte[] first, byte[] second) => Difference(first, second) < Same;

    /// <summary>The mean difference per colour value, 0 to 255.</summary>
    internal static double Difference(byte[] first, byte[] second) => first.Length != second.Length || first.Length == 0
        ? double.MaxValue
        : first.Zip(second, (a, b) => Math.Abs(a - b)).Average();

    /// <summary>Null when neither header says where the pictures are.</summary>
    internal static byte[]? Likeness(PixelImage image, TableHeader header, Band row)
    {
        // The word of the column the list is sorted by stands aside, to make room for its arrow: with all
        // three words the middle answer counts, otherwise the "Type" one first.
        var s = header.Scale;
        var places = new[] { header.Type + (FromType * s), header.Class + (FromClass * s), header.Trader + (FromTrader * s) }
            .OfType<double>()
            .ToList();
        if (places.Count == 0)
        {
            return null;
        }

        var middle = places.Count == 3 ? places.Order().ElementAt(1) : places[0];

        var side = Math.Max(Cells, (int)(Taken * s));
        var left = (int)(middle - (side / 2.0));
        var top = row.Top + ((row.Height - side) / 2);
        var likeness = new byte[Cells * Cells * 3];
        for (var cell = 0; cell < Cells * Cells; cell++)
        {
            int column = cell % Cells, line = cell / Cells;
            int red = 0, green = 0, blue = 0, count = 0;
            for (var y = top + (line * side / Cells); y < top + ((line + 1) * side / Cells); y++)
            {
                for (var x = left + (column * side / Cells); x < left + ((column + 1) * side / Cells); x++)
                {
                    var colour = image[x, y];
                    (red, green, blue, count) = (red + colour.R, green + colour.G, blue + colour.B, count + 1);
                }
            }

            likeness[3 * cell] = (byte)(red / count);
            likeness[(3 * cell) + 1] = (byte)(green / count);
            likeness[(3 * cell) + 2] = (byte)(blue / count);
        }

        return likeness;
    }
}
