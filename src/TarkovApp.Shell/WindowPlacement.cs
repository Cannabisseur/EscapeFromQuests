using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;

namespace TarkovApp.Shell;

/// <summary>Remembers where the window was and how big, in a small file of the data folder.</summary>
internal static class WindowPlacement
{
    private const int Hide = 0;
    private const int Minimized = 2;
    private const int Maximized = 3;
    private const int RestoreToMaximized = 2;
    private const int NoMonitor = 0;

    /// <summary>Null when nothing usable is stored, also when its monitor is gone.</summary>
    public static Saved? Load(string file)
    {
        try
        {
            if (!File.Exists(file) || JsonSerializer.Deserialize<Saved>(File.ReadAllText(file)) is not { } saved
                || saved.Right - saved.Left < 200 || saved.Bottom - saved.Top < 200)
            {
                return null;
            }

            var area = new Rect32 { Left = saved.Left, Top = saved.Top, Right = saved.Right, Bottom = saved.Bottom };
            return MonitorFromRect(in area, NoMonitor) == 0 ? null : saved;
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Call when the window has its handle and is not shown yet.</summary>
    public static void Apply(Window window, Saved saved)
    {
        var handle = new WindowInteropHelper(window).Handle;
        var placement = new Placement
        {
            Length = Marshal.SizeOf<Placement>(),
            ShowCommand = Hide,
            Normal = new Rect32 { Left = saved.Left, Top = saved.Top, Right = saved.Right, Bottom = saved.Bottom },
        };
        // twice: moving to a monitor with another scaling resizes the window the first time
        SetWindowPlacement(handle, in placement);
        SetWindowPlacement(handle, in placement);
        if (saved.Maximized)
        {
            window.WindowState = WindowState.Maximized;
        }
    }

    public static void Save(Window window, string file)
    {
        var placement = new Placement { Length = Marshal.SizeOf<Placement>() };
        if (!GetWindowPlacement(new WindowInteropHelper(window).Handle, ref placement))
        {
            return;
        }

        var maximized = placement.ShowCommand == Maximized
            || (placement.ShowCommand == Minimized && (placement.Flags & RestoreToMaximized) != 0);
        var saved = new Saved(
            placement.Normal.Left, placement.Normal.Top, placement.Normal.Right, placement.Normal.Bottom, maximized);
        try
        {
            File.WriteAllText(file, JsonSerializer.Serialize(saved));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // not worth a message while closing
        }
    }

    public sealed record Saved(int Left, int Top, int Right, int Bottom, bool Maximized);

    [StructLayout(LayoutKind.Sequential)]
    private struct Point32
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect32
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Placement
    {
        public int Length;
        public int Flags;
        public int ShowCommand;
        public Point32 MinimizedPosition;
        public Point32 MaximizedPosition;
        public Rect32 Normal;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowPlacement(nint window, ref Placement placement);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPlacement(nint window, in Placement placement);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromRect(in Rect32 area, int fallback);
}
