using System.Globalization;
using TarkovApp.Data;

namespace MapCheck;

/// <summary>The command line.</summary>
internal sealed record Settings
{
    public const string Usage = """
        Draws a map with its pins and named extracts into an HTML file, to judge placement by eye.

          MapCheck <map>... | all
            --mode pve|regular   game mode (default pve)
            --from <folder>      read full payload files from a folder instead of the data cache
            --data <folder>      data cache (default local\appdata\data)
            --refresh            ask the server for newer data first
            --floor <id>         draw one floor only (base, 2nd-floor, bunkers, ...)
            --quest <id|name>    pins of these quests only (repeatable; default every quest; "none" for exits only)
            --zoom <n>           tile zoom level (default 2)
            --out <folder>       output folder (default local\mapcheck\out)
        """;

    public List<string> Maps { get; } = [];
    public GameMode Mode { get; set; } = GameMode.Pve;
    public string? From { get; set; }
    public string DataFolder { get; set; } = "";
    public string ImageFolder { get; set; } = "";
    public string OutFolder { get; set; } = "";
    public bool Refresh { get; set; }
    public string? Floor { get; set; }
    public List<string> Quests { get; } = [];
    public int Zoom { get; set; } = 2;

    public static Settings? Parse(string[] args)
    {
        var root = FindRoot();
        var settings = new Settings
        {
            DataFolder = Path.Combine(root, "local", "appdata", "data"),
            ImageFolder = Path.Combine(root, "local", "mapcheck", "cache"),
            OutFolder = Path.Combine(root, "local", "mapcheck", "out"),
        };
        for (var index = 0; index < args.Length; index++)
        {
            var name = args[index];
            if (!name.StartsWith("--", StringComparison.Ordinal))
            {
                settings.Maps.Add(name);
                continue;
            }

            if (name == "--refresh")
            {
                settings.Refresh = true;
                continue;
            }

            if (++index >= args.Length)
            {
                return null;
            }

            var value = args[index];
            switch (name)
            {
                case "--mode" when GameModes.TryParse(value, out var mode):
                    settings.Mode = mode;
                    break;
                case "--from":
                    settings.From = value;
                    break;
                case "--data":
                    settings.DataFolder = value;
                    break;
                case "--floor":
                    settings.Floor = value;
                    break;
                case "--quest":
                    settings.Quests.Add(value);
                    break;
                case "--zoom" when int.TryParse(value, CultureInfo.InvariantCulture, out var zoom) && zoom is >= 0 and <= 3:
                    settings.Zoom = zoom;
                    break;
                case "--out":
                    settings.OutFolder = value;
                    break;
                default:
                    return null;
            }
        }

        // A refresh on its own is useful too.
        return settings.Maps.Count > 0 || settings.Refresh ? settings : null;
    }

    /// <summary>The folder that holds env.ps1, above the current folder or the program.</summary>
    private static string FindRoot()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (var folder = new DirectoryInfo(start); folder is not null; folder = folder.Parent)
            {
                if (File.Exists(Path.Combine(folder.FullName, "env.ps1")))
                {
                    return folder.FullName;
                }
            }
        }

        return Directory.GetCurrentDirectory();
    }
}
