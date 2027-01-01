using System.Reflection;

namespace TarkovApp.Shell;

/// <summary>What the build says the program is (Directory.Build.props).</summary>
internal static class AppInfo
{
    /// <summary>What the program was called before, as exe and as the one-window lock.</summary>
    public const string FormerId = "TarkovCompanion";

    private static readonly Assembly Own = typeof(AppInfo).Assembly;

    public static string Name { get; } = Own.GetCustomAttribute<AssemblyProductAttribute>()!.Product;

    public static string Description { get; } = Own.GetCustomAttribute<AssemblyDescriptionAttribute>()!.Description;

    public static string Disclaimer { get; } = Metadata("AppDisclaimer");

    /// <summary>The id the released packages have.</summary>
    public static string PackId { get; } = Metadata("AppPackId");

    public static string Version { get; } = Own.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

    private static string Metadata(string key) =>
        Own.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == key).Value!;
}
