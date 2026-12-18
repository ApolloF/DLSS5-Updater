using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DLSSUpdater.Scan;

namespace DLSSUpdater.Core;

public sealed partial class GameOverride
{
    public string? TargetDir { get; set; }
    public string? Proxy { get; set; }
    /// <summary>DLSS release tag pinned for this game; null follows the global choice.</summary>
    public string? DlssTag { get; set; }
    public string? DlssNrId { get; set; }
    /// <summary>ShortFuse add-on build (library id) pinned for this game; null follows the global choice.</summary>
    public string? RenoDxId { get; set; }
    /// <summary>Lecram add-on build (library id) pinned for this game; null follows the global choice.</summary>
    public string? LecramId { get; set; }
    /// <summary>ReShade build (library id or "channel:...") chosen for this game; null follows the default.</summary>
    public string? ReShadeId { get; set; }
    /// <summary>OptiScaler build (app tag) chosen for this game; null follows the default.</summary>
    public string? OptiTag { get; set; }
    /// <summary>GITC Uplift build (release tag) chosen for this game; null follows the default.</summary>
    public string? UpliftTag { get; set; }
    /// <summary>The file name MFG Unlock's standalone goes in as (<see cref="MfgRoute.ProxyNames"/>); null = the first free one.</summary>
    public string? MfgStandaloneProxy { get; set; }
    /// <summary>Config preset used for this game; null uses the current settings.</summary>
    public string? Preset { get; set; }
    /// <summary>OptiScaler or ReShade-only for this game; null follows the default.</summary>
    public InstallMode? Mode { get; set; }
    /// <summary>OptiScaler.ini changes for this game on top of its base (preset or current settings); null/empty inherits everything.</summary>
    public List<IniOverride>? Opti { get; set; }
    /// <summary>Same for ReShade.ini.</summary>
    public List<IniOverride>? ReShade { get; set; }
    /// <summary>keep | apply | fresh for this game; null follows the global choice.</summary>
    public string? IniMode { get; set; }
    /// <summary>Presets that only this game can use.</summary>
    public List<ConfigPreset>? Presets { get; set; }
    /// <summary>Detection values the user set by hand (graphics API, bitness, engine, main exe, mod folder); null = all automatic.</summary>
    public TechOverride? Tech { get; set; }
    /// <summary>ini values typed by the user for the RenoDX HDR mod ([renodx] in ReShade.ini, Engine.ini); they win over the keys the app writes.</summary>
    public List<HdrIniEdit>? HdrIni { get; set; }
    /// <summary>Fields this version doesn't know (written by a newer one); kept so saving doesn't drop them.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Unknown { get; set; }
}

/// <summary>A named snapshot of the OptiScaler.ini and ReShade.ini settings (incl. keybinds and options).</summary>
public sealed class ConfigPreset
{
    public string Name { get; set; } = "";
    public List<IniOverride> Opti { get; set; } = [];
    public List<IniOverride> ReShade { get; set; } = [];
    /// <summary>Shipped with the app (the Default preset): can be loaded and assigned, not saved over or deleted.</summary>
    [JsonIgnore] public bool BuiltIn { get; init; }
}

public sealed partial class AppSettings
{
    public static readonly string[] ProxyNames =
        ["dxgi.dll", "winmm.dll", "version.dll", "dbghelp.dll", "d3d12.dll", "wininet.dll", "winhttp.dll"];

    public List<string> ManualGames { get; set; } = [];
    public List<string> LibraryRoots { get; set; } = [];
    public List<string> HiddenGames { get; set; } = [];
    public Dictionary<string, GameOverride> Games { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Names ReShade loads under when it is the proxy itself (ReShade-only mode).</summary>
    public static readonly string[] ReShadeProxyNames =
        ["dxgi.dll", "d3d12.dll", "d3d11.dll", "d3d9.dll", "d3d8.dll", "dinput8.dll", "opengl32.dll"];

    /// <summary>A proxy name DLSS5 Updater would ever install under (OptiScaler or ReShade-only).</summary>
    public static bool IsKnownProxy(string? name) =>
        name is not null && (ProxyNames.Contains(name, StringComparer.OrdinalIgnoreCase) || ReShadeProxyNames.Contains(name, StringComparer.OrdinalIgnoreCase));

    /// <summary>UI language: "" follows the Windows display language, otherwise a code from <see cref="Loc.Languages"/>.</summary>
    public string Language { get; set; } = Loc.Auto;
    public string DefaultProxy { get; set; } = "dxgi.dll";
    /// <summary>What a new install puts in: OptiScaler (the main purpose) or ReShade with add-ons only.</summary>
    public InstallMode DefaultMode { get; set; } = InstallMode.OptiScaler;
    public bool IncludePrereleases { get; set; } = true;
    public bool InstallReShade { get; set; } = true;
    /// <summary>Download the ReShade add-on build from reshade.me when no ReShade64.dll was imported.</summary>
    public bool AutoDownloadReShade { get; set; } = true;
    /// <summary>Download nvngx_dlssnr.dll from the catalog mirror and keep it in the NR library.</summary>
    public bool AutoDownloadDlssNr { get; set; } = true;
    /// <summary>SHA-256 of the catalog's newest nvngx_dlssnr.dll once fetched, so a cleanup of it doesn't download it again at every check.</summary>
    public string? CatalogDlssNrFetched { get; set; }
    /// <summary>The same for the catalog's newest Lecram build.</summary>
    public string? CatalogLecramFetched { get; set; }
    /// <summary>Check Lecram's public MediaFire channel for new v11 builds and add them to the library.</summary>
    public bool AutoDownloadLecram { get; set; } = true;
    public string LecramFolderKey { get; set; } = MediaFireClient.DefaultFolder;
    public string LecramLastResult { get; set; } = "Not checked yet.";
    public string? LecramLastVersion { get; set; }
    public string? LecramLastAssetHash { get; set; }
    public string? LecramLastBuildId { get; set; }
    /// <summary>Look for a newer DLSS5 Updater on GitHub at start (at most every <see cref="AppUpdate.CheckInterval"/>).</summary>
    public bool CheckAppUpdates { get; set; } = true;
    /// <summary>Download a newer DLSS5 Updater in the background and install it when the app closes or next starts.</summary>
    public bool AutoInstallAppUpdates { get; set; }
    public DateTime? AppUpdateLastCheck { get; set; }
    public string AppUpdateLastResult { get; set; } = "Not checked yet.";
    /// <summary>Version and SHA-256 of a verified update waiting to be installed (automatic mode).</summary>
    public string? AppUpdateStaged { get; set; }
    public string? AppUpdateStagedSha256 { get; set; }
    /// <summary>Version an automatic install was started for; if the app is still older on the next start, it isn't retried automatically.</summary>
    public string? AppUpdateTried { get; set; }
    public bool InstallMfgUnlock { get; set; } = true;
    public bool InstallDlssNr { get; set; } = true;
    public bool InstallRenoDx { get; set; }
    public bool InstallUplift { get; set; }
    public bool InstallLecram { get; set; }
    /// <summary>
    /// The OptiScaler source repo versions before F5 became the only build saved (F5, or OptiScaler-NR's ShyVortex or wilsjo2 repo).
    /// Read once for <see cref="MigrateToF5"/>, never written.
    /// </summary>
    [JsonPropertyName("OptiSource")]
    public string? LegacyOptiSource
    {
        get => null;
        set => _legacyOptiSource = value;
    }

    private string? _legacyOptiSource;
    public string? PreviousDlssNrId { get; set; }
    public bool AddMissingDlss { get; set; } = true;
    /// <summary>Legacy (1.0/1.1); false maps to IniMode "fresh".</summary>
    public bool CarryOverGameIni { get; set; } = true;
    /// <summary>keep | apply | fresh — how existing game configs are treated.</summary>
    public string IniMode { get; set; } = "keep";
    /// <summary>GitHub token; settings.json holds it only encrypted for this Windows user (DPAPI).</summary>
    [JsonIgnore]
    public string? GitHubToken
    {
        get => Unprotect(GitHubTokenProtected);
        set => GitHubTokenProtected = Protect(value);
    }
    public string? GitHubTokenProtected { get; set; }

    /// <summary>The plain-text token 1.5.1 and earlier saved: read once, then saved encrypted, never written.</summary>
    [JsonPropertyName("GitHubToken")]
    public string? LegacyGitHubToken
    {
        get => null;
        set
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            GitHubToken = value;
            _legacyTokenRead = true;
        }
    }

    private bool _legacyTokenRead;
    public List<IniOverride> IniOverrides { get; set; } = ConfigProfile.Defaults();
    public List<IniOverride> ReShadeOverrides { get; set; } = ConfigProfile.ReShadeDefaults();
    public bool InstallStreamline { get; set; }
    public List<ConfigPreset> Presets { get; set; } = [];
    /// <summary>Component -> newest release tag whose notes the user has seen (or that was current when first checked).</summary>
    public Dictionary<string, string> SeenReleases { get; set; } = [];
    /// <summary>Component -> newest release tag already announced in the log.</summary>
    public Dictionary<string, string> AnnouncedReleases { get; set; } = [];
    /// <summary>Fields this version doesn't know (written by a newer one); kept so saving doesn't drop them.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Unknown { get; set; }

    /// <summary>Built-in presets first, then the user's.</summary>
    [JsonIgnore]
    public IEnumerable<ConfigPreset> AllPresets => [ConfigProfile.DefaultPreset(), .. Presets];

    /// <summary>The game's chosen preset; its own game-only presets are looked at before the global and built-in ones.</summary>
    public ConfigPreset? PresetFor(string gameId) =>
        Games.GetValueOrDefault(gameId) is { Preset: { } name } g
            ? g.Presets?.FirstOrDefault(p => p.Name == name) ?? AllPresets.FirstOrDefault(p => p.Name == name)
            : null;
    /// <summary>DLSS release tag to install; null = latest.</summary>
    public string? DlssTag { get; set; }
    public string? DlssNrId { get; set; }
    /// <summary>Newest NR library build already offered as the default (see <see cref="ComponentStore.AdoptNewerDlssNr"/>).</summary>
    public string? NewestDlssNrSeen { get; set; }
    /// <summary>Default ShortFuse add-on build (library id); games without their own choice install it.</summary>
    public string? RenoDxId { get; set; }
    /// <summary>Default Lecram add-on build (library id); null follows the newest build in the library.</summary>
    public string? LecramId { get; set; }
    /// <summary>Set once <see cref="LecramId"/> was reset to "Newest": older settings pinned the build automatically, which can't be told from a user's pick.</summary>
    public bool LecramNewestMigrated { get; set; }
    public List<AddonPairTest> AddonPairTests { get; set; } = [];
    /// <summary>Default ReShade build: a library id, or "channel:nightly" (see <see cref="ReShadePick"/>); null follows the newest Stable add-on build.</summary>
    public string? ReShadeId { get; set; }
    /// <summary>Default OptiScaler build (app tag); null follows the newest F5 release.</summary>
    public string? OptiTag { get; set; }
    /// <summary>Default GITC Uplift build (release tag); null follows the newest release.</summary>
    public string? UpliftTag { get; set; }
    /// <summary>Library name (<see cref="LibraryKind"/>) -> how many of its newest builds the cleanup keeps; missing = 2.</summary>
    public Dictionary<string, int> KeepBuilds { get; set; } = [];
    /// <summary>Delete old builds after each download or import (off by default).</summary>
    public bool AutoCleanBuilds { get; set; }

    public int KeepBuildsFor(LibraryKind kind) =>
        Math.Clamp(KeepBuilds.GetValueOrDefault(kind.ToString(), BuildCleanup.DefaultKeep), 1, BuildCleanup.MaxKeep);
    /// <summary>First-run setup: false on a fresh install until it is finished or skipped. Missing (settings from 1.x) counts as done.</summary>
    public bool? OnboardingDone { get; set; }
    /// <summary>The component strip shows its release chips; off, it is one summary line.</summary>
    public bool StripExpanded { get; set; }
    /// <summary>Where the main window was when it closed: its normal (not maximized) rect from the Win32 window placement, in physical pixels.</summary>
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }

    public string? AddonId(AddonKind kind) => kind switch
    {
        AddonKind.RenoDx => RenoDxId,
        _ => LecramId,
    };

    public void SetAddonId(AddonKind kind, string? id)
    {
        if (kind == AddonKind.RenoDx) RenoDxId = id;
        else LecramId = id;
    }

    public void SelectDlssNr(string id)
    {
        if (DlssNrId == id) return;
        PreviousDlssNrId = DlssNrId;
        DlssNrId = id;
    }

    public GameOverride For(string gameId)
    {
        if (!Games.TryGetValue(gameId, out var o)) Games[gameId] = o = new GameOverride();
        return o;
    }

    public static AppSettings Load()
    {
        // A fresh install: the first-run setup is due.
        if (!File.Exists(AppPaths.SettingsFile)) return new AppSettings { OnboardingDone = false, LecramNewestMigrated = true };
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
            {
                var s = JsonSerializer.Deserialize(File.ReadAllText(AppPaths.SettingsFile), JsonCtx.Default.AppSettings);
                if (s is not null)
                {
                    s.Repair();
                    if (!s.CarryOverGameIni && s.IniMode == "keep") s.IniMode = "fresh";
                    s.CarryOverGameIni = true;
                    var f5Migrated = s.MigrateToF5();
                    var presetsMigrated = s.MigratePresets();
                    var renoDxMigrated = RenoDxIni.Migrate(s);
                    var lecramMigrated = s.MigrateLecramNewest();
                    if (s._legacyTokenRead || f5Migrated || presetsMigrated || renoDxMigrated || lecramMigrated) s.Save();
                    return s;
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Error("settings.json unreadable, using defaults", ex);
            KeepUnreadable();
        }
        return new AppSettings { LecramNewestMigrated = true };
    }

    /// <summary>
    /// The built-in preset is now "Default": games that used the retired Recommended preset fall back to the current
    /// settings, and a user preset called "Default" is renamed so it doesn't clash. Returns true when the settings changed.
    /// </summary>
    internal bool MigratePresets()
    {
        var changed = Presets.RemoveAll(p => IsName(p.Name, ConfigProfile.RetiredRecommendedName)) > 0;
        foreach (var g in Games.Values)
        {
            if (g.Presets is not null) changed |= g.Presets.RemoveAll(p => IsName(p.Name, ConfigProfile.RetiredRecommendedName)) > 0;
            if (IsName(g.Preset, ConfigProfile.RetiredRecommendedName))
            {
                g.Preset = null;
                changed = true;
            }
        }
        changed |= RenameClashing(Presets.Where(p => IsName(p.Name, ConfigProfile.DefaultName)).ToList(), Presets, null);
        foreach (var g in Games.Values)
            if (g.Presets is not null)
                changed |= RenameClashing(g.Presets.Where(p => IsName(p.Name, ConfigProfile.DefaultName)).ToList(), g.Presets, g);
        return changed;

        static bool IsName(string? a, string b) => a is not null && a.Equals(b, StringComparison.OrdinalIgnoreCase);

        // Presets named "Default" get a free "Default (mine)" name; games pointing at one follow the rename.
        bool RenameClashing(List<ConfigPreset> clashing, List<ConfigPreset> list, GameOverride? owner)
        {
            foreach (var p in clashing)
            {
                var old = p.Name;
                var name = "Default (mine)";
                for (var i = 2; list.Any(x => IsName(x.Name, name)); i++) name = $"Default (mine {i})";
                p.Name = name;
                IEnumerable<GameOverride> users = owner is null ? Games.Values.Where(x => x.Presets?.Any(q => q.Name == old) != true) : new[] { owner };
                foreach (var g in users)
                    if (g.Preset == old) g.Preset = name;
            }
            return clashing.Count > 0;
        }
    }

    /// <summary>
    /// OptiScaler F5 is the only OptiScaler build, and Deep Fried Chicken and DLSS5-Feeder left the app: a saved OptiScaler-NR
    /// source and NR builds picked as the default or per game go (null follows the newest F5), as do the Feeder build picks and
    /// the DFC settings in the ReShade overrides. Games keep what they have installed until their next update. Logged once;
    /// returns true when the settings changed.
    /// </summary>
    internal bool MigrateToF5()
    {
        var nr = _legacyOptiSource is { } repo && !repo.Equals(OptiSources.F5.Repo, StringComparison.OrdinalIgnoreCase);
        _legacyOptiSource = null;
        var picks = 0;
        if (OptiTag is not null && !OptiSources.IsInstallable(OptiTag))
        {
            OptiTag = null;
            picks++;
        }
        foreach (var g in Games.Values.Where(g => g.OptiTag is not null && !OptiSources.IsInstallable(g.OptiTag)))
        {
            g.OptiTag = null;
            picks++;
        }
        if (nr || picks > 0)
            Log.Info($"OptiScaler-NR is no longer offered: settings moved to OptiScaler F5{(picks > 0 ? $" ({picks} OptiScaler-NR build pick(s) now follow the newest F5)" : "")}. Games that have OptiScaler-NR get F5 at their next update.");

        var dropped = DropFeeder(Components);
        if (Components is { Count: 0 }) Components = null;
        foreach (var g in Games.Values)
        {
            dropped += DropFeeder(g.Components);
            if (g.Components is { Count: 0 }) g.Components = null;
            if (g.ReShade is not null) dropped += g.ReShade.RemoveAll(IsDfcOverride);
            foreach (var p in g.Presets ?? []) dropped += p.ReShade.RemoveAll(IsDfcOverride);
        }
        dropped += ReShadeOverrides.RemoveAll(IsDfcOverride);
        foreach (var p in Presets) dropped += p.ReShade.RemoveAll(IsDfcOverride);
        return nr || picks > 0 || dropped > 0;

        static bool IsDfcOverride(IniOverride o) => o.Section.Trim().Equals(DfcSection, StringComparison.OrdinalIgnoreCase);

        static int DropFeeder(Dictionary<string, ComponentPick>? map) =>
            map?.Keys.Where(k => k.Equals(ComponentRegistry.Feeder, StringComparison.OrdinalIgnoreCase)).ToList().Count(map.Remove) ?? 0;
    }

    /// <summary>The pseudo-section older versions kept Deep Fried Chicken's options under in the ReShade overrides.</summary>
    internal const string DfcSection = "DFC";

    /// <summary>One time: the Lecram default goes back to "Newest". Returns true when the settings changed.</summary>
    internal bool MigrateLecramNewest()
    {
        if (LecramNewestMigrated) return false;
        LecramNewestMigrated = true;
        LecramId = null;
        return true;
    }

    internal static string BadSettingsFile => AppPaths.SettingsFile + ".bad";

    /// <summary>Fields older versions of this app wrote and that nothing reads anymore; dropped instead of kept as unknown.</summary>
    private static readonly string[] RetiredKeys = ["AddonCombos", "TestedComboSeeded", "DfcId"];

    /// <summary>The same for a game's entry: Deep Fried Chicken's build pick and its frame-generation switch.</summary>
    private static readonly string[] RetiredGameKeys = ["DfcId", "DfcFrameGen"];

    /// <summary>The next save overwrites settings.json with defaults; one copy of the unreadable file survives for repair.</summary>
    private static void KeepUnreadable()
    {
        try
        {
            File.Copy(AppPaths.SettingsFile, BadSettingsFile, true);
            Log.Info($"Kept a copy of the unreadable settings as {BadSettingsFile}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Could not keep a copy of the unreadable settings.json", ex);
        }
    }

    /// <summary>
    /// A hand-edited or damaged settings.json may hold null for any collection or text; the app expects them set.
    /// Nulls become the defaults, null items are dropped, and game ids match case-insensitively.
    /// </summary>
    private void Repair()
    {
        var defaults = new AppSettings();
        if (Unknown is not null)
        {
            foreach (var key in Unknown.Keys.Where(k => RetiredKeys.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList()) Unknown.Remove(key);
            if (Unknown.Count == 0) Unknown = null;
        }
        ManualGames = Strings(ManualGames);
        LibraryRoots = Strings(LibraryRoots);
        HiddenGames = Strings(HiddenGames);
        var games = new Dictionary<string, GameOverride>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, game) in Games ?? [])
        {
            // Keys differing only in case (hand-edited, or folders renamed by case) point at the same game: first wins.
            if (game is not null && !games.TryAdd(id, game)) Log.Info($"settings.json: duplicate game entry {id} ignored");
        }
        Games = games;
        foreach (var g in Games.Values)
        {
            if (g.Unknown is not null)
            {
                foreach (var key in g.Unknown.Keys.Where(k => RetiredGameKeys.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList()) g.Unknown.Remove(key);
                if (g.Unknown.Count == 0) g.Unknown = null;
            }
            if (g.Opti is not null) g.Opti = Overrides(g.Opti);
            if (g.ReShade is not null) g.ReShade = Overrides(g.ReShade);
            if (g.Presets is not null) g.Presets = PresetList(g.Presets);
        }
        IniOverrides = IniOverrides is null ? defaults.IniOverrides : Overrides(IniOverrides);
        ReShadeOverrides = ReShadeOverrides is null ? defaults.ReShadeOverrides : Overrides(ReShadeOverrides);
        Presets = PresetList(Presets);
        SeenReleases ??= [];
        KeepBuilds ??= [];
        AnnouncedReleases ??= [];
        AddonPairTests = (AddonPairTests ?? []).Where(t => t is not null).ToList();
        DefaultProxy ??= defaults.DefaultProxy;
        IniMode ??= defaults.IniMode;
        LecramFolderKey ??= defaults.LecramFolderKey;
        LecramLastResult ??= defaults.LecramLastResult;
        AppUpdateLastResult ??= defaults.AppUpdateLastResult;

        static List<string> Strings(List<string>? list) => (list ?? []).Where(s => s is not null).ToList();

        static List<IniOverride> Overrides(List<IniOverride> list) =>
            list.Where(o => o is not null).Select(o =>
            {
                o.Section ??= "";
                o.Key ??= "";
                o.Value ??= "";
                return o;
            }).ToList();

        static List<ConfigPreset> PresetList(List<ConfigPreset>? list) =>
            (list ?? []).Where(p => p is not null).Select(p =>
            {
                p.Name ??= "";
                p.Opti = Overrides(p.Opti ?? []);
                p.ReShade = Overrides(p.ReShade ?? []);
                return p;
            }).ToList();
    }

    public void Save()
    {
        try { FileUtil.AtomicWriteText(AppPaths.SettingsFile, JsonSerializer.Serialize(this, JsonCtx.Default.AppSettings)); }
        catch (IOException ex) { Log.Error("Could not save settings", ex); }
    }

    private static string? Protect(string? secret) =>
        string.IsNullOrEmpty(secret)
            ? null
            : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), null, DataProtectionScope.CurrentUser));

    private static string? Unprotect(string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return null;
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored), null, DataProtectionScope.CurrentUser)); }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            // Encrypted by another Windows user or PC: the token has to be entered again.
            Log.Error("Saved GitHub token can't be decrypted on this account", ex);
            return null;
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNameCaseInsensitive = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(InstallManifest))]
[JsonSerializable(typeof(List<GameInfo>))]
[JsonSerializable(typeof(ApiCacheEntry))]
[JsonSerializable(typeof(MediaFireCacheEntry))]
[JsonSerializable(typeof(List<GhRelease>))]
[JsonSerializable(typeof(GhRelease))]
[JsonSerializable(typeof(CachedComponent))]
[JsonSerializable(typeof(NrVersion))]
[JsonSerializable(typeof(AddonBuild))]
[JsonSerializable(typeof(HdrBuild))]
[JsonSerializable(typeof(LumaBuild))]
[JsonSerializable(typeof(TechOverride))]
[JsonSerializable(typeof(LimiterBuild))]
[JsonSerializable(typeof(ReShadeBuild))]
[JsonSerializable(typeof(AddonPairTest))]
[JsonSerializable(typeof(Dictionary<string, InstallRefs>))]
[JsonSerializable(typeof(Dictionary<string, PeScanResult>))]
[JsonSerializable(typeof(CatalogDocument))]
internal partial class JsonCtx : JsonSerializerContext;
