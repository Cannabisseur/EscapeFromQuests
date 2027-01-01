namespace MapCheck;

/// <summary>A pin's label at image coordinates.</summary>
internal sealed record Name(string Text, double X, double Y, string Anchor);

/// <summary>
/// Puts names beside their pins: to the left near the right edge, and lower when another name is already there.
/// </summary>
internal sealed class Names(double unit, double rightEdge)
{
    private readonly List<(double From, double To, double Line)> _taken = [];

    public Name Place(string text, double x, double y)
    {
        var left = x > rightEdge;
        var at = x + ((left ? -0.9 : 0.9) * unit);
        var width = text.Length * 0.65 * unit; // a rough width of the text at its size
        var (from, to) = left ? (at - width, at) : (at, at + width);
        var line = y + (0.45 * unit);
        while (_taken.Any(other => Math.Abs(other.Line - line) < 1.3 * unit && from < other.To && to > other.From))
        {
            line += 1.3 * unit;
        }

        _taken.Add((from, to, line));
        return new Name(text, at, line, left ? "end" : "start");
    }
}
