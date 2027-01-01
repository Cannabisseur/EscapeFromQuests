using TarkovApp.Data.Tests;

namespace TarkovApp.App.Tests;

/// <summary>An app on the saved tarkov.dev files and made up logs.</summary>
internal static class SavedData
{
    public static string Folder { get; } = Environment.GetEnvironmentVariable("TARKOV_FULL_DATA") ?? "";

    public static async Task<TestApp> StartAsync()
    {
        var app = new TestApp { Server = Server() };
        await app.RestartAsync();
        return app;
    }

    // The saved copies of the server's files. Items with icons and two translations were not saved;
    // the data library does without them.
    public static FakeServer Server()
    {
        var server = new FakeServer();
        var files = new Dictionary<string, string>
        {
            ["tasks"] = "tasks_pve.json",
            ["tasks_en"] = "tasks_en_pve.json",
            ["maps"] = "maps.json",
            ["maps_en"] = "maps_en.json",
            ["items_en"] = "items_en.json",
            ["traders"] = "traders.json",
            ["hideout"] = "hideout.json",
        };
        foreach (var (name, file) in files)
        {
            server.Serve($"https://json.tarkov.dev/pve/{name}", File.ReadAllText(Path.Combine(Folder, file)), $"W/\"{name}\"");
        }

        server.Serve(
            "https://raw.githubusercontent.com/the-hideout/tarkov-dev/main/src/data/maps.json",
            File.ReadAllText(Path.Combine(Folder, "mapcfg.json")),
            "W/\"cfg\"");
        return server;
    }
}
