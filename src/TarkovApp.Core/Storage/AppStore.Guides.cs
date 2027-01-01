namespace TarkovApp.Core;

/// <summary>
/// A place the player saved for a step of a guide, taken from a raid screenshot's name.
/// <paramref name="Map"/> is the contract's map name.
/// </summary>
public sealed record StoredSpot(
    string Id,
    string Account,
    string Mode,
    string QuestId,
    string ObjectiveId,
    string Map,
    double X,
    double Y,
    double Z,
    DateTimeOffset TakenAt,
    DateTimeOffset SavedAt);

/// <summary>The player's note on a quest (<paramref name="ObjectiveId"/> empty) or on one of its steps.</summary>
public sealed record StoredNote(string Account, string Mode, string QuestId, string ObjectiveId, string Text);

/// <summary>
/// A picture the player added to a quest (<paramref name="ObjectiveId"/> empty) or to a step. The file is
/// named after the id, in the app's own folder.
/// </summary>
public sealed record StoredPicture(
    string Id, string Account, string Mode, string QuestId, string ObjectiveId, DateTimeOffset? TakenAt, DateTimeOffset AddedAt);

/// <summary>What the player keeps for the guides. Nothing here comes from the logs, so reading them again keeps it.</summary>
public sealed partial class AppStore
{
    private const string GuideSchema = """
        CREATE TABLE IF NOT EXISTS saved_spots (
            id TEXT PRIMARY KEY, account TEXT NOT NULL, mode TEXT NOT NULL, quest_id TEXT NOT NULL,
            objective_id TEXT NOT NULL, map TEXT NOT NULL, x REAL NOT NULL, y REAL NOT NULL, z REAL NOT NULL,
            taken_at TEXT NOT NULL, saved_at TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS guide_notes (
            account TEXT NOT NULL, mode TEXT NOT NULL, quest_id TEXT NOT NULL, objective_id TEXT NOT NULL,
            text TEXT NOT NULL, PRIMARY KEY (account, mode, quest_id, objective_id));
        CREATE TABLE IF NOT EXISTS guide_pictures (
            id TEXT PRIMARY KEY, account TEXT NOT NULL, mode TEXT NOT NULL, quest_id TEXT NOT NULL,
            objective_id TEXT NOT NULL, taken_at TEXT, added_at TEXT NOT NULL);
        """;

    public IReadOnlyList<StoredSpot> LoadSpots() =>
        Query(
            "SELECT id, account, mode, quest_id, objective_id, map, x, y, z, taken_at, saved_at FROM saved_spots "
            + "ORDER BY saved_at, id",
            r => new StoredSpot(
                r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5),
                r.GetDouble(6), r.GetDouble(7), r.GetDouble(8), Time(r.GetString(9)), Time(r.GetString(10))));

    public void SaveSpot(StoredSpot spot) =>
        Execute(
            "INSERT OR REPLACE INTO saved_spots (id, account, mode, quest_id, objective_id, map, x, y, z, taken_at, saved_at) "
            + "VALUES ($id, $account, $mode, $quest, $objective, $map, $x, $y, $z, $taken, $saved)",
            ("$id", spot.Id),
            ("$account", spot.Account),
            ("$mode", spot.Mode),
            ("$quest", spot.QuestId),
            ("$objective", spot.ObjectiveId),
            ("$map", spot.Map),
            ("$x", spot.X),
            ("$y", spot.Y),
            ("$z", spot.Z),
            ("$taken", Stamp(spot.TakenAt)),
            ("$saved", Stamp(spot.SavedAt)));

    public void RemoveSpot(string id) => Execute("DELETE FROM saved_spots WHERE id = $id", ("$id", id));

    public IReadOnlyList<StoredNote> LoadNotes() =>
        Query(
            "SELECT account, mode, quest_id, objective_id, text FROM guide_notes",
            r => new StoredNote(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4)));

    /// <summary>Keeps the note in place of the one it replaces; an empty text removes it.</summary>
    public void SetNote(StoredNote note)
    {
        // a note written before the account was known is the same note
        Execute(
            "DELETE FROM guide_notes WHERE mode = $mode AND quest_id = $quest AND objective_id = $objective "
            + "AND (account = '' OR account = $account OR $account = '')",
            ("$account", note.Account),
            ("$mode", note.Mode),
            ("$quest", note.QuestId),
            ("$objective", note.ObjectiveId));
        if (note.Text.Length > 0)
        {
            Execute(
                "INSERT INTO guide_notes (account, mode, quest_id, objective_id, text) "
                + "VALUES ($account, $mode, $quest, $objective, $text)",
                ("$account", note.Account),
                ("$mode", note.Mode),
                ("$quest", note.QuestId),
                ("$objective", note.ObjectiveId),
                ("$text", note.Text));
        }
    }

    public IReadOnlyList<StoredPicture> LoadPictures() =>
        Query(
            "SELECT id, account, mode, quest_id, objective_id, taken_at, added_at FROM guide_pictures ORDER BY added_at, id",
            r => new StoredPicture(
                r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4),
                r.IsDBNull(5) ? null : Time(r.GetString(5)), Time(r.GetString(6))));

    public void AddPicture(StoredPicture picture) =>
        Execute(
            "INSERT INTO guide_pictures (id, account, mode, quest_id, objective_id, taken_at, added_at) "
            + "VALUES ($id, $account, $mode, $quest, $objective, $taken, $added)",
            ("$id", picture.Id),
            ("$account", picture.Account),
            ("$mode", picture.Mode),
            ("$quest", picture.QuestId),
            ("$objective", picture.ObjectiveId),
            ("$taken", picture.TakenAt is { } taken ? Stamp(taken) : null),
            ("$added", Stamp(picture.AddedAt)));

    public void RemovePicture(string id) => Execute("DELETE FROM guide_pictures WHERE id = $id", ("$id", id));
}
