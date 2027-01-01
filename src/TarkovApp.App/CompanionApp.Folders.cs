namespace TarkovApp.App;

public sealed partial class CompanionApp
{
    /// <summary>
    /// Asks for a folder with the system's dialog, starting at the one in use. Null when the dialog was
    /// closed; the answer is saved with "settings.set" like a typed path.
    /// </summary>
    private async Task<string?> PickFolderAsync(Request request, CancellationToken cancellationToken)
    {
        var key = request.Text("key");
        if (key is not ("gameFolder" or "screenshotFolder"))
        {
            throw new ContractException("Only a folder setting can be picked.");
        }

        var pick = _options.PickFolder ?? throw new ContractException("There is no folder dialog here.");
        string? current;
        lock (_state)
        {
            current = key == "gameFolder" ? GameFolder : ScreenshotFolder;
        }

        var title = key == "gameFolder" ? "Choose the folder Escape from Tarkov is installed in" : "Choose the screenshot folder";
        return await pick(current, title, cancellationToken).ConfigureAwait(false);
    }
}
