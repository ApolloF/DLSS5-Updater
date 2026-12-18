using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DLSSUpdater.Core;
using DLSSUpdater.Scan;

namespace DLSSUpdater.ViewModels;

public enum RowState { None, Current, Update, Missing }

public sealed partial class ComponentRow(string key, string initialName) : ObservableObject
{
    public string Key { get; } = key;
    /// <summary>The topic behind the row's ⓘ button.</summary>
    public string HelpTopic { get; } = HelpTopics.ForComponent(key);
    /// <summary>The OptiScaler row is renamed to the build it shows.</summary>
    [ObservableProperty] private string _name = initialName;
    [ObservableProperty] private bool _enabled = true;
    /// <summary>Hidden when it doesn't apply to the install mode (the NR add-ons in OptiScaler mode, see <see cref="ComponentTable.Rule"/>).</summary>
    [ObservableProperty] private bool _visible = true;
    /// <summary>False when the mode requires this component (ReShade in ReShade-only mode).</summary>
    [ObservableProperty] private bool _editable = true;
    [ObservableProperty] private string _installed = "—";
    [ObservableProperty] private string _latest = "—";
    [ObservableProperty] private RowState _state;
}

public sealed record DlssRow(string RelPath, string Kind, string Current, string Latest, RowState State);

/// <summary>A config base choice; Name null = the current settings. GameOnly presets belong to one game.</summary>
public sealed record PresetChoice(string? Name, bool GameOnly, string Label)
{
    public override string ToString() => Label;
}

/// <summary>A DLSS version choice; Tag null = follow the default.</summary>
public sealed record DlssChoice(string? Tag, string Label)
{
    public override string ToString() => Label;
}

/// <summary>One entry of the language picker: the setting value and how it is shown.</summary>
public sealed record LanguageChoice(string Code, string Name)
{
    public override string ToString() => Name;
}

public sealed record ModeChoice(InstallMode Mode, string Label, string Description)
{
    /// <summary>The install modes, the OptiScaler entry named after the build the app installs.</summary>
    public static ModeChoice[] All { get; } =
    [
        new(InstallMode.OptiScaler, OptiSources.F5.Name, Loc.F("loads_into_the_game_and_brings", OptiSources.F5.Name)),
        new(InstallMode.ReShadeOnly, Loc.T("ReShade_add_ons_3"), Loc.T("ReShade_loads_into_the_game_with")),
    ];

    public override string ToString() => Label;
}

public sealed record TargetOption(string Dir, string Label, string? Exe)
{
    public override string ToString() => Label;
}

/// <summary>Shared app state the per-game view models read from.</summary>
public sealed class Services
{
    public required AppSettings Settings { get; init; }
    public required ComponentStore Store { get; init; }
    public required Installer Installer { get; init; }
    public string? DlssNrSha { get; set; }
    /// <summary>ReShade add-ons, shader packs and presets; null in tests that don't need them.</summary>
    public ReShadeExtras? Extras { get; set; }
    /// <summary>Runs work as a busy-gated job of the main window (null in tests).</summary>
    public Func<string, Func<CancellationToken, Task>, Task>? RunJob { get; set; }
    public Func<IProgress<TransferProgress>>? Progress { get; set; }
    /// <summary>Scans a game again after something changed in it.</summary>
    public Func<GameViewModel, Task>? Rescan { get; set; }
    /// <summary>
    /// Downloads an offered older catalog build as a busy-gated job, hands its library id to the callback (which sets the pick) and
    /// refreshes the lists. False, with a status line and a log line, when it didn't come; null in tests that don't need it.
    /// </summary>
    public Func<CatalogBuildKind, string, Action<string>, Task<bool>>? PickCatalogBuild { get; set; }
    public string? ReShadeSha { get; set; }
    /// <summary>The mod catalog and the RenoDX HDR service; null switches the HDR section off (tests build Services without them).</summary>
    public CatalogState? Catalog { get; init; }
    public HdrService? Hdr { get; init; }
    /// <summary>The Luma component's installer; null hides the Luma section.</summary>
    public LumaService? Luma { get; init; }
    /// <summary>The HSF component's installer (import only); null hides the HSF section.</summary>
    public HsfService? Hsf { get; init; }
    /// <summary>The frame limiters (driver, add-ons, Unreal cap); null hides the Frame limit section.</summary>
    public FrameLimitService? FrameLimit { get; init; }
    /// <summary>DXVK and its Lilium HDR build; null hides the DXVK section.</summary>
    public DxvkService? Dxvk { get; init; }
    /// <summary>The catalog builds of a component the library doesn't have; the build pickers list them as "· download". None in the demo or without a catalog.</summary>
    public IReadOnlyList<CatalogOffer> CatalogOffers(CatalogBuildKind kind) =>
        Demo.Active || Catalog?.Document?.Sections is not { } sections ? [] : Store.OfferedBuilds(kind, sections, BuildFlags.LecramCatalogOff);

    /// <summary>The primary display's refresh rate for the frame-limit hint; 0 = unknown.</summary>
    public Func<int> RefreshHz { get; init; } = DisplayRefresh.Hz;
    /// <summary>The graphics card, read once at startup; the method advisor judges the games against it.</summary>
    public GpuInfo Gpu { get; set; } = GpuInfo.Unknown;
}

public sealed partial class GameViewModel : ObservableObject
{
    private readonly Services _s;
    private bool _loading;

    public GameViewModel(GameInfo info, Services services)
    {
        _s = services;
        Hdr = new HdrViewModel(this, services);
        Detection = new TechOverrideViewModel(this, services);
        FrameLimit = new FrameLimitViewModel(this, services);
        Dxvk = new DxvkViewModel(this, services);
        Luma = new LumaViewModel(this, services);
        Hsf = new HsfViewModel(this, services);
        _modChoices = ModPicker.Available(false);
        Components = [.. ComponentTable.Rows.Select(r => new ComponentRow(r.Key, r.Name))];
        foreach (var c in Components) c.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(ComponentRow.Enabled)) return;
            if (c.Key == "opti" && !_loading) Mode = ComponentTable.ModeFor(c.Enabled);
            // The rows this one needs follow it (ComponentTable.Follow). While loading, only the NR add-ons' rows do, so a loaded
            // install shows as it is.
            var id = ComponentTable.Rows.First(r => r.Key == c.Key).Id;
            if (!_loading || ComponentTable.NrAddonIds.Contains(id))
                foreach (var (follower, on) in ComponentTable.Follow(id, c.Enabled, Mode, MfgStandaloneOk))
                    Components.First(r => r.Key == ComponentTable.KeyOf(follower)).Enabled = on;
            OnPropertyChanged(nameof(AnyEnabled));
            if (c.Key is "mfg" or "reshade" or "opti") NotifyMfgRoute();
            OnPropertyChanged(nameof(RenoDxEnabled));
            OnPropertyChanged(nameof(LecramEnabled));
            OnPropertyChanged(nameof(BothAddonsEnabled));
            OnPropertyChanged(nameof(NrAddonWarning));
            RefreshConflicts();
            RefreshAddonPairStatus();
            RefreshModPick();
            if (!_loading) SyncPick();
        };
        Info = info;
        Load(info);
    }

    public GameInfo Info { get; private set; }
    public HdrViewModel Hdr { get; }
    public TechOverrideViewModel Detection { get; }
    public FrameLimitViewModel FrameLimit { get; }
    public DxvkViewModel Dxvk { get; }
    public LumaViewModel Luma { get; }
    public HsfViewModel Hsf { get; }
    public string Id => Info.Id;
    public string Name => Info.Name;
    public string Source => Info.Source;
    public string Root => Info.Root;
    public bool IsManual => Info.Source is "Manual" or "Library";

    public ObservableCollection<TargetOption> Targets { get; } = [];
    public ObservableCollection<ComponentRow> Components { get; }
    public ObservableCollection<DlssRow> DlssRows { get; } = [];
    public IReadOnlyList<string> ProxyNames => IsReShadeOnly ? AppSettings.ReShadeProxyNames : AppSettings.ProxyNames;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReShadeOnly), nameof(ProxyNames), nameof(ProxyHint), nameof(ShowOptiBuild))]
    private InstallMode _mode;

    public bool IsReShadeOnly => Mode == InstallMode.ReShadeOnly;
    public string ProxyHint => MfgStandaloneRoute ? Loc.F("MFG_Unlock_s_standalone_goes_next", string.Join(", ", MfgRoute.ProxyNames))
        : IsReShadeOnly
        ? Loc.T("Files_go_next_to_the_game")
        : Loc.T("Files_go_next_to_the_game_2");

    private MfgRoute.Choice? _mfgRoute;

    /// <summary>
    /// Whether MFG Unlock could run as its standalone here, whatever the ticks (<see cref="MfgRoute.Availability"/> for this install folder
    /// and the MFG Unlock build installs take, the newest cached one while offline), with the file name it would take. Worked out when first
    /// asked after a refresh: it reads the dlls beside the exe.
    /// </summary>
    public MfgRoute.Choice MfgRouteChoice => _mfgRoute ??= SelectedTarget is null ? new(null, Loc.T("MFG_standalone_no_folder"))
        : MfgRoute.Availability(SelectedTarget.Dir, Manifest, _s.Store.MfgHasStandalone(null), _s.Store.EffectiveMfgTag(null), MfgProxyOverride);

    /// <summary>With OptiScaler off, MFG Unlock neither needs ReShade nor goes with it (<see cref="ComponentTable.Follow"/>).</summary>
    public bool MfgStandaloneOk => IsReShadeOnly && MfgRouteChoice.Standalone;

    /// <summary>The ticks take the standalone route: MFG Unlock on, OptiScaler and ReShade off, and the standalone possible here.</summary>
    public bool MfgStandaloneRoute => IsReShadeOnly && On("mfg") && !On("reshade") && MfgStandaloneOk;

    /// <summary>The line under the component table that says how MFG Unlock goes in (ReShade + add-ons mode), and why not standalone.</summary>
    public string? MfgRouteText
    {
        get
        {
            // Next to OptiScaler there is one route, as before: no line.
            if (!On("mfg") || !IsReShadeOnly) return null;
            if (!On("reshade"))
                return MfgStandaloneOk ? Loc.F("MFG_Unlock_standalone_as", MfgRouteChoice.Proxy) : Loc.F("MFG_Unlock_needs_ReShade_here", MfgRouteChoice.Reason);
            return MfgStandaloneOk ? Loc.T("MFG_Unlock_ReShade_add_on_untick") : Loc.F("MFG_Unlock_ReShade_add_on_no_standalone", MfgRouteChoice.Reason);
        }
    }

    public bool HasMfgRouteText => MfgRouteText is not null;
    public bool MfgRouteWarns => On("mfg") && IsReShadeOnly && !On("reshade") && !MfgStandaloneOk;

    private string? MfgProxyOverride => _s.Settings.Games.GetValueOrDefault(Id)?.MfgStandaloneProxy;

    /// <summary>The standalone's file name for this game: "Auto · dxgi.dll" first, then each name with no other file beside the exe.</summary>
    public IReadOnlyList<DlssChoice> MfgProxyChoices
    {
        get
        {
            var dir = SelectedTarget?.Dir;
            var auto = dir is null ? null : MfgRoute.PickProxy(dir, Manifest, null).Proxy;
            var list = new List<DlssChoice> { new(null, Loc.F("Auto_4", auto ?? Loc.T("none_free"))) };
            foreach (var name in MfgRoute.ProxyNames)
                if (dir is not null && MfgRoute.After(dir, Manifest, name) is null) list.Add(new(name, name));
                else if (name.Equals(MfgProxyOverride, StringComparison.OrdinalIgnoreCase)) list.Add(new(name, Loc.F("in_use_2", name)));
            return list;
        }
    }

    public DlssChoice MfgProxyChoice
    {
        get => MfgProxyChoices.FirstOrDefault(c => string.Equals(c.Tag, MfgProxyOverride, StringComparison.OrdinalIgnoreCase)) ?? MfgProxyChoices[0];
        set
        {
            if (value is null || _loading || string.Equals(value.Tag, MfgProxyOverride, StringComparison.OrdinalIgnoreCase)) return;
            _s.Settings.For(Id).MfgStandaloneProxy = value.Tag;
            _s.Settings.Save();
            RefreshMfgRoute();
        }
    }

    /// <summary>
    /// Works the route out again (the folder, the record, the MFG Unlock build or the file name changed). When the standalone stops being
    /// possible while the ticks take it, ReShade comes back on, as <see cref="ComponentTable.Follow"/> would have done; the route line says so.
    /// </summary>
    private void RefreshMfgRoute()
    {
        var was = _mfgRoute?.Standalone == true;
        _mfgRoute = null;
        if (was && !_loading && IsReShadeOnly && On("mfg") && !On("reshade") && !MfgStandaloneOk)
            Components.First(c => c.Key == "reshade").Enabled = true;
        NotifyMfgRoute();
    }

    private void NotifyMfgRoute()
    {
        foreach (var name in new[] { nameof(MfgRouteChoice), nameof(MfgStandaloneOk), nameof(MfgStandaloneRoute), nameof(MfgRouteText), nameof(HasMfgRouteText),
                     nameof(MfgRouteWarns), nameof(MfgProxyChoices), nameof(MfgProxyChoice), nameof(ProxyHint), nameof(ShowProxyReset) })
            OnPropertyChanged(name);
        if (_rowsBuilt) RefreshConfigRows();
    }

    partial void OnModeChanged(InstallMode value)
    {
        ApplyModeToRows();
        if (IsReShadeOnly && !On("renodx") && !On("lecram") && !On("uplift")) Components.First(c => c.Key == "dlssnr").Enabled = false;
        if (!ProxyNames.Contains(Proxy, StringComparer.OrdinalIgnoreCase)) Proxy = IsReShadeOnly ? AutoReShadeProxy : "dxgi.dll";
        RefreshModPick();
        if (_loading) return;
        _s.Settings.For(Id).Mode = value == _s.Settings.DefaultMode ? null : value;
        _s.Settings.Save();
        SyncPick();
        RefreshStatus();
    }

    private void ApplyModeToRows()
    {
        foreach (var c in Components)
        {
            var rule = ComponentTable.Rule(c.Key, Mode);
            c.Visible = rule.Visible;
            c.Editable = rule.Editable;
            if (rule.On is { } on) c.Enabled = on;
        }
        OnPropertyChanged(nameof(AnyEnabled));
    }

    [ObservableProperty] private TargetOption? _selectedTarget;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProxyDiffersFromAuto), nameof(ShowProxyReset))]
    private string _proxy = "dxgi.dll";

    /// <summary>The proxy name the app would pick: from the graphics API in ReShade-only mode, else the default of the settings.</summary>
    private string AutoProxy => IsReShadeOnly ? AutoReShadeProxy : _s.Settings.DefaultProxy;
    public string ProxyAutoText => Loc.F("Auto_4", AutoProxy);
    public bool ProxyDiffersFromAuto => !Proxy.Equals(AutoProxy, StringComparison.OrdinalIgnoreCase);
    /// <summary>The reset button of the proxy name; the standalone's own name resets through its "Auto" entry.</summary>
    public bool ShowProxyReset => ProxyDiffersFromAuto && !MfgStandaloneRoute;

    [RelayCommand]
    private void ResetProxy() => Proxy = AutoProxy;
    [ObservableProperty] private InstallManifest? _manifest;
    [ObservableProperty] private DlssChoice? _dlssChoice;
    [ObservableProperty] private DlssChoice? _nrChoice;
    public ObservableCollection<DlssChoice> NrChoices { get; } = [];
    public string? EffectiveNrId => NrChoice?.Tag ?? _s.Settings.DlssNrId;
    public bool CanSwitchNr => Manifest?.DlssNr == true;
    public bool CanUndoNr => Manifest?.PreviousDlssNrId is not null;

    [ObservableProperty] private DlssChoice? _renoDxChoice;
    [ObservableProperty] private DlssChoice? _lecramChoice;
    public ObservableCollection<DlssChoice> RenoDxChoices { get; } = [];
    public ObservableCollection<DlssChoice> LecramChoices { get; } = [];
    /// <summary>The ShortFuse build this game installs: its own pick, else the default of the settings.</summary>
    public string? EffectiveRenoDxId => RenoDxChoice?.Tag ?? _s.Settings.RenoDxId;
    public string? EffectiveLecramId => LecramChoice?.Tag ?? _s.Settings.LecramId;
    /// <summary>Generation of the Lecram build this game uses; it decides which Lecram options apply.</summary>
    public LecramGeneration? EffectiveLecramGeneration => _s.Store.LecramBuildFor(EffectiveLecramId)?.Generation;

    [ObservableProperty] private DlssChoice? _reShadeChoice;
    public ObservableCollection<DlssChoice> ReShadeChoices { get; } = [];

    /// <summary>Where ReShade goes in this game: the proxy name (from the API, or the file name chosen here) or the Vulkan layer.</summary>
    public ReShadeTarget ReShadeTargetNow
    {
        get
        {
            var over = _s.Settings.Games.GetValueOrDefault(Id);
            var manual = IsReShadeOnly && Manifest?.ReShadeVulkan != true ? Manifest?.Proxy ?? over?.Proxy : null;
            return ReShadeNaming.Resolve(Info.Effective, optiScalerLoads: !IsReShadeOnly, manual, DxvkDlls.InstalledIn(Manifest));
        }
    }

    /// <summary>"dxgi.dll · 64-bit · DX12 games load ReShade as dxgi.dll", under the ReShade row.</summary>
    public string ReShadeTargetText
    {
        get
        {
            var t = ReShadeTargetNow;
            return Loc.F("bit", t.Display, t.Bits, t.Reason);
        }
    }

    /// <summary>One line when the dll ReShade would replace belongs to another mod (Special K, DXVK, ENB ...); null otherwise.</summary>
    public string? ReShadeForeignWarning =>
        SelectedTarget is null || Demo.Active || !On("reshade") || ReShadeTargetNow.DllName is not { } name ? null
            : ReShadeInstall.ForeignWarning(Info, SelectedTarget.Dir, name, Manifest);

    public bool HasReShadeForeignWarning => ReShadeForeignWarning is not null;

    private string AutoReShadeProxy => ReShadeNaming.ForApi(Info.Effective.PrimaryApi) ?? ReShadeNaming.Default;

    [ObservableProperty] private DlssChoice? _optiChoice;
    [ObservableProperty] private DlssChoice? _upliftChoice;
    public ObservableCollection<DlssChoice> OptiChoices { get; } = [];
    public ObservableCollection<DlssChoice> UpliftChoices { get; } = [];
    /// <summary>The OptiScaler build this game installs: its own pick, else the default; null is the newest F5 release.</summary>
    public string? EffectiveOptiTag => OptiChoice?.Tag ?? _s.Settings.OptiTag;
    /// <summary>
    /// The build the next install writes this game's OptiScaler options for: its pick, else the default, else the newest release
    /// (unknown before the first check, which means the tested build).
    /// </summary>
    internal (OptiSource Source, string? Tag) OptiBuildForRows => (OptiSources.OfTag(EffectiveOptiTag ?? _s.Store.Opti?.Tag), EffectiveOptiTag ?? _s.Store.Opti?.Tag);
    public string? EffectiveUpliftTag => UpliftChoice?.Tag ?? _s.Settings.UpliftTag;
    public bool RenoDxEnabled => On("renodx");
    public bool LecramEnabled => On("lecram");
    public bool BothAddonsEnabled => RenoDxEnabled && LecramEnabled;
    public string? NrAddonWarning => BothAddonsEnabled ? NrAddons.Conflict(NrAddon.RenoDx, [NrAddon.Lecram]) : null;

    /// <summary>What clashes in the current selection (<see cref="Installer.Conflicts"/>); stays visible after the user confirmed it.</summary>
    public string? ConflictWarning => SelectedTarget is null ? null : Installer.Conflicts(SelectedTarget.Dir, BuildOptions(false, false), _s.Store.Opti?.Tag) is { Count: > 0 } c ? string.Join(Environment.NewLine, c) : null;
    public bool HasConflictWarning => ConflictWarning is not null;

    private void RefreshConflicts()
    {
        OnPropertyChanged(nameof(ConflictWarning));
        OnPropertyChanged(nameof(HasConflictWarning));
    }

    private static NrAddon? AddonOf(string key) => key switch
    {
        "renodx" => NrAddon.RenoDx,
        "lecram" => NrAddon.Lecram,
        "uplift" => NrAddon.Uplift,
        _ => null,
    };

    public string? SfLecramMessage => _s.Store.SfLecramMessage(RenoDxEnabled, LecramEnabled, EffectiveRenoDxId, EffectiveLecramId);
    public bool HasSfLecramMessage => SfLecramMessage is not null;
    public string PairStatusText => PairStatus switch
    {
        AddonPairStatus.Works => Loc.T("Works"),
        AddonPairStatus.Crashed => Loc.T("Crashed"),
        _ => Loc.T("Not_tested_together_yet"),
    };
    public AddonPairStatus PairStatus => _s.Store.PairTestFor(EffectiveRenoDxId, EffectiveLecramId)?.Status ?? AddonPairStatus.Untested;
    public bool IsPairCrashed => PairStatus == AddonPairStatus.Crashed;
    public bool CanMarkAddonPair => BothAddonsEnabled && _s.Store.RenoDxBuildFor(EffectiveRenoDxId) is not null && _s.Store.LecramBuildFor(EffectiveLecramId) is not null;

    public void RefreshAddonPairStatus()
    {
        OnPropertyChanged(nameof(SfLecramMessage));
        OnPropertyChanged(nameof(HasSfLecramMessage));
        OnPropertyChanged(nameof(PairStatus));
        OnPropertyChanged(nameof(PairStatusText));
        OnPropertyChanged(nameof(IsPairCrashed));
        OnPropertyChanged(nameof(CanMarkAddonPair));
        MarkPairWorkingCommand.NotifyCanExecuteChanged();
        MarkPairCrashedCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanMarkAddonPair))]
    private void MarkPairWorking() => MarkAddonPair(AddonPairStatus.Works);

    [RelayCommand(CanExecute = nameof(CanMarkAddonPair))]
    private void MarkPairCrashed() => MarkAddonPair(AddonPairStatus.Crashed);

    private void MarkAddonPair(AddonPairStatus status)
    {
        try
        {
            _s.Store.MarkAddonPair(_s.Settings, EffectiveRenoDxId, EffectiveLecramId, status);
            RefreshAddonPairStatus();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Log.Error("Could not mark the ShortFuse + Lecram pair", ex); Views.Dialog.Show(Loc.T("Could_not_mark_pair"), UserErrors.Message(ex)); }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLocalPresetSelected))]
    private PresetChoice? _presetChoice;
    [ObservableProperty] private string _detailTab = "Install";
    [ObservableProperty] private DriverProfileViewModel? _driver;
    /// <summary>The Add-ons &amp; shaders tab; created when the tab is first opened.</summary>
    [ObservableProperty] private ReShadeExtrasViewModel? _extras;
    public bool ShowExtrasTab => !Demo.Active && _s.Extras is not null;

    /// <summary>The exe the driver profile is matched on.</summary>
    public string? DriverExe => SelectedTarget?.Exe ?? Info.MainExe;

    partial void OnDetailTabChanged(string value)
    {
        if (value == "Config") EnsureConfigRows();
        if (value == "Extras" && ShowExtrasTab)
        {
            Extras ??= new ReShadeExtrasViewModel(this, _s);
            Extras.Load();
        }
        if (value != "Nvidia" || Demo.Active) return;
        if (Driver is null && DriverExe is { } exe)
        {
            var over = _s.Settings.Games.GetValueOrDefault(Id) ?? new GameOverride();
            Driver = new DriverProfileViewModel(exe, Name, Features, Info.FgVersion, over, () =>
            {
                _s.Settings.Games[Id] = over;
                _s.Settings.Save();
            });
        }
        if (Driver is { Loaded: false, Busy: false } d) d.LoadCommand.Execute(null);
    }

    public static string GlobalPreset => Loc.T("Current_settings");
    public ObservableCollection<PresetChoice> PresetChoices { get; } = [];
    public bool IsLocalPresetSelected => PresetChoice is { GameOnly: true };

    public void RebuildPresetChoices()
    {
        var wasLoading = _loading;
        _loading = true;
        PresetChoices.Clear();
        PresetChoices.Add(new PresetChoice(null, false, GlobalPreset));
        foreach (var p in _s.Settings.AllPresets) PresetChoices.Add(new PresetChoice(p.Name, false, p.Name));
        foreach (var p in GameConfig.LocalPresets(_s.Settings, Id)) PresetChoices.Add(new PresetChoice(p.Name, true, p.Name + Loc.T("this_game")));
        var current = _s.Settings.PresetFor(Id);
        var local = current is not null && GameConfig.LocalPresets(_s.Settings, Id).Contains(current);
        PresetChoice = current is null ? PresetChoices[0] : PresetChoices.First(c => c.Name == current.Name && c.GameOnly == local);
        _loading = wasLoading;
    }

    partial void OnPresetChoiceChanged(PresetChoice? value)
    {
        if (_loading || value is null) return;
        _s.Settings.For(Id).Preset = value.Name;
        _s.Settings.Save();
        RefreshConfigRows();
    }

    public IReadOnlyList<OptionChoice> IniModeChoices { get; private set; } = [];

    /// <summary>How this game treats its existing config files; the first choice follows Settings.</summary>
    public OptionChoice IniModeChoice
    {
        get => IniModeChoices.FirstOrDefault(c => c.Value == _s.Settings.Games.GetValueOrDefault(Id)?.IniMode) ?? IniModeChoices[0];
        set
        {
            if (value is null) return;
            _s.Settings.For(Id).IniMode = value.Value;
            _s.Settings.Save();
            OnPropertyChanged();
        }
    }

    private void RebuildIniModeChoices()
    {
        var global = SettingsOptions.IniModes.FirstOrDefault(m => m.Value == _s.Settings.IniMode) ?? SettingsOptions.IniModes[0];
        IniModeChoices = [new OptionChoice(Loc.F("Default_3", global.Label), null, Loc.T("Follows_Settings") + global.Description), .. SettingsOptions.IniModes];
        OnPropertyChanged(nameof(IniModeChoices));
        OnPropertyChanged(nameof(IniModeChoice));
    }

    private ModChoice? _pickedMod;

    private IReadOnlyList<ModChoice> _modChoices = [];
    public IReadOnlyList<ModChoice> ModChoices => _modChoices;

    /// <summary>The mod whose options the Game config tab shows. Follows the NR route in use until the user picks one; not saved.</summary>
    public ModChoice ModSelection
    {
        get => _pickedMod ?? ModPicker.Choice(ModChoices, DefaultMod);
        set
        {
            if (value is null) return;
            _pickedMod = value;
            NotifyModShown();
        }
    }

    private Mod DefaultMod => ModPicker.DefaultFor(IsReShadeOnly, On("uplift"), On("lecram"), On("renodx"));

    public bool ShowOptiNr => ModPicker.Shows(ModSelection.Mod, Mod.OptiScalerNr);
    /// <summary>The build picker above OptiScaler's options; ReShade-only mode installs no OptiScaler.</summary>
    public bool ShowOptiBuild => ShowOptiNr && !IsReShadeOnly;
    public bool ShowReShade => ModPicker.Shows(ModSelection.Mod, Mod.ReShade);
    public bool ShowMfg => ModPicker.Shows(ModSelection.Mod, Mod.Mfg);
    public bool ShowRenoDx => IsReShadeOnly && ModPicker.Shows(ModSelection.Mod, Mod.RenoDx);
    public bool ShowLecram => IsReShadeOnly && ModPicker.Shows(ModSelection.Mod, Mod.Lecram);
    public bool ShowUplift => IsReShadeOnly && ModPicker.Shows(ModSelection.Mod, Mod.Uplift);

    /// <summary>Mode or ticks changed: keep the user's pick while that mod is still listed; otherwise follow the route.</summary>
    private void RefreshModPick()
    {
        var available = ModPicker.Available(IsReShadeOnly);
        if (!_modChoices.SequenceEqual(available))
        {
            _modChoices = available;
            OnPropertyChanged(nameof(ModChoices));
        }
        if (_pickedMod is not null) _pickedMod = ModChoices.FirstOrDefault(c => c.Mod == _pickedMod.Mod);
        NotifyModShown();
    }

    /// <summary>The OptiScaler build this game installs changed: its row, the cards and the options that build has follow it.</summary>
    public void RefreshBuildName()
    {
        RefreshModPick();
        RefreshStatus();
        if (!_loading) SyncPick();
        if (_rowsBuilt) RefreshConfigRows();
    }

    private void NotifyModShown()
    {
        OnPropertyChanged(nameof(ModSelection));
        OnPropertyChanged(nameof(ShowOptiNr));
        OnPropertyChanged(nameof(ShowOptiBuild));
        OnPropertyChanged(nameof(ShowReShade));
        OnPropertyChanged(nameof(ShowMfg));
        OnPropertyChanged(nameof(ShowRenoDx));
        OnPropertyChanged(nameof(ShowLecram));
        OnPropertyChanged(nameof(ShowUplift));
    }

    public ObservableCollection<GameOptionViewModel> ReShadeRows { get; } = [];
    public ObservableCollection<GameOptionViewModel> MfgRows { get; } = [];
    public ObservableCollection<GameOptionViewModel> RenoDxRows { get; } = [];
    public ObservableCollection<GameOptionViewModel> LecramRows { get; } = [];
    public ObservableCollection<GameOptionViewModel> UpliftRows { get; } = [];
    public ObservableCollection<GameOptionViewModel> NrRows { get; } = [];
    public ObservableCollection<GameOptionViewModel> PictureRows { get; } = [];
    public ObservableCollection<GameOptionViewModel> OverlayRows { get; } = [];
    public ObservableCollection<GameOptionViewModel> PresentRows { get; } = [];
    public ObservableCollection<GameOptionViewModel> TonemapRows { get; } = [];
    public ObservableCollection<GameOptionViewModel> HdrRows { get; } = [];
    private IEnumerable<GameOptionViewModel> ConfigRows => ReShadeRows.Concat(MfgRows).Concat(RenoDxRows).Concat(LecramRows).Concat(UpliftRows).Concat(NrRows).Concat(PictureRows).Concat(OverlayRows).Concat(PresentRows).Concat(TonemapRows).Concat(HdrRows);
    private bool _rowsBuilt;

    /// <summary>Built when the Game config tab first opens: most games never need them.</summary>
    private void EnsureConfigRows()
    {
        if (_rowsBuilt) return;
        _rowsBuilt = true;
        // "Load MFG Unlock early" is ReShade's LoadFromDllMain on the add-on route and [MFGUNLOCK] EarlyLoad in MFGUnlock-Core.ini on the
        // standalone route: one stored override, shown in the group of the route the ticks take.
        var early = GameOptionViewModel.Definitions.ReShade.Single(d => d.Key == "LoadFromDllMain");
        foreach (var d in GameOptionViewModel.Definitions.ReShade)
            ReShadeRows.Add(new GameOptionViewModel(d, true, _s.Settings, Id, shown: d == early ? () => !MfgStandaloneRoute : null));
        MfgRows.Add(new GameOptionViewModel(early, true, _s.Settings, Id, shown: () => MfgStandaloneRoute));
        Fill(MfgRows, GameOptionViewModel.Definitions.Mfg, true);
        Fill(RenoDxRows, GameOptionViewModel.Definitions.RenoDx, true);
        Fill(LecramRows, GameOptionViewModel.Definitions.Lecram, true, () => _s.Store.LecramBuildFor(EffectiveLecramId));
        Fill(UpliftRows, GameOptionViewModel.Definitions.Uplift, true);
        Fill(NrRows, GameOptionViewModel.Definitions.Nr, false, opti: () => OptiBuildForRows);
        Fill(PictureRows, GameOptionViewModel.Definitions.Picture, false, opti: () => OptiBuildForRows);
        Fill(OverlayRows, GameOptionViewModel.Definitions.Overlay, false, opti: () => OptiBuildForRows);
        Fill(PresentRows, GameOptionViewModel.Definitions.Present, false, opti: () => OptiBuildForRows);
        Fill(TonemapRows, GameOptionViewModel.Definitions.Tonemap, false, opti: () => OptiBuildForRows);
        Fill(HdrRows, GameOptionViewModel.Definitions.HdrOutput, false, opti: () => OptiBuildForRows);

        void Fill(ObservableCollection<GameOptionViewModel> rows, IEnumerable<IniOptionViewModel> defs, bool reShade, Func<AddonBuild?>? lecram = null,
            Func<(OptiSource, string?)>? opti = null)
        {
            foreach (var d in defs) rows.Add(new GameOptionViewModel(d, reShade, _s.Settings, Id, lecram, opti));
        }
    }

    private void RefreshConfigRows()
    {
        foreach (var r in ConfigRows) r.Refresh();
    }

    /// <summary>Presets or global settings changed: rebuild what the Game config tab shows.</summary>
    public void RefreshConfig()
    {
        RebuildPresetChoices();
        RebuildIniModeChoices();
        RefreshConfigRows();
    }

    public ObservableCollection<DlssChoice> DlssChoices { get; } = [];
    public bool HasStreamline => Info.Streamline.Count > 0;

    /// <summary>Tag to install: this game's pin, else the global pin, else null (latest).</summary>
    public string? EffectiveDlssTag => DlssChoice?.Tag ?? _s.Settings.DlssTag;

    public bool HasDlss => Info.Dlss.Count > 0;

    /// <summary>What the game ships, plus DLSS SR when OptiScaler (which can run DLSS in any game) is installed.</summary>
    public GameFeatures Features => Info.Features | (IsOptiInstalled && HasDlssForOpti ? GameFeatures.SR : GameFeatures.None);
    private bool HasDlssForOpti => Manifest?.Files.Any(f => Path.GetFileName(f).Equals("nvngx_dlss.dll", StringComparison.OrdinalIgnoreCase)) == true;

    /// <summary>Short list for the game list / header, e.g. "RR · FG · Reflex" (SR is implied by the DLSS badge).</summary>
    public string FeatureBadge => string.Join(" · ", new[]
    {
        Info.Features.HasFlag(GameFeatures.RR) ? Loc.T("RR") : null,
        Info.Features.HasFlag(GameFeatures.FG) ? Info.FgVersion is { Major: >= 310 } ? Loc.T("FG_MFG") : Loc.T("FG") : null,
        Info.Features.HasFlag(GameFeatures.Reflex) ? Loc.T("Reflex") : null,
    }.OfType<string>());
    public bool HasFeatureBadge => FeatureBadge.Length > 0;
    /// <summary>The NVIDIA driver profile tab; the demo never opens the driver.</summary>
    [SuppressMessage("Performance", "CA1822", Justification = "bound from XAML through the view model instance; WPF bindings cannot target static members")]
    public bool ShowDriverTab => !Demo.Active;
    /// <summary>"DX12 · 64-bit · Unreal 5.4": what the game's files say about how it renders.</summary>
    public string TechBadge => Info.Manual is { IsEmpty: false } ? Info.Effective.Label + Loc.T("set_by_you_2") : Info.Effective.Label;
    public bool HasTechBadge => TechBadge.Length > 0;
    public string TechTip => Info.Effective.Details;
    public bool HasAntiCheat => Info.AntiCheat is not null;
    public string? AntiCheat => Info.AntiCheat;
    public bool IsInstalled => Manifest is not null || Info.Installs.Count > 0;
    public bool IsOptiInstalled => Manifest?.Opti == true;
    public string? ModBadge => Manifest?.ModLabel();
    public bool AnyEnabled => Components.Any(c => c.Enabled);

    public string DlssBadge
    {
        get
        {
            var v = Info.Dlss.Where(d => d.Kind == "SR").Select(d => d.Version).Max()
                    ?? Info.Dlss.Select(d => d.Version).Max();
            return v is null ? "DLSS" : Loc.F("DLSS_2", v.Major, v.Minor, Math.Max(v.Build, 0));
        }
    }

    /// <summary>The game's DLSS differs from the one this app would install (newer release, or the chosen pin).</summary>
    public bool DlssOutdated => HasDlss && LatestDlss is not null && !DlssCurrent;
    public string? DlssOutdatedTip => !DlssOutdated ? null : DlssPinned ? Loc.T("Not_the_DLSS_version_chosen_for") : Loc.T("Newer_DLSS_available");
    public string DlssBadgeText => DlssBadge + (DlssOutdated ? " ↑" : "");
    /// <summary>What the DLSS badge's colour means: yellow outline behind, green outline current.</summary>
    public string DlssBadgeTip => DlssOutdatedTip ?? (DlssCurrent ? Loc.T("DLSS_up_to_date") : Loc.T("DLSS_version_found_in_the_game"));
    public bool DlssCurrent => LatestDlss is { } l && Info.Dlss.All(d => d.Version is { } v && (DlssPinned ? Trim(v) == l : Trim(v) >= l));

    [ObservableProperty] private bool _needsUpdate;

    /// <summary>A component of the main install (OptiScaler, ReShade, DLSS ...) is behind; <see cref="NeedsUpdate"/> also counts ReShade add-ons, shaders and the preset.</summary>
    public bool CoreNeedsUpdate { get; private set; }

    /// <summary>The ReShade add-ons, shader packs or preset installed in this game that differ from what Settings and the catalog say now.</summary>
    public IReadOnlyList<string> ExtrasToUpdate =>
        Demo.Active || _s.Extras is null || SelectedTarget is null || Manifest is null ? [] : _s.Extras.ComponentsToUpdate(Info, SelectedTarget.Dir, Manifest);

    /// <summary>Recomputes <see cref="NeedsUpdate"/> after the catalog or the extras settings changed.</summary>
    public void RefreshExtrasUpdate()
    {
        NeedsUpdate = CoreNeedsUpdate || ExtrasToUpdate.Count > 0;
        OnPropertyChanged(nameof(ActionText));
    }

    public string ActionText => Manifest is null ? Loc.T("Install") : CoreNeedsUpdate ? Loc.T("Update") : Loc.T("Reinstall");

    /// <summary>The RenoDX HDR mod in this game has a newer catalog build, another pick or changed settings to apply.</summary>
    public bool NeedsHdrUpdate => Hdr.NeedsUpdate;
    public bool NeedsFrameLimitUpdate => FrameLimit.NeedsUpdate;
    public bool NeedsDxvkUpdate => Dxvk.NeedsUpdate;
    public bool NeedsLumaUpdate => Luma.NeedsUpdate;

    public string Subtitle => Info.MainExe is { } exe ? Path.GetFileName(exe) : Loc.T("No_executable_found");

    private Version? LatestDlss => (_s.Store.DlssFor(EffectiveDlssTag)?.Version) is { } v ? Trim(v) : null;
    private bool DlssPinned => EffectiveDlssTag is not null;
    private static Version Trim(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    public void Load(GameInfo info)
    {
        if (Driver is not null && Driver.Features != Features) Driver = null; // rebuilt with the new scan when the tab opens
        Info = info;
        TechOverrides.Attach(_s.Settings, info);
        _pickedMod = null;
        _loading = true;
        var over = _s.Settings.Games.GetValueOrDefault(Id);

        Targets.Clear();
        foreach (var t in BuildTargets(info, over?.TargetDir, info.Manual?.ModFolder)) Targets.Add(t);
        var preferred = info.Installs.FirstOrDefault() ?? over?.TargetDir ?? info.Manual?.ModFolder;
        SelectedTarget = Targets.FirstOrDefault(t => preferred is not null && t.Dir.Equals(preferred, StringComparison.OrdinalIgnoreCase))
                         ?? Targets.FirstOrDefault();

        RebuildDlssChoices();
        RebuildPresetChoices();
        RebuildIniModeChoices();
        _loading = false;
        LoadManifest();
        Detection.Refresh();
        OnPropertyChanged(string.Empty);
    }

    /// <summary>"Default" plus every DLSS SDK release; keeps the game's pin selected.</summary>
    public void RebuildDlssChoices()
    {
        var wasLoading = _loading;
        _loading = true;
        var pinned = _s.Settings.Games.GetValueOrDefault(Id)?.DlssTag;
        DlssChoices.Clear();
        var global = _s.Settings.DlssTag ?? Loc.F("latest_2", (_s.Store.Dlss is { } l ? " · " + l.Tag : ""));
        DlssChoices.Add(new DlssChoice(null, Loc.F("Default_3", global)));
        foreach (var r in _s.Store.DlssReleases.Concat(ComponentStore.CachedReleases(Component.Dlss)).DistinctBy(r => r.Tag)) DlssChoices.Add(new DlssChoice(r.Tag, r.Tag));
        if (pinned is not null && DlssChoices.All(c => c.Tag != pinned)) DlssChoices.Add(new DlssChoice(pinned, pinned));
        DlssChoice = DlssChoices.FirstOrDefault(c => c.Tag == pinned) ?? DlssChoices[0];
        RebuildNrChoices();
        RebuildAddonChoices();
        _loading = wasLoading;
    }

    public void RebuildNrChoices()
    {
        var loading = _loading;
        _loading = true;
        var pin = _s.Settings.Games.GetValueOrDefault(Id)?.DlssNrId;
        NrChoices.Clear();
        var versions = ComponentStore.DlssNrVersions;
        var global = _s.Settings.DlssNrId;
        var follows = versions.FirstOrDefault(v => v.Id == global) ?? (global is null && versions is [var first, ..] ? first : null);
        var def = new PickerDefault(follows?.Id, follows?.ToPickerEntry().Label ?? Loc.T("none_in_library"), global is null);
        var builds = BuildPickerList.Merge(versions.Select(v => v.ToPickerEntry()), _s.CatalogOffers(CatalogBuildKind.DlssNr).Select(o => o.ToEntry()));
        foreach (var c in GamePickerLabels.Compose(def, builds, pin: pin)) NrChoices.Add(new DlssChoice(c.Tag, c.Label));
        if (pin is not null && NrChoices.All(c => c.Tag != pin)) NrChoices.Add(new DlssChoice(pin, Loc.T("Missing_NR_file_import_again")));
        NrChoice = NrChoices.FirstOrDefault(c => c.Tag == pin) ?? NrChoices[0];
        _loading = loading;
    }

    /// <summary>
    /// The build dropdowns of the component table (add-ons, ReShade, OptiScaler, GITC Uplift): the default first, then
    /// the builds newest first, labelled by <see cref="GamePickerLabels"/>.
    /// </summary>
    public void RebuildAddonChoices()
    {
        var loading = _loading;
        _loading = true;
        var over = _s.Settings.Games.GetValueOrDefault(Id);
        var m = Manifest;
        RenoDxChoice = FillAddonChoices(RenoDxChoices, AddonKind.RenoDx, over?.RenoDxId, CatalogBuildKind.RenoDx, m?.RenoDx == true ? (m.RenoDxId, m.RenoDxTag) : null);
        LecramChoice = FillAddonChoices(LecramChoices, AddonKind.Lecram, over?.LecramId, CatalogBuildKind.Lecram, m?.Lecram == true ? (m.LecramId, m.LecramTag) : null);
        ReShadeChoice = FillReShadeChoices(over?.ReShadeId, m?.ReShade == true ? m.ReShadeId : null);
        OptiChoice = FillBuildChoices(OptiChoices, _s.Store.Library(LibraryKind.OptiScaler), _s.Settings.OptiTag, _s.Store.Opti?.Tag, over?.OptiTag, m?.Opti == true ? m.OptiTag : null, _s.Store.OptiOffers());
        UpliftChoice = FillBuildChoices(UpliftChoices, _s.Store.Library(LibraryKind.Uplift), _s.Settings.UpliftTag, _s.Store.Uplift?.Tag, over?.UpliftTag, m?.Uplift == true ? m.UpliftTag : null);
        _loading = loading;
        OnPropertyChanged(nameof(EffectiveLecramGeneration));
        RefreshAddonPairStatus();
        if (_rowsBuilt) RefreshConfigRows();
    }

    /// <summary>"newest: OptiScaler F5 v0.1.38", what a default that follows the releases installs now.</summary>
    internal static string NewestOptiLabel(ComponentStore store) =>
        store.Opti is { } r ? Loc.F("newest_3", OptiSources.F5.Name, OptiSources.RawTag(r.Tag)) : Loc.F("newest_4", OptiSources.F5.Name);

    internal static string NewestUpliftLabel(ComponentStore store) => store.Uplift is { } r ? Loc.F("newest_5", r.Tag) : "newest";

    /// <summary>
    /// The default first ("Newest · OptiScaler F5 v0.1.38", "· download" while the release isn't in the library), then the library
    /// newest first, then a game pick the library lost (downloaded on install).
    /// </summary>
    private static DlssChoice FillBuildChoices(ObservableCollection<DlssChoice> list, IReadOnlyList<LibraryBuild> builds, string? global, string? newest, string? pin, string? installed,
        IReadOnlyList<PickerChoice>? offers = null)
    {
        var tag = global ?? newest;
        var inLibrary = builds.FirstOrDefault(b => b.Id == tag);
        var offered = offers?.FirstOrDefault(o => o.Tag == tag);
        var def = new PickerDefault(tag, inLibrary?.Label ?? offered?.Name ?? tag ?? Loc.T("marker_newest"), global is null, Download: tag is not null && inLibrary is null);
        list.Clear();
        foreach (var c in GamePickerLabels.Compose(def, builds.Select(b => new PickerChoice(b.Id, b.Label)).Concat(offers ?? []).ToList(), installed, pin, newest))
            list.Add(new DlssChoice(c.Tag, c.Label));
        if (pin is not null && list.All(c => c.Tag != pin)) list.Add(new DlssChoice(pin, pin + BuildPickerList.DownloadSuffix));
        return list.FirstOrDefault(c => c.Tag == pin) ?? list[0];
    }

    /// <summary>
    /// The default first: "Newest · 6.8.0 · Stable (add-on)" while it follows a channel, "Default · &lt;build&gt;" when it names one build.
    /// Then the other moving channels and every build in the library. Channels have no single newest build, so no row is marked newest.
    /// </summary>
    private DlssChoice FillReShadeChoices(string? pin, string? installed)
    {
        var store = _s.Store;
        var effective = store.EffectiveReShadePick(null);
        var follows = store.ReShadeBuildFor(null);
        var channel = ReShadePick.IsChannel(effective);
        var def = new PickerDefault(effective, follows?.Label ?? store.ReShade?.Tag ?? Loc.T("none_yet"), channel, Download: follows is null && store.ReShade is not null);
        var builds = new[] { ReShadeChannel.Stable, ReShadeChannel.StableNoAddons, ReShadeChannel.Nightly }
            .Select(c => new PickerChoice(ReShadePick.ForChannel(c), Loc.T("Newest_6") + ReShadeBuild.ChannelLabel(c).ToLowerInvariant()))
            .Concat(store.ReShadeBuilds.Select(b => new PickerChoice(b.Id, b.Label))).ToList();
        ReShadeChoices.Clear();
        foreach (var c in GamePickerLabels.Compose(def, builds, installed, pin, channel ? effective : string.Empty))
            ReShadeChoices.Add(new DlssChoice(c.Tag, c.Label));
        if (pin is not null && ReShadeChoices.All(c => c.Tag != pin)) ReShadeChoices.Add(new DlssChoice(pin, Loc.T("Missing_ReShade_build_import_again")));
        return ReShadeChoices.FirstOrDefault(c => c.Tag == pin) ?? ReShadeChoices[0];
    }

    partial void OnReShadeChoiceChanged(DlssChoice? value)
    {
        if (_loading) return;
        _s.Settings.For(Id).ReShadeId = value?.Tag;
        _s.Settings.Save();
        RefreshStatus();
    }

    private DlssChoice FillAddonChoices(ObservableCollection<DlssChoice> list, AddonKind kind, string? pin, CatalogBuildKind? catalogKind, (string? Id, string? Tag)? installed)
    {
        var builds = _s.Store.AddonBuilds(kind);
        var global = _s.Settings.AddonId(kind);
        var pinned = builds.FirstOrDefault(b => b.Id == global);
        var follows = pinned ?? (builds is [var first, ..] ? first : null);
        var def = new PickerDefault(follows?.Id, follows?.PickerLabel ?? Loc.T("none_imported"), pinned is null);
        var offers = catalogKind is { } ck ? _s.CatalogOffers(ck).Select(o => o.ToEntry()) : [];
        var inGame = installed is { } i ? builds.FirstOrDefault(b => b.Matches(i.Id, i.Tag))?.Id : null;
        list.Clear();
        foreach (var c in GamePickerLabels.Compose(def, BuildPickerList.Merge(builds.Select(b => b.ToPickerEntry()), offers), inGame, pin))
            list.Add(new DlssChoice(c.Tag, c.Label));
        if (pin is not null && list.All(c => c.Tag != pin)) list.Add(new DlssChoice(pin, Loc.T("Missing_add_on_file_import_again")));
        return list.FirstOrDefault(c => c.Tag == pin) ?? list[0];
    }

    private void AddonPicksChanged()
    {
        _s.Settings.Save();
        OnPropertyChanged(nameof(EffectiveLecramGeneration));
        RefreshAddonPairStatus();
        if (_rowsBuilt) RefreshConfigRows();
        RefreshStatus();
        // Lecram's card follows the build this game uses (its host, whether it runs without DLSS).
        RefreshAdvice();
    }

    partial void OnRenoDxChoiceChanged(DlssChoice? value)
    {
        if (_loading) return;
        if (CatalogOffer.IsOffer(value?.Tag)) { _ = DownloadPickAsync(CatalogBuildKind.RenoDx, value!.Tag!, id => _s.Settings.For(Id).RenoDxId = id); return; }
        _s.Settings.For(Id).RenoDxId = value?.Tag;
        AddonPicksChanged();
    }

    partial void OnLecramChoiceChanged(DlssChoice? value)
    {
        if (_loading) return;
        if (CatalogOffer.IsOffer(value?.Tag)) { _ = DownloadPickAsync(CatalogBuildKind.Lecram, value!.Tag!, id => _s.Settings.For(Id).LecramId = id); return; }
        _s.Settings.For(Id).LecramId = value?.Tag;
        AddonPicksChanged();
    }

    /// <summary>
    /// The user picked a "· download" entry: the build comes first, then it becomes this game's pick. A download that doesn't come puts the
    /// lists back to the saved picks. The default is never touched.
    /// </summary>
    private async Task DownloadPickAsync(CatalogBuildKind kind, string offerTag, Action<string> select)
    {
        var picked = _s.PickCatalogBuild is { } pick && await pick(kind, offerTag, id => { select(id); _s.Settings.Save(); });
        if (picked) return;
        RebuildNrChoices();
        RebuildAddonChoices();
    }

    partial void OnOptiChoiceChanged(DlssChoice? value)
    {
        if (_loading) return;
        _s.Settings.For(Id).OptiTag = value?.Tag;
        _s.Settings.Save();
        RefreshBuildName();
    }

    partial void OnUpliftChoiceChanged(DlssChoice? value)
    {
        if (_loading) return;
        _s.Settings.For(Id).UpliftTag = value?.Tag;
        _s.Settings.Save();
        RefreshStatus();
    }

    partial void OnNrChoiceChanged(DlssChoice? value)
    {
        if (_loading) return;
        if (CatalogOffer.IsOffer(value?.Tag)) { _ = DownloadPickAsync(CatalogBuildKind.DlssNr, value!.Tag!, id => _s.Settings.For(Id).DlssNrId = id); return; }
        _s.Settings.For(Id).DlssNrId = value?.Tag;
        _s.Settings.Save();
        RefreshStatus();
        RefreshAdvice();
    }

    partial void OnDlssChoiceChanged(DlssChoice? value)
    {
        if (_loading) return;
        _s.Settings.For(Id).DlssTag = value?.Tag;
        _s.Settings.Save();
        RefreshStatus();
    }

    private static IEnumerable<TargetOption> BuildTargets(GameInfo info, string? custom, string? modFolder = null)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in info.Installs)
            if (seen.Add(dir)) yield return Option(info.Root, dir, info.Exes.FirstOrDefault(e => Path.GetDirectoryName(e)!.Equals(dir, StringComparison.OrdinalIgnoreCase)));
        foreach (var exe in info.Exes.Take(8))
        {
            var dir = Path.GetDirectoryName(exe)!;
            if (seen.Add(dir)) yield return Option(info.Root, dir, exe);
        }
        if (custom is not null && Directory.Exists(custom) && seen.Add(custom)) yield return Option(info.Root, custom, null);
        if (modFolder is not null && Directory.Exists(modFolder) && seen.Add(modFolder)) yield return Option(info.Root, modFolder, null);
        if (seen.Add(info.Root)) yield return Option(info.Root, info.Root, null);
    }

    private static TargetOption Option(string root, string dir, string? exe)
    {
        var rel = FileUtil.IsUnder(dir, root) ? Path.GetRelativePath(root, dir) : dir;
        var label = rel == "." ? Loc.T("game_folder") : rel;
        if (exe is not null) label += "   ·   " + Path.GetFileName(exe);
        return new TargetOption(dir, label, exe);
    }

    public void AddCustomTarget(string dir)
    {
        var opt = Option(Root, dir, null);
        Targets.Add(opt);
        SelectedTarget = opt;
    }

    partial void OnSelectedTargetChanged(TargetOption? value)
    {
        if (_loading) return;
        if (value is not null) _s.Settings.For(Id).TargetDir = value.Dir;
        _s.Settings.Save();
        LoadManifest();
    }

    partial void OnProxyChanged(string value)
    {
        if (_loading) return;
        _s.Settings.For(Id).Proxy = value;
        _s.Settings.Save();
    }

    private void LoadManifest()
    {
        _loading = true;
        Manifest = SelectedTarget is null ? null : Demo.Active ? Demo.ManifestAt(SelectedTarget.Dir) : InstallManifest.Load(SelectedTarget.Dir);
        _mfgRoute = null;
        var over = _s.Settings.Games.GetValueOrDefault(Id);
        Mode = Manifest is { } im && (im.Opti || im.ReShade || im.MfgStandalone is not null) ? im.Mode : over?.Mode ?? _s.Settings.DefaultMode;
        Proxy = Manifest?.Proxy ?? _s.Settings.Games.GetValueOrDefault(Id)?.Proxy ?? ExistingOptiProxy() ?? (IsReShadeOnly ? AutoReShadeProxy : _s.Settings.DefaultProxy);

        var m = Manifest;
        Set("opti", m?.Opti ?? true);
        Set("reshade", m?.ReShade ?? _s.Settings.InstallReShade);
        Set("mfg", m?.Mfg ?? _s.Settings.InstallMfgUnlock);
        Set("dlssnr", m?.DlssNr ?? (_s.Settings.InstallDlssNr && (!IsReShadeOnly || _s.Settings.InstallRenoDx || _s.Settings.InstallLecram || _s.Settings.InstallUplift)));
        Set("renodx", m?.RenoDx ?? _s.Settings.InstallRenoDx);
        Set("lecram", m?.Lecram ?? _s.Settings.InstallLecram);
        Set("uplift", m?.Uplift ?? _s.Settings.InstallUplift);
        Set("dlss", m?.Dlss ?? HasDlss); // nothing to replace in games that don't ship DLSS
        Set("streamline", m?.Streamline ?? (_s.Settings.InstallStreamline && HasStreamline));
        ApplyModeToRows();
        // The pickers mark the build installed in this target.
        RebuildNrChoices();
        RebuildAddonChoices();
        if (!ProxyNames.Contains(Proxy, StringComparer.OrdinalIgnoreCase)) Proxy = "dxgi.dll";
        _loading = false;
        RefreshStatus();
        RefreshAdvice();

        void Set(string key, bool on) => Components.First(c => c.Key == key).Enabled = on;
    }

    /// <summary>A manual OptiScaler install keeps its proxy name so the update replaces the file the game loads.</summary>
    private string? ExistingOptiProxy() => SelectedTarget is null || Demo.Active ? null
        : AppSettings.ProxyNames.FirstOrDefault(n => File.Exists(Path.Combine(SelectedTarget.Dir, n)) && Installer.IsOptiScaler(Path.Combine(SelectedTarget.Dir, n)));

    /// <summary>Recomputes installed-vs-latest for every component and DLSS file.</summary>
    public void RefreshStatus()
    {
        RefreshConflicts();
        RefreshMfgRoute();
        var m = Manifest;
        var store = _s.Store;

        // The row names the build actually installed (an OptiScaler-NR install of an older version until its update installs F5).
        Components.First(c => c.Key == "opti").Name = OptiSources.NameOf(m?.Opti == true ? m.OptiTag : null);
        Row("opti", m?.Opti == true ? m.OptiTag : null, EffectiveOptiTag ?? store.Opti?.Tag, true);
        Row("reshade", m?.ReShade == true ? (m.ReShadeVulkan ? Loc.T("Vulkan_layer_2") : InstalledVersion(ReShadeInstalledName(m))) : null, ReShadeLatest(), ReShadeCurrent(m));
        OnPropertyChanged(nameof(ReShadeTargetNow));
        OnPropertyChanged(nameof(ReShadeTargetText));
        OnPropertyChanged(nameof(ReShadeForeignWarning));
        OnPropertyChanged(nameof(HasReShadeForeignWarning));
        Row("mfg", m?.Mfg == true ? m.MfgTag : null, store.Mfg?.Tag, true);
        if (!Info.Streamline.Any(d => !d.Installed && d.Name.Equals("sl.dlss_g.dll", StringComparison.OrdinalIgnoreCase)) && m?.Mfg != true)
        {
            // MFG Unlock only unlocks frame generation the game ships through Streamline; the installer skips it here.
            var mfgRow = Components.First(c => c.Key == "mfg");
            mfgRow.Latest = Loc.T("game_has_no_Streamline_FG");
            mfgRow.State = RowState.Missing;
        }
        var nrPath = ComponentStore.DlssNrFor(EffectiveNrId);
        var nrFile = m?.Uplift == true ? Path.Combine(ComponentStore.UpliftNrDir, ComponentStore.DlssNrFile) : ComponentStore.DlssNrFile;
        var gameNr = SelectedTarget is null ? null : Path.Combine(SelectedTarget.Dir, nrFile);
        var nrInGame = gameNr is not null && (Demo.Active ? m?.DlssNr == true : File.Exists(gameNr));
        Row("dlssnr", nrInGame ? InstalledVersion(nrFile) : null,
            File.Exists(nrPath) ? FileUtil.Format(FileUtil.ReadVersion(nrPath)) : null,
            !nrInGame || (File.Exists(nrPath) && (Demo.Active || FileUtil.SameFile(gameNr!, nrPath))));
        var sf = store.RenoDxBuildFor(EffectiveRenoDxId);
        var lecram = store.LecramBuildFor(EffectiveLecramId);
        Row("renodx", m?.RenoDx == true ? InstalledAddon(AddonKind.RenoDx, m.RenoDxId, m.RenoDxTag) : null, sf?.Name, sf is not null && sf.Matches(m?.RenoDxId, m?.RenoDxTag));
        Row("lecram", m?.Lecram == true ? InstalledAddon(AddonKind.Lecram, m.LecramId, m.LecramTag) : null, lecram?.Name, lecram is not null && lecram.Matches(m?.LecramId, m?.LecramTag));
        Row("uplift", m?.Uplift == true ? m.UpliftTag : null, EffectiveUpliftTag ?? store.Uplift?.Tag, true);
        OnPropertyChanged(nameof(CanSwitchNr));
        OnPropertyChanged(nameof(CanUndoNr));
        RefreshAddonPairStatus();

        var latest = LatestDlss;
        DlssRows.Clear();
        foreach (var d in Info.Dlss)
        {
            var rel = Path.GetRelativePath(Root, d.Path);
            var ok = d.Version is { } v && latest is not null && (DlssPinned ? Trim(v) == latest : Trim(v) >= latest);
            var state = d.Version is null || latest is null ? RowState.None : ok ? RowState.Current : RowState.Update;
            DlssRows.Add(new DlssRow(rel, d.Kind, FileUtil.Format(d.Version), latest is null ? "—" : FileUtil.Format(latest), state));
        }
        var slLatest = store.Streamline?.Version;
        var interposer = Info.Streamline.FirstOrDefault(d => d.Kind == "SL");
        if (interposer is not null)
        {
            var extra = Info.Streamline.Count - 1;
            var rel = Path.GetRelativePath(Root, interposer.Path) + (extra > 0 ? Loc.F("sl_dll", extra) : "");
            var cur = interposer.Version is { } v ? Trim(v) : null;
            var state = cur is null || slLatest is null ? RowState.None : cur == Trim(slLatest) ? RowState.Current : RowState.Update;
            DlssRows.Add(new DlssRow(rel, Loc.T("SL"), FileUtil.Format(cur), slLatest is null ? "—" : FileUtil.Format(slLatest), state));
        }

        var dlssRow = Components.First(c => c.Key == "dlss");
        dlssRow.Installed = m?.Dlss == true ? m.DlssTag ?? "—" : HasDlss ? "game" : "—";
        dlssRow.Latest = _s.Store.DlssFor(EffectiveDlssTag)?.Tag ?? "—";
        dlssRow.State = !HasDlss ? RowState.Missing : DlssCurrent ? RowState.Current : RowState.Update;

        var slRow = Components.First(c => c.Key == "streamline");
        slRow.Installed = interposer?.Version is { } iv ? FileUtil.Format(Trim(iv)) : HasStreamline ? "game" : Loc.T("not_used_2");
        slRow.Latest = store.Streamline?.Tag ?? "—";
        slRow.State = !HasStreamline ? RowState.None
            : interposer?.Version is { } sv && slLatest is not null && Trim(sv) == Trim(slLatest) ? RowState.Current
            : m?.Streamline == true ? RowState.Update : RowState.None;

        // Deep Fried Chicken and DLSS5-Feeder left the app: a game an older version put them in needs the update that takes them out.
        CoreNeedsUpdate = m is not null && (Components.Where(c => c.Key != "dlss" || m.Dlss).Any(c => c.State == RowState.Update && IsTracked(m, c.Key))
                                            || m.Dfc || m.Component(ComponentRegistry.Feeder) is not null);
        RefreshExtrasUpdate();
        OnPropertyChanged(nameof(ActionText));
        OnPropertyChanged(nameof(IsInstalled));
        OnPropertyChanged(nameof(IsOptiInstalled));
        OnPropertyChanged(nameof(ModBadge));
        OnPropertyChanged(nameof(DlssCurrent));
        OnPropertyChanged(nameof(DlssOutdated));
        OnPropertyChanged(nameof(DlssOutdatedTip));
        OnPropertyChanged(nameof(DlssBadgeTip));
        OnPropertyChanged(nameof(DlssBadgeText));
        RefreshHdr();
    }

    /// <summary>Recomputes the HDR section; Update all and the Updates filter read <see cref="NeedsHdrUpdate"/>.</summary>
    public void RefreshHdr()
    {
        Hdr.Refresh();
        OnPropertyChanged(nameof(NeedsHdrUpdate));
        FrameLimit.Refresh();
        OnPropertyChanged(nameof(NeedsFrameLimitUpdate));
        Dxvk.Refresh();
        OnPropertyChanged(nameof(NeedsDxvkUpdate));
        Luma.Refresh();
        OnPropertyChanged(nameof(NeedsLumaUpdate));
        Hsf.Refresh();
    }

    private static bool IsTracked(InstallManifest m, string key) => key switch
    {
        "opti" => m.Opti,
        "reshade" => m.ReShade,
        "mfg" => m.Mfg,
        "dlssnr" => m.DlssNr,
        "renodx" => m.RenoDx,
        "lecram" => m.Lecram,
        "uplift" => m.Uplift,
        "streamline" => m.Streamline,
        _ => m.Dlss,
    };

    private void Row(string key, string? installed, string? latest, bool hashMatches)
    {
        var row = Components.First(c => c.Key == key);
        row.Installed = installed ?? "—";
        row.Latest = latest ?? "—";
        row.State = latest is null ? RowState.Missing
            : installed is null ? RowState.None
            : key is "reshade" or "dlssnr" or "renodx" or "lecram" ? (hashMatches ? RowState.Current : RowState.Update)
            : installed == latest ? RowState.Current : RowState.Update;
    }

    /// <summary>Version installs would use: the imported dll, the downloaded one, or the reshade.me release not downloaded yet.</summary>
    private string? ReShadeLatest()
    {
        var store = _s.Store;
        if (store.ReShadeBuildFor(ReShadeChoice?.Tag) is { } build) return store.ReShadeNewerOnline(ReShadeChoice?.Tag) ?? build.Version;
        return _s.Settings.AutoDownloadReShade && store.ReShade is { } r ? r.Tag : null;
    }

    private bool ReShadeCurrent(InstallManifest? m)
    {
        if (m?.ReShade != true) return true;
        if (_s.Store.ReShadeBuildFor(ReShadeChoice?.Tag) is { } want)
        {
            var same = want.Matches(m.ReShadeId) || (m.ReShadeId is null && (want.Sha64 == m.ReShadeSha || want.Sha32 == m.ReShadeSha));
            // The default follows the newest Stable build: one reshade.me has but the library doesn't yet is newer than what's installed.
            return same && _s.Store.ReShadeNewerOnline(ReShadeChoice?.Tag) is null;
        }
        // Auto download not fetched yet: compare the installed file with the release version.
        var installed = SelectedTarget is null ? null : FileUtil.ReadVersion(Path.Combine(SelectedTarget.Dir, ReShadeInstalledName(m)));
        return installed is null || _s.Store.ReShade?.Version is not { } latest || Trim(installed) >= Trim(latest);
    }

    private static Version? Trim3(Version? v) => v is null ? null : Trim(v);

    /// <summary>ReShade64.dll beside OptiScaler, or the proxy name when ReShade is the proxy.</summary>
    private static string ReShadeInstalledName(InstallManifest m) =>
        m.Mode == InstallMode.ReShadeOnly && m.Proxy is { } p ? p : ComponentStore.ReShadeFile;

    /// <summary>The version part of a "{version}-{sha12}" tag.</summary>
    private static string? RenoDxVersionOf(string? tag) => tag is null ? null : tag.LastIndexOf('-') is > 0 and var i ? tag[..i] : tag;

    /// <summary>What the game has, by the library's name for that build, else the version part of its recorded tag.</summary>
    private string? InstalledAddon(AddonKind kind, string? id, string? tag) =>
        _s.Store.AddonBuilds(kind).FirstOrDefault(b => b.Matches(id, tag)) is { } b
            ? kind == AddonKind.RenoDx && b.UserLabel is null ? ComponentStore.ReadableStamp(b.Name) : b.Name
            : RenoDxVersionOf(tag);

    private string? InstalledVersion(string file) =>
        SelectedTarget is null ? null : FileUtil.Format(FileUtil.ReadVersion(Path.Combine(SelectedTarget.Dir, file)));

    /// <param name="dlssOnly">
    /// Only the DLSS files: no injector is set up and whatever is installed stays. That run goes in OptiScaler mode with OptiScaler off,
    /// which leaves an installed ReShade + add-ons alone; ReShade-only mode with ReShade off would take them out.
    /// </param>
    public InstallOptions BuildOptions(bool dlssOnly, bool acConfirmed, string? confirmedConflict = null) => new()
    {
        Mode = dlssOnly ? InstallMode.OptiScaler : Mode,
        Opti = !dlssOnly && !IsReShadeOnly && On("opti"),
        ReShade = !dlssOnly && On("reshade"),
        Mfg = !dlssOnly && On("mfg"),
        DlssNr = !dlssOnly && On("dlssnr"),
        DlssNrId = EffectiveNrId,
        RenoDx = !dlssOnly && IsReShadeOnly && On("renodx"),
        RenoDxId = EffectiveRenoDxId,
        Lecram = !dlssOnly && IsReShadeOnly && On("lecram"),
        LecramId = EffectiveLecramId,
        Uplift = !dlssOnly && IsReShadeOnly && On("uplift"),
        UpliftTag = EffectiveUpliftTag,
        Dlss = dlssOnly || On("dlss"),
        AddMissingDlss = _s.Settings.AddMissingDlss && !dlssOnly && !IsReShadeOnly && On("opti"),
        DlssTag = EffectiveDlssTag,
        Streamline = On("streamline") && HasStreamline,
        ReShadeOverrides = GameConfig.EffectiveReShade(_s.Settings, Id),
        ReShadeBuildPick = ReShadeChoice?.Tag,
        ReShadeTemplate = dlssOnly ? [] : ReShadeIniTemplate.Load(),
        ReShadeVulkan = !dlssOnly && IsReShadeOnly && ReShadeTargetNow.VulkanLayer,
        CarryOverIni = IniMode != "fresh",
        OverwriteIni = IniMode == "apply",
        Proxy = IsReShadeOnly && ReShadeTargetNow.DllName is { } autoName ? autoName : Proxy,
        Overrides = GameConfig.EffectiveOpti(_s.Settings, Id),
        AntiCheatConfirmed = acConfirmed,
        ConfirmedConflict = confirmedConflict,
        OptiTag = EffectiveOptiTag,
        MfgStandaloneProxy = MfgProxyOverride,
    };

    /// <summary>Options that reproduce what is installed, for "Update all".</summary>
    public InstallOptions UpdateOptions(InstallManifest m) => new()
    {
        Mode = m.Mode,
        Opti = m.Opti,
        ReShade = m.ReShade,
        Mfg = m.Mfg,
        DlssNr = m.DlssNr,
        DlssNrId = EffectiveNrId,
        RenoDx = m.RenoDx,
        RenoDxId = EffectiveRenoDxId,
        Lecram = m.Lecram,
        LecramId = EffectiveLecramId,
        Uplift = m.Uplift,
        UpliftTag = EffectiveUpliftTag,
        Dlss = m.Dlss,
        AddMissingDlss = m.Opti && m.Files.Any(f => Path.GetFileName(f).Equals("nvngx_dlss.dll", StringComparison.OrdinalIgnoreCase)),
        DlssTag = EffectiveDlssTag,
        Streamline = m.Streamline && HasStreamline,
        ReShadeOverrides = GameConfig.EffectiveReShade(_s.Settings, Id),
        ReShadeBuildPick = ReShadeChoice?.Tag,
        ReShadeVulkan = m.ReShadeVulkan,
        CarryOverIni = IniMode != "fresh",
        OverwriteIni = IniMode == "apply",
        Proxy = m.Proxy ?? Proxy,
        Overrides = GameConfig.EffectiveOpti(_s.Settings, Id),
        AntiCheatConfirmed = m.AntiCheatConfirmed,
        ConfirmedConflict = m.ConfirmedConflict,
        OptiTag = EffectiveOptiTag,
        MfgStandaloneProxy = MfgProxyOverride,
    };

    private string IniMode => GameConfig.EffectiveIniMode(_s.Settings, Id);

    private bool On(string key) => Components.First(c => c.Key == key).Enabled;

    [SuppressMessage("Performance", "CA1822", Justification = "bound from XAML through the view model instance; WPF bindings cannot target static members")]
    public bool NeedsInjection(InstallOptions o) => o.Opti || o.ReShade || o.Mfg || o.DlssNr || o.RenoDx || o.Lecram || o.Uplift;
}
