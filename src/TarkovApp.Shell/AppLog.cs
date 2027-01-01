using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace TarkovApp.Shell;

/// <summary>A short log of starts and errors in the data folder. Nothing from the game's logs goes in.</summary>
internal sealed class AppLog
{
    private const long Limit = 1_000_000;

    private readonly string _file;
    private readonly DateTime _started = Process.GetCurrentProcess().StartTime;
    private readonly Lock _gate = new();

    public AppLog(string file)
    {
        _file = file;
        var info = new FileInfo(file);
        if (info.Exists && info.Length > Limit)
        {
            info.Delete();
        }
    }

    public void Write(string line)
    {
        var text = string.Create(CultureInfo.InvariantCulture, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {line}{Environment.NewLine}");
        lock (_gate)
        {
            try
            {
                File.AppendAllText(_file, text);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // a full or locked disk must not take the app down
            }
        }
    }

    /// <summary>How long after the program's start a step was reached.</summary>
    public void Step(string name) =>
        Write(string.Create(CultureInfo.InvariantCulture, $"{name} after {(DateTime.Now - _started).TotalMilliseconds:F0} ms"));
}
