using System.IO;
using Microsoft.Win32;

namespace TarkovApp.Shell;

/// <summary>Finds the game's folder in the list of installed programs (the launcher's and Steam's entries).</summary>
internal static class GameLocator
{
    private const string Uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    public static string? Find()
    {
        (RegistryHive Hive, RegistryView View)[] places =
        [
            (RegistryHive.LocalMachine, RegistryView.Registry32),
            (RegistryHive.LocalMachine, RegistryView.Registry64),
            (RegistryHive.CurrentUser, RegistryView.Registry64),
        ];
        foreach (var (hive, view) in places)
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var list = root.OpenSubKey(Uninstall);
            if (list is null)
            {
                continue;
            }

            // the launcher's own key first, then whatever carries the game's name
            foreach (var name in list.GetSubKeyNames().OrderByDescending(n => n == "EscapeFromTarkov"))
            {
                using var entry = list.OpenSubKey(name);
                if (entry is null
                    || (name != "EscapeFromTarkov" && entry.GetValue("DisplayName") as string != "Escape from Tarkov"))
                {
                    continue;
                }

                var folder = (entry.GetValue("InstallLocation") as string)?.Trim().Trim('"');
                if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
                {
                    return Path.TrimEndingDirectorySeparator(folder);
                }
            }
        }

        return null;
    }
}
