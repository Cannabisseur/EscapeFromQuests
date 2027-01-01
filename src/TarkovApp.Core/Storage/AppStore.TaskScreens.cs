namespace TarkovApp.Core;

/// <summary>One Tasks screenshot that was read. <paramref name="Data"/> is the app's own record of it.</summary>
/// <param name="File">The screenshot's file name.</param>
/// <param name="TakenAt">When the file was written.</param>
/// <param name="State">"pending", "applied" or "discarded".</param>
public sealed record StoredScreenRead(
    string Id,
    string Account,
    string Mode,
    string File,
    DateTimeOffset TakenAt,
    string State,
    string Data);

/// <summary>A screenshot file that was looked at, or waits to be, and what came of it.</summary>
public sealed record StoredScreenFile(string Name, DateTimeOffset WrittenAt, string Outcome);

/// <summary>Progress read from Tasks screenshots, apart from the log events and the manual changes.</summary>
public sealed partial class AppStore
{
    private const string ScreenSchema = """
        CREATE TABLE IF NOT EXISTS screen_reads (
            id TEXT PRIMARY KEY, account TEXT NOT NULL, mode TEXT NOT NULL, file TEXT NOT NULL,
            taken_at TEXT NOT NULL, state TEXT NOT NULL, data TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS screen_files (name TEXT PRIMARY KEY, written_at TEXT NOT NULL, outcome TEXT NOT NULL);
        """;

    public IReadOnlyList<StoredScreenRead> LoadScreenReads() =>
        Query(
            "SELECT id, account, mode, file, taken_at, state, data FROM screen_reads",
            r => new StoredScreenRead(
                r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), Time(r.GetString(4)), r.GetString(5), r.GetString(6)));

    public void SaveScreenRead(StoredScreenRead read) =>
        Execute(
            "INSERT OR REPLACE INTO screen_reads (id, account, mode, file, taken_at, state, data) "
            + "VALUES ($id, $account, $mode, $file, $at, $state, $data)",
            ("$id", read.Id),
            ("$account", read.Account),
            ("$mode", read.Mode),
            ("$file", read.File),
            ("$at", Stamp(read.TakenAt)),
            ("$state", read.State),
            ("$data", read.Data));

    public IReadOnlyList<StoredScreenFile> LoadScreenFiles() =>
        Query(
            "SELECT name, written_at, outcome FROM screen_files",
            r => new StoredScreenFile(r.GetString(0), Time(r.GetString(1)), r.GetString(2)));

    public void SaveScreenFile(StoredScreenFile file) =>
        Execute(
            "INSERT OR REPLACE INTO screen_files (name, written_at, outcome) VALUES ($name, $at, $outcome)",
            ("$name", file.Name),
            ("$at", Stamp(file.WrittenAt)),
            ("$outcome", file.Outcome));
}
