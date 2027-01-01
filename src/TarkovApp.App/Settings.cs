using System.Text.Json;
using TarkovApp.Core;
using TarkovApp.Data;

namespace TarkovApp.App;

/// <summary>What the player chose. Kept in the app's database; a folder left null is looked for.</summary>
internal sealed record Settings
{
    public string Mode { get; init; } = "pve";
    public bool ReadLogs { get; init; } = true;
    public bool ReadScreenshots { get; init; } = true;
    public bool ReadTaskScreens { get; init; } = true;
    public bool AutoUpdate { get; init; } = true;
    public bool BlockWikiAds { get; init; } = true;
    public string? GameFolder { get; init; }
    public string? ScreenshotFolder { get; init; }

    public GameMode GameMode => Mode == "regular" ? GameMode.Regular : GameMode.Pve;

    public static Settings Load(AppStore store) => new()
    {
        Mode = store.GetSetting("mode") == "regular" ? "regular" : "pve",
        ReadLogs = store.GetSetting("readLogs") != "false",
        ReadScreenshots = store.GetSetting("readScreenshots") != "false",
        ReadTaskScreens = store.GetSetting("readTaskScreens") != "false",
        AutoUpdate = store.GetSetting("autoUpdate") != "false",
        BlockWikiAds = store.GetSetting("blockWikiAds") != "false",
        GameFolder = store.GetSetting("gameFolder"),
        ScreenshotFolder = store.GetSetting("screenshotFolder"),
    };

    /// <summary>The settings after one settings.set, and what to keep for it (null removes the choice).</summary>
    public (Settings Settings, string? Stored) With(string key, JsonElement value)
    {
        switch (key)
        {
            case "mode":
                var mode = value.ValueKind == JsonValueKind.String && value.GetString() is "pve" or "regular"
                    ? value.GetString()!
                    : throw new ContractException("The mode is \"pve\" or \"regular\".");
                return (this with { Mode = mode }, mode);
            case "readLogs":
                var logs = Switch(value);
                return (this with { ReadLogs = logs }, Stored(logs));
            case "readScreenshots":
                var screenshots = Switch(value);
                return (this with { ReadScreenshots = screenshots }, Stored(screenshots));
            case "readTaskScreens":
                var taskScreens = Switch(value);
                return (this with { ReadTaskScreens = taskScreens }, Stored(taskScreens));
            case "autoUpdate":
                var updates = Switch(value);
                return (this with { AutoUpdate = updates }, Stored(updates));
            case "blockWikiAds":
                var ads = Switch(value);
                return (this with { BlockWikiAds = ads }, Stored(ads));
            case "gameFolder":
                var game = Folder(value);
                return (this with { GameFolder = game }, game);
            case "screenshotFolder":
                var shots = Folder(value);
                return (this with { ScreenshotFolder = shots }, shots);
            default:
                throw new ContractException($"There is no setting \"{key}\".");
        }
    }

    private static bool Switch(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => throw new ContractException("A switch is true or false."),
    };

    private static string Stored(bool value) => value ? "true" : "false";

    /// <summary>A full path, or null for empty text (go back to looking for it). The folder need not exist yet.</summary>
    private static string? Folder(JsonElement value)
    {
        if (value.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
        {
            throw new ContractException("A folder is text.");
        }

        // Explorer's "Copy as path" puts quotes around it.
        var text = value.ValueKind == JsonValueKind.Null ? "" : value.GetString()!.Trim().Trim('"').Trim();
        if (text.Length == 0)
        {
            return null;
        }

        if (!Path.IsPathFullyQualified(text) || text.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            throw new ContractException("Give the full path of the folder, with its drive.");
        }

        return Path.TrimEndingDirectorySeparator(text);
    }
}
