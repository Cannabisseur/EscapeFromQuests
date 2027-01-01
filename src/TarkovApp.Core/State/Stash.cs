namespace TarkovApp.Core;

/// <summary>An item count entered by hand. <paramref name="Account"/> is "" when no account was known.</summary>
public sealed record OwnedItem(string Account, string Mode, string ItemId, int Have, int HaveFir, DateTimeOffset ChangedAt);

/// <summary>A hideout level entered by hand. <paramref name="Account"/> is "" when no account was known.</summary>
public sealed record BuiltLevel(string Account, string Mode, string StationId, int Level, DateTimeOffset ChangedAt);

public sealed record OwnedData(IReadOnlyList<OwnedItem> Items, IReadOnlyList<BuiltLevel> Hideout)
{
    public static OwnedData Empty { get; } = new([], []);
}

/// <summary>Items not found in raid and found in raid, counted apart.</summary>
public readonly record struct Owned(int Have, int HaveFir);

/// <summary>What the player says they have and have built, in one mode.</summary>
public sealed record Stash(IReadOnlyDictionary<string, Owned> Items, IReadOnlyDictionary<string, int> Hideout)
{
    /// <summary>
    /// The entries that hold for a character: the account's own and those made before any account was known, and
    /// none from before the character was created, which a wipe leaves behind. With no account known, all of them:
    /// nothing entered may seem lost while the logs are being read again.
    /// </summary>
    public static Stash For(OwnedData owned, string mode, string? account, DateTimeOffset? resetAt)
    {
        ArgumentNullException.ThrowIfNull(owned);
        bool Holds(string entryAccount, string entryMode, DateTimeOffset changedAt) =>
            entryMode == mode
            && (account is null || entryAccount == account || entryAccount.Length == 0)
            && (resetAt is null || changedAt >= resetAt);

        return new Stash(
            owned.Items.Where(item => Holds(item.Account, item.Mode, item.ChangedAt))
                .GroupBy(item => item.ItemId, StringComparer.Ordinal)
                .ToDictionary(
                    group => group.Key,
                    group => group.MaxBy(item => item.ChangedAt)! is var last ? new Owned(last.Have, last.HaveFir) : default,
                    StringComparer.Ordinal),
            owned.Hideout.Where(level => Holds(level.Account, level.Mode, level.ChangedAt))
                .GroupBy(level => level.StationId, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.MaxBy(level => level.ChangedAt)!.Level, StringComparer.Ordinal));
    }
}
