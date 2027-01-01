using System.Globalization;
using System.Text.RegularExpressions;

namespace TarkovApp.Core;

internal enum LogFileKind
{
    Application,
    Notifications,
    Backend,
    Network,
}

internal sealed record LogSession(string Name, string FullPath, DateTime Start);

internal sealed record LogFile(string Name, string FullPath, LogFileKind Kind, int Sequence, long ListedLength);

/// <summary>Finds the log session folders and the files in them that the reader needs.</summary>
internal static partial class LogFolders
{
    /// <summary>The folder that holds the log_* session folders, or null if there is none.</summary>
    public static string? Find(string gameFolder)
    {
        if (string.IsNullOrWhiteSpace(gameFolder))
        {
            return null;
        }

        string[] candidates = [Path.Combine(gameFolder, "Logs"), Path.Combine(gameFolder, "build", "Logs"), gameFolder];
        return candidates.FirstOrDefault(c => Directory.Exists(c) && Directory.EnumerateDirectories(c, "log_*").Any());
    }

    /// <summary>Sessions, oldest first. The name is parsed because the hour may have one digit.</summary>
    public static List<LogSession> Sessions(string logFolder)
    {
        var sessions = new List<LogSession>();
        foreach (var path in Directory.EnumerateDirectories(logFolder, "log_*"))
        {
            var name = Path.GetFileName(path);
            if (TryParseSessionStart(name, out var start))
            {
                sessions.Add(new LogSession(name, path, start));
            }
        }

        sessions.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : string.CompareOrdinal(a.Name, b.Name));
        return sessions;
    }

    public static bool TryParseSessionStart(string name, out DateTime start)
    {
        start = default;
        var match = SessionName().Match(name);
        if (!match.Success)
        {
            return false;
        }

        int Part(int group) => int.Parse(match.Groups[group].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture);
        try
        {
            start = new DateTime(Part(1), Part(2), Part(3), Part(4), Part(5), Part(6), DateTimeKind.Unspecified);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    public static List<LogFile> Files(LogSession session)
    {
        var files = new List<LogFile>();
        foreach (var info in new DirectoryInfo(session.FullPath).EnumerateFiles("*.log"))
        {
            if (TryParseFileName(info.Name, out var kind, out var sequence))
            {
                files.Add(new LogFile(info.Name, info.FullName, kind, sequence, info.Length));
            }
        }

        files.Sort((a, b) => a.Kind != b.Kind ? a.Kind.CompareTo(b.Kind) : a.Sequence.CompareTo(b.Sequence));
        return files;
    }

    /// <summary>Separators between the prefix and the type differ between game versions (space, "_" or "-").</summary>
    public static bool TryParseFileName(string name, out LogFileKind kind, out int sequence)
    {
        kind = default;
        sequence = 0;
        var rest = FilePrefix().Replace(name, string.Empty);
        var match = FileType().Match(rest);
        if (!match.Success)
        {
            return false;
        }

        if (match.Groups["seq"].Success)
        {
            sequence = int.Parse(match.Groups["seq"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture);
        }

        switch (match.Groups["type"].Value)
        {
            case "application":
                kind = LogFileKind.Application;
                return true;
            case "push-notifications":
            case "notifications":
                kind = LogFileKind.Notifications;
                return true;
            case "backend":
                kind = LogFileKind.Backend;
                return true;
            case "network-connection":
                kind = LogFileKind.Network;
                return true;
            default:
                // output mirrors the others and adds nothing for quests; the rest is noise
                return false;
        }
    }

    [GeneratedRegex(@"^log_(\d{4})\.(\d{2})\.(\d{2})_(\d{1,2})-(\d{2})-(\d{2})_", RegexOptions.CultureInvariant)]
    private static partial Regex SessionName();

    [GeneratedRegex(@"^\d{4}\.\d{2}\.\d{2}_\d{1,2}-\d{2}-\d{2}_[\d.]+[ _\-]", RegexOptions.CultureInvariant)]
    private static partial Regex FilePrefix();

    [GeneratedRegex(@"^(?<type>.*?)(?:_(?<seq>\d{3}))?\.log$", RegexOptions.CultureInvariant)]
    private static partial Regex FileType();
}
