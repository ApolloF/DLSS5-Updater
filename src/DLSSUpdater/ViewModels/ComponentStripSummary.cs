using DLSSUpdater.Core;
namespace DLSSUpdater.ViewModels;

/// <summary>The one line the collapsed component strip shows instead of the release chips.</summary>
public static class ComponentStripSummary
{
    /// <param name="newReleases">Chips with a release the user hasn't opened yet.</param>
    /// <param name="gamesWithUpdates">Games that Update all would update.</param>
    /// <param name="checkedOnce">The first release check has finished; before that nothing is known to be current.</param>
    /// <param name="online">The last check reached GitHub; offline, the releases come from the cache.</param>
    public static string Text(int newReleases, int gamesWithUpdates, bool checkedOnce, bool online)
    {
        if (!checkedOnce) return Loc.T("Components_checking");
        var parts = new List<string>(3);
        if (newReleases > 0) parts.Add(newReleases == 1 ? Loc.T("1_new_release") : Loc.F("new_releases", newReleases));
        if (gamesWithUpdates > 0) parts.Add(gamesWithUpdates == 1 ? Loc.T("1_game_needs_updates") : Loc.F("games_need_updates", gamesWithUpdates));
        if (!online) parts.Add("offline");
        return Loc.T("Components_3") + (parts.Count == 0 ? Loc.T("all_current") : string.Join(" · ", parts));
    }
}
