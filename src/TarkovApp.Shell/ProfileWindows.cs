using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;
using TarkovApp.App;

namespace TarkovApp.Shell;

/// <summary>What the stats screen needs from Windows: a dialog for the saved profile file, and the browser.</summary>
internal static class ProfileWindows
{
    /// <summary>The file dialog, starting in Downloads, where the browser puts the file. Null when it was closed.</summary>
    public static string? PickFile(Window owner)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose the profile file saved from tarkov.dev",
            Filter = "Profile file (*.json)|*.json|All files (*.*)|*.*",
            CheckFileExists = true,
            RestoreDirectory = true, // the program's current folder is set on purpose
            AddToRecent = false,
        };
        if (Downloads() is { } folder && Directory.Exists(folder))
        {
            dialog.InitialDirectory = folder;
        }

        return dialog.ShowDialog(owner) == true ? dialog.FileName : null;
    }

    /// <summary>Opens the page in the default browser. The address may hold the account number: it is not logged.</summary>
    public static bool OpenPage(Uri address, AppLog log)
    {
        if (NavigationPolicy.ExternalLink(address.AbsoluteUri) is not { } link)
        {
            return false;
        }

        try
        {
            using var started = Process.Start(new ProcessStartInfo(link.AbsoluteUri) { UseShellExecute = true });
            return true;
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            log.Write("no browser for the profile page"); // the exception's message holds the address
            return false;
        }
    }

    // not under UserProfile by name: the player may have moved the folder
    private static string? Downloads()
    {
        var downloads = new Guid("374DE290-123F-4565-9164-39C4925E467B");
        var path = nint.Zero;
        try
        {
            return SHGetKnownFolderPath(in downloads, 0, 0, out path) == 0 ? Marshal.PtrToStringUni(path) : null;
        }
        finally
        {
            Marshal.FreeCoTaskMem(path);
        }
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(in Guid folder, uint flags, nint token, out nint path);
}
