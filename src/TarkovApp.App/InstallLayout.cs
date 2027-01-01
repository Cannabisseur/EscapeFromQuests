namespace TarkovApp.App;

/// <summary>
/// Where the app keeps what it writes. A package (installed, or the portable zip) runs from a folder
/// "current" that an update replaces as a whole, so its data lives beside that folder, next to
/// Velopack's Update.exe. Any other copy keeps it in "data" next to the program.
/// </summary>
public static class InstallLayout
{
    /// <summary>The folder in the data folder that keeps the pictures the player added to guides.</summary>
    public const string PicturesFolder = "guide-pictures";

    /// <summary>True for a program in a package's "current" folder, Velopack's Update.exe beside that.</summary>
    public static bool IsPackaged(string programFolder) => PackageRoot(programFolder) is not null;

    public static string DataFolder(string programFolder) =>
        Path.Combine(PackageRoot(programFolder) ?? Path.GetFullPath(programFolder), "data");

    /// <summary>
    /// Setup run over an installed app renames the installation to "name.xxxxxxxxxxxxxxxx", writes a new
    /// one, starts it once to say so (which is when this is called) and then deletes the old one with
    /// everything in it. This carries the old data over. The database and the player's pictures are copied,
    /// not moved, because Setup can still roll back; the other folders (caches, web view profiles) are
    /// moved. It never throws: Setup carries on either way. This rests on how Velopack's Setup works, not on
    /// anything it documents.
    /// </summary>
    public static void RescueData(string programFolder)
    {
        if (PackageRoot(programFolder) is not { } root || Path.GetDirectoryName(root) is not { } parent)
        {
            return;
        }

        var data = Path.Combine(root, "data");
        if (Directory.Exists(data) || ReplacedData(parent, Path.GetFileName(root) + ".") is not { } old)
        {
            return;
        }

        // one file or folder that will not go must not keep the others back
        static void Try(Action action)
        {
            try
            {
                action();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
            }
        }

        Try(() =>
        {
            Directory.CreateDirectory(data);
            foreach (var file in Directory.GetFiles(old))
            {
                Try(() => File.Copy(file, Path.Combine(data, Path.GetFileName(file))));
            }

            foreach (var folder in Directory.GetDirectories(old))
            {
                var target = Path.Combine(data, Path.GetFileName(folder));
                if (!Path.GetFileName(folder).Equals(PicturesFolder, StringComparison.OrdinalIgnoreCase))
                {
                    Try(() => Directory.Move(folder, target));
                    continue;
                }

                // the pictures cannot be made again, unlike a cache
                Try(() =>
                {
                    Directory.CreateDirectory(target);
                    foreach (var file in Directory.GetFiles(folder))
                    {
                        Try(() => File.Copy(file, Path.Combine(target, Path.GetFileName(file))));
                    }
                });
            }
        });
    }

    /// <summary>The data folder of the installation Setup has just set aside, if there is one.</summary>
    private static string? ReplacedData(string parent, string prefix)
    {
        bool SetAside(string folder)
        {
            var name = Path.GetFileName(folder);
            return name.Length == prefix.Length + 16
                && name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && name[prefix.Length..].All(char.IsAsciiLetterOrDigit)
                && File.Exists(Path.Combine(folder, "Update.exe"))
                && File.Exists(Path.Combine(folder, "data", "app.db"));
        }

        try
        {
            return Directory.EnumerateDirectories(parent)
                .Where(SetAside)
                .Select(folder => Path.Combine(folder, "data"))
                .OrderByDescending(data => File.GetLastWriteTimeUtc(Path.Combine(data, "app.db")))
                .FirstOrDefault();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? PackageRoot(string programFolder)
    {
        var program = Path.TrimEndingDirectorySeparator(Path.GetFullPath(programFolder));
        var root = Path.GetDirectoryName(program);
        return root is not null
            && Path.GetFileName(program).Equals("current", StringComparison.OrdinalIgnoreCase)
            && File.Exists(Path.Combine(root, "Update.exe"))
                ? root
                : null;
    }
}
