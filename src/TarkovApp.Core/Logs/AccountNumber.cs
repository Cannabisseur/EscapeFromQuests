using System.Text.RegularExpressions;

namespace TarkovApp.Core;

/// <summary>
/// The player's account number as the logs write it, for the address of their own tarkov.dev page. Read
/// when asked for and never kept: the database holds only salted hashes of ids.
/// </summary>
public static partial class AccountNumber
{
    // the latest log sessions are the ones that matter, and reading all of them would take long
    private const int LatestSessions = 30;

    /// <summary>
    /// The newest number of a profile selection that <paramref name="mine"/> accepts, or null. The log files
    /// are only read.
    /// </summary>
    public static string? Find(string gameFolder, Func<string, bool> mine, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mine);
        if (LogFolders.Find(gameFolder) is not { } folder)
        {
            return null;
        }

        foreach (var session in Enumerable.Reverse(LogFolders.Sessions(folder)).Take(LatestSessions))
        {
            string? found = null;
            foreach (var file in LogFolders.Files(session).Where(f => f.Kind == LogFileKind.Application))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    using var stream = new FileStream(
                        file.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var reader = new StreamReader(stream);
                    while (reader.ReadLine() is { } line)
                    {
                        if (Selection().Match(line) is { Success: true } match && mine(match.Groups[1].Value))
                        {
                            found = match.Groups[1].Value;
                        }
                    }
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    // another file may still say it
                }
            }

            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    [GeneratedRegex(
        @"\|application\|\s*(?:SelectProfile|PrepareSelectedProfileLocally) ProfileId:\s*[0-9a-f]{24} AccountId:\s*(\d{1,18})",
        RegexOptions.CultureInvariant)]
    private static partial Regex Selection();
}
