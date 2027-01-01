using System.Text.Json;
using System.Text.RegularExpressions;
using TarkovApp.Core;
using TarkovApp.Data;

namespace TarkovApp.App;

// The player's own notes and pictures on a guide, and the pictures the interface shows: the ones added
// and small ones of the screenshot folder. Nothing of it leaves the PC.
public sealed partial class CompanionApp
{
    private const int LongestNote = 2000;
    private const int MostPictures = 12; // on one quest or step
    private const int KeptSide = 1600; // pixels, the longer side of a stored picture
    private const int PreviewSide = 360; // ... and of a screenshot's preview
    private const int PreviewsKept = 48; // in memory
    private readonly Dictionary<string, byte[]> _previews = new(StringComparer.Ordinal); // guarded by itself
    private readonly Queue<string> _previewOrder = new(); // with _previews
    private readonly SemaphoreSlim _decoding = new(2); // a screenshot takes tens of megabytes to open
    private List<StoredNote>? _notes; // read when first needed; guarded by _state
    private List<StoredPicture>? _pictures; // likewise

    private IReadOnlyList<StoredNote> Notes => _notes ??= [.. _store.LoadNotes()];

    private IReadOnlyList<StoredPicture> Pictures => _pictures ??= [.. _store.LoadPictures()];

    private string PictureFolder => Path.Combine(_options.DataFolder, InstallLayout.PicturesFolder);

    private string PictureFile(string id) => Path.Combine(PictureFolder, id + ".jpg");

    // What a note or a picture belongs to: a step of a quest that is there, or "" for the quest itself.
    private static string StepOrQuest(QuestView view, string questId, string? objectiveId)
    {
        var guide = view.Guide(questId) ?? throw new ContractException("There is no such quest.");
        if (objectiveId is null)
        {
            return string.Empty;
        }

        return guide.Steps.Any(s => s.ObjectiveId == objectiveId)
            ? objectiveId
            : throw new ContractException("The quest has no such step.");
    }

    private string AccountIn(string mode) => QuestStateBuilder.Build(_events, mode).Account ?? string.Empty;

    private async Task<Guide> SetNoteAsync(Request request, CancellationToken cancellationToken)
    {
        var questId = request.Text("questId");
        var objectiveId = request.TextOrNull("objectiveId");
        var text = NoteText(request.Value("text"));
        var data = await DataAsync(cancellationToken).ConfigureAwait(false);
        var mode = data.Mode.ApiName();
        lock (_state)
        {
            var step = StepOrQuest(View(data), questId, objectiveId);
            _store.SetNote(new StoredNote(AccountIn(mode), mode, questId, step, text));
            _notes = null;
            Raise("guide.changed", new { questId });
        }

        return await GuideAsync(questId, cancellationToken).ConfigureAwait(false);
    }

    // Line breaks and tabs stay; other control characters do not.
    private static string NoteText(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String)
        {
            throw new ContractException("\"text\" must be text.");
        }

        var text = new string([.. value.GetString()!.ReplaceLineEndings("\n").Where(c => c is '\n' or '\t' || !char.IsControl(c))]).Trim();
        return text.Length <= LongestNote
            ? text
            : throw new ContractException($"A note can be {LongestNote} characters at most.");
    }

    /// <summary>
    /// "guide.addPicture": a recent screenshot by its id, or with null the file the player chooses. A closed
    /// file dialog changes nothing.
    /// </summary>
    private async Task<Guide> AddPictureAsync(Request request, CancellationToken cancellationToken)
    {
        var questId = request.Text("questId");
        var objectiveId = request.TextOrNull("objectiveId");
        var screenshot = request.TextOrNull("screenshot");
        var data = await DataAsync(cancellationToken).ConfigureAwait(false);
        var mode = data.Mode.ApiName();
        string step;
        string? folder;
        lock (_state)
        {
            step = StepOrQuest(View(data), questId, objectiveId);
            var account = AccountIn(mode);
            if (Pictures.Count(p => p.Mode == mode && p.QuestId == questId && p.ObjectiveId == step
                && (p.Account.Length == 0 || account.Length == 0 || p.Account == account)) >= MostPictures)
            {
                throw new ContractException($"There are {MostPictures} pictures here already. Remove one first.");
            }

            folder = _settings.ReadScreenshots ? ScreenshotFolder : null;
        }

        string source;
        DateTimeOffset? takenAt = null;
        if (screenshot is not null)
        {
            var shots = folder ?? throw new ContractException(ScreenshotsOff);
            var file = Screenshots(shots).FirstOrDefault(f => ScreenshotId(f.Name) == screenshot);
            if (file.Name is null)
            {
                throw new ContractException("That screenshot is not there any more.");
            }

            (source, takenAt) = (Path.Combine(shots, file.Name), file.Written);
        }
        else
        {
            var pick = _options.PickPicture ?? throw new ContractException("There is no file dialog here.");
            if (await pick(folder, cancellationToken).ConfigureAwait(false) is not { } chosen)
            {
                return await GuideAsync(questId, cancellationToken).ConfigureAwait(false);
            }

            source = chosen;
        }

        var picture = await SmallPicture.FromFileAsync(source, KeptSide, cancellationToken).ConfigureAwait(false);
        var id = Guid.NewGuid().ToString("n");
        Directory.CreateDirectory(PictureFolder);
        await File.WriteAllBytesAsync(PictureFile(id), picture, cancellationToken).ConfigureAwait(false);
        lock (_state)
        {
            _store.AddPicture(new StoredPicture(id, AccountIn(mode), mode, questId, step, takenAt, Now));
            _pictures = null;
            Raise("guide.changed", new { questId });
        }

        return await GuideAsync(questId, cancellationToken).ConfigureAwait(false);
    }

    private async Task<Guide> RemovePictureAsync(Request request, CancellationToken cancellationToken)
    {
        var id = request.Text("id");
        string questId;
        lock (_state)
        {
            var picture = Pictures.FirstOrDefault(p => p.Id == id) ?? throw new ContractException("There is no such picture.");
            questId = picture.QuestId;
            _store.RemovePicture(picture.Id);
            _pictures = null;
            Raise("guide.changed", new { questId });
        }

        try
        {
            File.Delete(PictureFile(id)); // the id is one the store knew
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _options.Log?.Invoke("a removed picture's file stays: " + e.GetType().Name);
        }

        return await GuideAsync(questId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The picture at an address of <see cref="NavigationPolicy.PicturesHost"/>, as a JPEG: one the player
    /// added, or a small one of a screenshot. Null for anything else.
    /// </summary>
    public async Task<byte[]?> PictureAsync(string url, CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.Host.Equals(NavigationPolicy.PicturesHost, StringComparison.OrdinalIgnoreCase)
            || PicturePath().Match(uri.AbsolutePath) is not { Success: true } asked)
        {
            return null;
        }

        var id = asked.Groups[2].Value;
        try
        {
            if (asked.Groups[1].Value == "s")
            {
                return await PreviewAsync(id, cancellationToken).ConfigureAwait(false);
            }

            bool known;
            lock (_state)
            {
                known = Pictures.Any(p => p.Id == id);
            }

            return known ? await File.ReadAllBytesAsync(PictureFile(id), cancellationToken).ConfigureAwait(false) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ContractException)
        {
            return null;
        }
    }

    // A small copy of a screenshot, made when first asked for and held for a while.
    private async Task<byte[]?> PreviewAsync(string id, CancellationToken cancellationToken)
    {
        lock (_previews)
        {
            if (_previews.TryGetValue(id, out var held))
            {
                return held;
            }
        }

        string? folder;
        lock (_state)
        {
            folder = _settings.ReadScreenshots ? ScreenshotFolder : null;
        }

        if (folder is null || Screenshots(folder).FirstOrDefault(f => ScreenshotId(f.Name) == id) is not { Name: { } name })
        {
            return null;
        }

        byte[] small;
        await _decoding.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            small = await SmallPicture.FromFileAsync(Path.Combine(folder, name), PreviewSide, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _decoding.Release();
        }

        lock (_previews)
        {
            if (_previews.TryAdd(id, small))
            {
                _previewOrder.Enqueue(id);
                if (_previewOrder.Count > PreviewsKept)
                {
                    _previews.Remove(_previewOrder.Dequeue());
                }
            }
        }

        return small;
    }

    [GeneratedRegex(@"^/(p|s)/([0-9A-Fa-f]{32})\.jpg$", RegexOptions.CultureInvariant)]
    private static partial Regex PicturePath();
}
