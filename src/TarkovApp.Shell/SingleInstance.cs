using System.Runtime.InteropServices;

namespace TarkovApp.Shell;

/// <summary>
/// One window per Windows session: a second start shows the first one's window and ends. The app can
/// go by several names (what it was called before), and holds them all.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private const int AnyProcess = -1;

    private readonly List<(Mutex Name, EventWaitHandle Show)> _held = [];
    private readonly List<RegisteredWaitHandle> _waiting = [];
    private readonly EventWaitHandle? _runningShow;

    public SingleInstance(params string[] names)
    {
        foreach (var name in names)
        {
            var show = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Show");
            var mutex = new Mutex(true, name, out var free);
            if (!free)
            {
                mutex.Dispose();
                _runningShow = show;
                Release();
                return;
            }

            _held.Add((mutex, show));
        }

        First = true;
    }

    public bool First { get; }

    /// <summary>Asks the running instance to come to the front.</summary>
    public void ShowFirst()
    {
        // only the process the user just started may hand over the foreground
        AllowSetForegroundWindow(AnyProcess);
        _runningShow?.Set();
    }

    public void OnShow(Action show)
    {
        foreach (var held in _held)
        {
            _waiting.Add(ThreadPool.RegisterWaitForSingleObject(held.Show, (_, _) => show(), null, Timeout.Infinite, false));
        }
    }

    public void Dispose()
    {
        foreach (var waiting in _waiting)
        {
            waiting.Unregister(null);
        }

        _runningShow?.Dispose();
        Release();
    }

    private void Release()
    {
        foreach (var (mutex, show) in _held)
        {
            show.Dispose();
            mutex.Dispose();
        }

        _held.Clear();
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int processId);
}
