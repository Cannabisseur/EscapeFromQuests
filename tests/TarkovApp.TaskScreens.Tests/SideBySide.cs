using TarkovApp.TaskScreens.Tests;

// xUnit runs the classes side by side and the tests of one class one after another.
[assembly: CollectionBehavior(MaxParallelThreads = SideBySide.Limit)]

namespace TarkovApp.TaskScreens.Tests;

/// <summary>
/// How much may run at once. Reading one screenshot keeps a core busy and holds up to about 100 MB
/// of pictures, and the PC these run on is not there for the tests alone.
/// </summary>
internal static class SideBySide
{
    /// <summary>Test classes at once, and screenshots at once within a test that reads many.</summary>
    public const int Limit = 4;
}
