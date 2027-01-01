namespace TarkovApp.Core;

/// <summary>One imported profile. <paramref name="Data"/> is the app's own record of the parts it uses.</summary>
/// <param name="Account">Hashed account id of the profile, as <see cref="AppStore.AccountHash"/> gives it.</param>
/// <param name="TakenAt">When tarkov.dev last read the profile (the file's "updated").</param>
public sealed record StoredProfile(
    string Id,
    string Account,
    string Mode,
    DateTimeOffset TakenAt,
    DateTimeOffset AddedAt,
    string Data);

/// <summary>
/// Imported profiles, apart from the log events and the manual changes: neither an update of the app nor
/// reading the logs again touches them.
/// </summary>
public sealed partial class AppStore
{
    private const string StatsSchema = """
        CREATE TABLE IF NOT EXISTS stats_profiles (
            id TEXT PRIMARY KEY, account TEXT NOT NULL, mode TEXT NOT NULL, taken_at TEXT NOT NULL,
            added_at TEXT NOT NULL, data TEXT NOT NULL);
        """;

    /// <summary>The account id of a profile file, hashed as the log reader hashes the ones in the logs.</summary>
    public string AccountHash(string accountId) => new IdHasher(IdSalt).Hash("account", accountId);

    public IReadOnlyList<StoredProfile> LoadProfiles() =>
        Query(
            "SELECT id, account, mode, taken_at, added_at, data FROM stats_profiles",
            r => new StoredProfile(
                r.GetString(0), r.GetString(1), r.GetString(2), Time(r.GetString(3)), Time(r.GetString(4)), r.GetString(5)));

    public void SaveProfile(StoredProfile profile) =>
        Execute(
            "INSERT OR REPLACE INTO stats_profiles (id, account, mode, taken_at, added_at, data) "
            + "VALUES ($id, $account, $mode, $taken, $added, $data)",
            ("$id", profile.Id),
            ("$account", profile.Account),
            ("$mode", profile.Mode),
            ("$taken", Stamp(profile.TakenAt)),
            ("$added", Stamp(profile.AddedAt)),
            ("$data", profile.Data));

    public void RemoveProfile(string id) => Execute("DELETE FROM stats_profiles WHERE id = $id", ("$id", id));
}
