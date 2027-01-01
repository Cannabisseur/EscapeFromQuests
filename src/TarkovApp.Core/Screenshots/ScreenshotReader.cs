using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;

namespace TarkovApp.Core;

/// <summary>The position and view direction in a screenshot's file name, in world coordinates.</summary>
/// <param name="TakenLocal">Local time from the name, to the minute.</param>
/// <param name="Number">The counter in brackets at the end of the name.</param>
public sealed record ScreenshotPosition(
    double X,
    double Y,
    double Z,
    double Qx,
    double Qy,
    double Qz,
    double Qw,
    DateTime TakenLocal,
    int Number)
{
    /// <summary>Heading in degrees, 0 to 360, measured from +z towards +x.</summary>
    /// <remarks>Written so that the length of the quaternion does not matter: older names round it to one decimal.</remarks>
    public double Yaw =>
        ((Math.Atan2(2 * ((Qx * Qz) + (Qw * Qy)), (Qw * Qw) - (Qx * Qx) - (Qy * Qy) + (Qz * Qz)) * 180 / Math.PI) + 360) % 360;
}

/// <param name="WrittenAt">Write time of the file: gives the seconds that the name lacks.</param>
public sealed record Screenshot(string FileName, ScreenshotPosition Position, DateTimeOffset WrittenAt);

public static partial class ScreenshotReader
{
    private const string Number = @"-?\d+(?:\.\d+)?(?:[eE][+-]?\d+)?";

    /// <summary>
    /// "2026-01-31[18-05]_x, y, z_qx, qy, qz, qw_t (n).png". False for other names, among them
    /// screenshots without a position. Only the name is looked at, never the file.
    /// </summary>
    public static bool TryParse(string fileName, [NotNullWhen(true)] out ScreenshotPosition? position)
    {
        position = null;
        var match = Name().Match(Path.GetFileName(fileName));
        if (!match.Success
            || !DateTime.TryParseExact(
                match.Groups["time"].Value,
                "yyyy-MM-dd'['HH-mm']'",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var taken))
        {
            return false;
        }

        double Value(string group) =>
            double.Parse(match.Groups[group].ValueSpan, NumberStyles.Float, CultureInfo.InvariantCulture);

        var number = 0;
        if (match.Groups["n"].Success)
        {
            _ = int.TryParse(match.Groups["n"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out number);
        }

        position = new ScreenshotPosition(
            Value("x"), Value("y"), Value("z"), Value("qx"), Value("qy"), Value("qz"), Value("qw"), taken, number);
        return true;
    }

    [GeneratedRegex(
        @"^(?<time>\d{4}-\d{2}-\d{2}\[\d{2}-\d{2}\])" +
        "_(?<x>" + Number + "), (?<y>" + Number + "), (?<z>" + Number + ")" +
        "_(?<qx>" + Number + "), (?<qy>" + Number + "), (?<qz>" + Number + "), (?<qw>" + Number + ")" +
        "(?:_" + Number + ")*" +
        @"(?: \((?<n>\d+)\))?\.png$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Name();
}

/// <summary>
/// Reports new screenshots whose name carries a position. Looks at names and times only; the folder
/// is never written to and the pictures are never opened.
/// </summary>
public sealed class ScreenshotWatcher : IDisposable
{
    private readonly string _folder;
    private readonly Action<Screenshot> _onScreenshot;
    private readonly Action<Exception>? _onError;
    private readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _gate = new();
    private Timer? _timer;

    private ScreenshotWatcher(string folder, Action<Screenshot> onScreenshot, Action<Exception>? onError)
    {
        _folder = folder;
        _onScreenshot = onScreenshot;
        _onError = onError;
    }

    /// <summary>
    /// Screenshots that are already there are not reported. The folder may appear later: the game
    /// creates it with the first screenshot.
    /// </summary>
    public static ScreenshotWatcher Watch(
        string folder,
        Action<Screenshot> onScreenshot,
        TimeSpan? interval = null,
        Action<Exception>? onError = null)
    {
        var watcher = new ScreenshotWatcher(folder, onScreenshot, onError);
        foreach (var name in watcher.Names())
        {
            watcher._seen.Add(name);
        }

        var period = interval ?? TimeSpan.FromSeconds(1);
        watcher._timer = new Timer(_ => watcher.Tick(), null, period, period);
        return watcher;
    }

    public void Poll()
    {
        lock (_gate)
        {
            foreach (var name in Names())
            {
                if (_seen.Add(name) && ScreenshotReader.TryParse(name, out var position))
                {
                    var written = File.GetLastWriteTimeUtc(Path.Combine(_folder, name));
                    _onScreenshot(new Screenshot(name, position, new DateTimeOffset(written, TimeSpan.Zero)));
                }
            }
        }
    }

    public void Dispose() => _timer?.Dispose();

    private List<string> Names() => Directory.Exists(_folder)
        ? [.. Directory.EnumerateFiles(_folder, "*.png").Select(p => Path.GetFileName(p))]
        : [];

    private void Tick()
    {
        // a slow callback must not pile ticks up
        if (!_gate.TryEnter())
        {
            return;
        }

        try
        {
            Poll();
        }
        catch (Exception error)
        {
            _onError?.Invoke(error);
        }
        finally
        {
            _gate.Exit();
        }
    }
}
