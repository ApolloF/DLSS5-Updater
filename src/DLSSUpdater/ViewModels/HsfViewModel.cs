using CommunityToolkit.Mvvm.ComponentModel;
using DLSSUpdater.Core;
using DLSSUpdater.Scan;

namespace DLSSUpdater.ViewModels;

/// <summary>
/// The "HSF" section of a game's Install tab: what HSF needs here, what is installed and the Install / Remove state. HSF is import only
/// (private licence), so the section shows once a release is imported or installed. The long work runs through <see cref="MainViewModel"/>
/// so it shares the busy gate.
/// </summary>
public sealed partial class HsfViewModel(GameViewModel game, Services services) : ObservableObject
{
    private LibraryBuild? _build;

    public event Action? Changed;

    public bool Visible => services.Hsf is not null && !Demo.Active && (_build is not null || Installed is not null);

    private InstalledComponent? Installed => game.Manifest?.Component(ComponentRegistry.Hsf);

    public string StatusLine => (Installed, _build) switch
    {
        ({ } i, _) => Loc.F("Installed_HSF_bit_add_on", i.Version ?? "?", (i.Extras.GetValueOrDefault("bits") ?? "64")) +
                      (_build is { } b && b.Id != i.BuildId ? Loc.F("is_imported_press_Reinstall_to_update", b.Label) : ""),
        (null, { } b) => Loc.F("Not_installed_HSF_imported", b.Label),
        _ => "",
    };

    public string BitsLine => game.Info.Effective.Is32Bit
        ? Loc.T("32_bit_game_the_app_places")
        : game.Info.Effective.Bits == 0
            ? Loc.T("Bitness_unknown_the_app_places_the")
            : Loc.T("64_bit_game_the_app_places");

    public string NeedsText => Loc.T("Needs") + string.Join("; ", HsfNeeds.For(HsfNeeds.NeedsFlowSource(game.Info.Effective.PrimaryApi, NativeDlss), services.Gpu)) + ". " + HsfNeeds.AntiCheat + ".";

    private bool NativeDlss => Installer.HasNativeDlss(game.Info, game.Manifest, game.SelectedTarget?.Dir ?? game.Root);

    public string? Blocked => game.Info.AntiCheat is { } ac ? Loc.F("anti_cheat_HSF_is_never_used", ac) : null;
    public bool HasBlocked => Blocked is not null;

    public bool CanInstall => _build is not null && Blocked is null && game.SelectedTarget is not null;
    public bool CanRemove => Installed is not null && game.SelectedTarget is not null;
    public string ActionText => Installed is null ? Loc.T("Install") : Loc.T("Reinstall");

    public void Refresh()
    {
        _build = services.Hsf is null ? null : HsfLibrary.Newest();
        OnPropertyChanged(string.Empty);
        Changed?.Invoke();
    }

    internal async Task InstallAsync(IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        if (!CanInstall || game.SelectedTarget is not { } target || services.Hsf is not { } hsf)
            throw new InvalidOperationException(Blocked ?? Loc.T("No_HSF_release_is_imported"));
        var over = services.Settings.Games.GetValueOrDefault(game.Id);
        var reshade = new HdrReShade(game.ReShadeChoice?.Tag, over?.Proxy, GameConfig.EffectiveReShade(services.Settings, game.Id), ReShadeIniTemplate.Load());
        await hsf.InstallAsync(game.Info, target.Dir, reshade, progress, ct);
        Log.Info($"{game.Name}: HSF installed");
    }

    internal async Task RemoveAsync(CancellationToken ct)
    {
        if (game.SelectedTarget is not { } target || services.Hsf is not { } hsf) return;
        await HsfService.RemoveAsync(game.Info, target.Dir, ct);
        Log.Info($"{game.Name}: HSF removed");
    }
}
