using TarkovApp.Core;
using TarkovApp.Data;

namespace TarkovApp.App;

public sealed partial class CompanionApp
{
    private IReadOnlyList<DismissedSuggestion> _dismissed = [];

    /// <summary>"Not now": the suggestion stays away until the character is reset.</summary>
    private async Task<IReadOnlyList<Suggestion>> DismissSuggestionAsync(Request request, CancellationToken cancellationToken)
    {
        var id = request.Text("id");
        var data = await DataAsync(cancellationToken).ConfigureAwait(false);
        lock (_state)
        {
            var mode = data.Mode.ApiName();
            var logs = QuestStateBuilder.Build(_events, mode);
            if (data.Quests.Find(id) is null && !logs.Quests.ContainsKey(id))
            {
                throw new ContractException("There is no such quest.");
            }

            _store.DismissSuggestion(logs.Account, mode, id, ChangeTime(logs, id));
            _dismissed = _store.LoadDismissedSuggestions();
            return View(data).Suggestions();
        }
    }

    /// <summary>The quests set aside by this account's present character in this mode.</summary>
    private HashSet<string> DismissedIn(QuestLog log, string mode) =>
        [.. _dismissed
            .Where(d => d.Mode == mode
                && (d.Account.Length == 0 || d.Account == log.Account)
                && (log.ResetAt is null || d.At >= log.ResetAt))
            .Select(d => d.QuestId)];
}
