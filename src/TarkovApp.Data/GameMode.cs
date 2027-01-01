namespace TarkovApp.Data;

/// <summary>The game modes the app supports. PvE comes first.</summary>
public enum GameMode
{
    Pve,
    Regular,
}

public static class GameModes
{
    /// <summary>The name used in the contract ("pve" or "regular") and in json.tarkov.dev URLs.</summary>
    public static string ApiName(this GameMode mode) => mode switch
    {
        GameMode.Pve => "pve",
        GameMode.Regular => "regular",
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
    };

    public static bool TryParse(string? name, out GameMode mode)
    {
        mode = string.Equals(name, "regular", StringComparison.OrdinalIgnoreCase) ? GameMode.Regular : GameMode.Pve;
        return mode == GameMode.Regular || string.Equals(name, "pve", StringComparison.OrdinalIgnoreCase);
    }
}
