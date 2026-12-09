using System.Diagnostics.CodeAnalysis;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DLSSUpdater.Core;
using DLSSUpdater.Scan;
using Microsoft.Win32;

namespace DLSSUpdater.ViewModels;

/// <summary>
/// The "Detection" section of a game's Install tab: what the scan found for graphics API, bitness, engine, Unreal version, main exe and
/// mod folder, each overridable by hand. The values live in <see cref="GameOverride.Tech"/>; every consumer reads
/// <see cref="GameInfo.Effective"/>, so a change here reaches the installer, the advisor, HDR matching, ReShade naming and the limiters.
/// </summary>
public sealed partial class TechOverrideViewModel : ObservableObject
{
    private readonly GameViewModel _game;
    private readonly Services _services;

    public TechOverrideViewModel(GameViewModel game, Services services)
    {
        _game = game;
        _services = services;
        Api = new AutoPick(Loc.T("Graphics_API"), Loc.T("Which_API_the_game_renders_with"),
            v => Set(t => t with { Apis = v is null ? null : (GraphicsApis)int.Parse(v) }));
        Bits = new AutoPick(Loc.T("Bitness_2"), Loc.T("32_or_64_bit_Decides_which"),
            v => Set(t => t with { Bits = v is null ? null : int.Parse(v) }));
        Engine = new AutoPick(Loc.T("Engine"), Loc.T("The_game_engine_Decides_which_RenoDX"),
            v => Set(t => t with { Engine = v is null ? null : Enum.Parse<GameEngine>(v), EngineVersion = null }));
        UeVersion = new AutoPick(Loc.T("Unreal_version"), Loc.T("Unreal_5_games_get_HDR_switched"),
            v => Set(t => t with { EngineVersion = v }));
        MainExe = new AutoPick(Loc.T("Main_executable"), Loc.T("The_exe_treated_as_the_game"),
            v => Set(t => t with { MainExe = v }, rescan: true));
        ModFolder = new AutoPick(Loc.T("Mod_folder"), Loc.T("Where_mods_and_ReShade_go_by"),
            v => Set(t => t with { ModFolder = v }));
    }

    public AutoPick Api { get; }
    public AutoPick Bits { get; }
    public AutoPick Engine { get; }
    public AutoPick UeVersion { get; }
    public AutoPick MainExe { get; }
    public AutoPick ModFolder { get; }

    public IReadOnlyList<AutoPick> Rows => [Api, Bits, Engine, UeVersion, MainExe, ModFolder];

    public bool AnySet => _game.Info.Manual is { IsEmpty: false };

    [SuppressMessage("Performance", "CA1822", Justification = "bound from XAML through the view model instance; WPF bindings cannot target static members")]
    public bool Visible => !Demo.Active;

    /// <summary>One line with what the app uses now, for the section header.</summary>
    public string Summary => _game.Info.Effective.Label is { Length: > 0 } l ? l : Loc.T("nothing_detected");

    /// <summary>Rebuilds every picker from the scan and the saved overrides.</summary>
    public void Refresh()
    {
        var info = _game.Info;
        var detected = info.Tech;
        var manual = info.Manual;

        Api.Fill(TechOverrides.ApiText(detected.Apis) + (detected.ApisGuessed ? Loc.T("guessed") : ""),
            TechOverrides.ApiChoices.Select(a => new DlssChoice(((int)a).ToString(), GraphicsApiInfo.List(a).Replace(", ", " + "))),
            manual?.Apis is { } apis ? ((int)apis).ToString() : null);
        Bits.Fill(detected.Bits == 0 ? Loc.T("not_read") : detected.Bits + "-bit",
            [new DlssChoice("64", "64-bit"), new DlssChoice("32", "32-bit")], manual?.Bits?.ToString());
        Engine.Fill(TechOverrides.EngineText(detected.Engine),
            Enum.GetValues<GameEngine>().Where(e => e != GameEngine.Unknown).Select(e => new DlssChoice(e.ToString(), TechOverrides.EngineText(e))),
            manual?.Engine?.ToString());
        UeVersion.Fill(detected.EngineVersion ?? "unknown", TechOverrides.UnrealVersions.Select(v => new DlssChoice(v, v)), manual?.EngineVersion);
        UeVersion.Visible = info.Effective.Engine == GameEngine.Unreal;

        MainExe.Fill(info.Exes.FirstOrDefault() is { } first ? Path.GetFileName(first) : Loc.T("none_found"),
            info.Exes.Take(12).Select(e => new DlssChoice(e, Path.GetRelativePath(info.Root, e))), manual?.MainExe);
        ModFolder.Fill(Rel(detected.ModFolder) ?? Loc.T("the_exe_s_folder"),
            ModFolderCandidates(info).Select(d => new DlssChoice(d, Rel(d) ?? d)), manual?.ModFolder);

        OnPropertyChanged(nameof(AnySet));
        OnPropertyChanged(nameof(Summary));
    }

    private string? Rel(string? path) =>
        path is null ? null : FileUtil.IsUnder(path, _game.Info.Root) ? Path.GetRelativePath(_game.Info.Root, path) : path;

    private static IEnumerable<string> ModFolderCandidates(GameInfo info) =>
        info.Exes.Select(Path.GetDirectoryName).OfType<string>().Append(info.Root).Distinct(StringComparer.OrdinalIgnoreCase).Take(12);

    private void Set(Func<TechOverride, TechOverride> change, bool rescan = false)
    {
        TechOverrides.Update(_services.Settings, _game.Info, change);
        _services.Settings.Save();
        Apply(rescan);
    }

    // Deferred: this runs inside a ComboBox selection change, and the reload refills the lists of the same boxes.
    private void Apply(bool rescan)
    {
        void Run()
        {
            if (rescan && _services.Rescan is { } scan) _ = scan(_game);
            else _game.Load(_game.Info);
            Refresh();
        }
        if (System.Windows.Application.Current?.Dispatcher is { } d) d.BeginInvoke(Run);
        else Run();
    }

    [RelayCommand]
    private void ResetAll()
    {
        var hadExe = _game.Info.Manual?.MainExe is not null;
        TechOverrides.ResetAll(_services.Settings, _game.Info);
        _services.Settings.Save();
        Apply(hadExe);
    }

    [RelayCommand]
    private void BrowseExe()
    {
        var dlg = new OpenFileDialog { Filter = Loc.T("Game_executable_exe"), Title = Loc.T("Select_the_game_s_main_executable"), InitialDirectory = _game.Info.Root };
        if (dlg.ShowDialog() != true) return;
        if (!FileUtil.IsUnder(dlg.FileName, _game.Info.Root))
        {
            Log.Warn($"{_game.Name}: {dlg.FileName} is outside the game folder, so it isn't used.");
            return;
        }
        Set(t => t with { MainExe = FileUtil.Normalize(dlg.FileName) }, rescan: true);
    }

    [RelayCommand]
    private void BrowseModFolder()
    {
        var dlg = new OpenFolderDialog { Title = Loc.T("Folder_the_mods_go_into"), InitialDirectory = _game.Info.Root };
        if (dlg.ShowDialog() == true) Set(t => t with { ModFolder = FileUtil.Normalize(dlg.FolderName) });
    }
}
