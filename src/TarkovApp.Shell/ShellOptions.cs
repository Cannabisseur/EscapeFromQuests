using System.IO;
using TarkovApp.App;

namespace TarkovApp.Shell;

/// <summary>
/// The command line: <c>--data &lt;folder&gt;</c> for the app's data (default: see <see cref="InstallLayout"/>),
/// <c>--ui &lt;folder&gt;</c> for the interface's files (default: "wwwroot" next to the program) and
/// <c>--page &lt;screen&gt;</c> to start on a screen, such as maps/customs.
/// </summary>
internal sealed record ShellOptions(string DataFolder, string UiFolder, string? Page)
{
    public static ShellOptions Parse(IReadOnlyList<string> args, string programFolder)
    {
        var data = InstallLayout.DataFolder(programFolder);
        var ui = Path.Combine(programFolder, "wwwroot");
        string? page = null;
        for (var i = 0; i + 1 < args.Count; i++)
        {
            switch (args[i])
            {
                case "--data":
                    data = Path.GetFullPath(args[++i]);
                    break;
                case "--ui":
                    ui = Path.GetFullPath(args[++i]);
                    break;
                case "--page":
                    page = args[++i];
                    break;
            }
        }

        return new ShellOptions(data, ui, page);
    }
}
