using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using SharpCompress.Archives;

namespace DLSSUpdater.Core;

public enum Component { OptiScaler, MfgUnlock, Dlss, Streamline, ReShade, Uplift }

public sealed class ReleaseInfo
{
    public required string Tag { get; init; }
    public bool Prerelease { get; init; }
    public DateTime? Published { get; init; }
    public bool FromCache { get; init; }
    /// <summary>Resolved from the API cache because GitHub failed: downloadable, but maybe not the latest.</summary>
    public bool Stale { get; init; }
    /// <summary>Release notes as published (markdown); null when offline or the source has none.</summary>
    public string? Notes { get; init; }
    public List<(string Name, string Url, string? Sha256)> Files { get; init; } = [];

    public Version? Version => FileUtil.ParseTag(Tag);
}

/// <summary>Written to a cache folder once its download is complete and verified.</summary>
public sealed class CachedComponent
{
    public string Tag { get; set; } = "";
    public bool Prerelease { get; set; }
    public DateTime? Published { get; set; }
    public DateTime Fetched { get; set; }
    /// <summary>The user brought this build in (DXVK imports): kept byte for byte and never removed by the automatic cleanup.</summary>
    public bool Imported { get; set; }
    /// <summary>The version of an imported build, as read from its files.</summary>
    public string? Label { get; set; }
    /// <summary>The channel a build belongs to, for libraries that have several (DXVK: stable, development, lilium).</summary>
    public string? Channel { get; set; }
}

/// <summary>Resolves the latest releases, downloads them once per tag and holds the user-supplied files.</summary>
public sealed partial class ComponentStore
{
    public const string UpliftRepo = "ghostinthecamera/GITC-Uplift";
    public const string MfgRepo = "mavismmg/MFGAdaUnlock-RenoDx";
    public const string DlssRepo = "NVIDIA/DLSS";
    public const string StreamlineRepo = "NVIDIA-RTX/Streamline";
    public const string ReShadeRepo = "crosire/reshade";
    public const string ReShadeSite = "https://reshade.me";

    public const string DlssNrFile = "nvngx_dlssnr.dll";
    public const string ReShadeFile = "ReShade64.dll";
    public const string MfgFile = "renodx-mfgunlock.addon64";
    /// <summary>MFG Unlock 1.12.2+: ReShade's core with the add-on inside, one dll placed under a proxy name in games without ReShade (<see cref="MfgRoute"/>).</summary>
    public const string MfgStandaloneFile = "mfgunlock-standalone.dll";
    /// <summary>ShortFuse's DLSS add-on with neural rendering; downloaded from the catalog, import works too.</summary>
    public const string RenoDxFile = "renodx-dlss.addon64";
    /// <summary>Other ShortFuse-family add-ons that also inject NR or replaced the add-on earlier; never installed by this app.</summary>
    public static readonly string[] LegacyRenoDxFiles = ["renodx-dlssfix.addon64"];
    /// <summary>Lecram's DLSS5 add-on: v10 and older, and v11 and newer (never both in one game).</summary>
    public const string Lecram10File = "renodx-dlss5.addon64";
    public const string Lecram11File = "dlss5-nr.addon64";
    public static readonly string[] LecramFiles = [Lecram10File, Lecram11File];
    /// <summary>
    /// From v12.9: the 32-bit add-on and NR's 64-bit host folder (its exe, its own ReShade64.dll and dlss5-nr.addon64), which run NR for
    /// Direct3D 9, Direct3D 10, OpenGL and 32-bit games and 64-bit Direct3D 11 games with in-game MSAA (INSTALL.txt).
    /// </summary>
    public const string Lecram32File = "dlss5-nr.addon32";
    public const string LecramHostDir = "dlss5-nr-host";
    public const string LecramHostExe = "nr-host64.exe";
    /// <summary>The host set beside the game's ReShade, as paths relative to that folder (the same layout in a library build's folder).</summary>
    public static readonly string[] LecramHostFiles =
        [Lecram32File, LecramHostDir + @"\" + LecramHostExe, LecramHostDir + @"\" + ReShadeFile, LecramHostDir + @"\" + Lecram11File];
    public const string UpliftFile = "gitc-uplift.addon64";
    public const string UpliftHelper = "gitc-uplift-helper64.exe";
    public const string UpliftNrDir = "GITC-Uplift";
    public static readonly string[] UpliftFiles =
        [UpliftFile, UpliftHelper, Path.Combine(ShaderDir, "Uplift.fx"), Path.Combine(ShaderDir, "UpliftMask.fx")];
    internal static readonly string[] LegacyUpliftFiles = ["uplift.addon64", "uplift.addon32", "uplift-helper64.exe", "gitc-uplift.addon32"];

    /// <summary>ReShade's standard effect folder, relative to its dll; add-ons ship their .fx files there.</summary>
    public const string ShaderDir = @"reshade-shaders\Shaders";

    // Deep Fried Chicken (removed from the app): installs of older versions still list these, so uninstall and the next update
    // take them out, and other NR add-ons move a copy that isn't ours aside.
    public const string DfcFile = "deep-fried-chicken.addon64";
    public const string DfcConfigFile = "deep-fried-chicken.cfg";
    private const string DfcNeuralDir = "deep-fried-chicken-neural";
    private const string DfcShaderPrefix = "DFC_";
    /// <summary>The single files of DFC's 64-bit set that went beside the game exe.</summary>
    public static readonly string[] DfcPackageFiles = [DfcFile, "deep-fried-chicken-nvngx.dll", "deep-fried-chicken-present-support.dll"];
    /// <summary>What a DFC install of an older version owned, as <see cref="ComponentDefinition.OwnedFiles"/> patterns.</summary>
    public static readonly string[] DfcOwnedFiles = [.. DfcPackageFiles, DfcConfigFile, DfcNeuralDir + @"\*", Path.Combine(ShaderDir, DfcShaderPrefix + "*")];
    /// <summary>Files of DFC's own installer for its feeder route and of DLSS5-Feeder; this app never placed them, but they are NR injectors.</summary>
    public static readonly string[] DfcForeignFiles =
    [
        "dfc-native-d3d11.addon64", "dfc-native-d3d11.cfg",
        "dfc-universal-feed.addon32", "dfc-universal-feed.addon64", "dfc-universal-feed.cfg",
        "dlss5-feed.addon", "dlss5-feed.addon32", "dlss5-feed.addon64",
    ];
    /// <summary>Other NR injectors a RenoDX install moves out of the way.</summary>
    public static readonly string[] ForeignNrAddons = ["renodx-dlssfix.addon64", .. LecramFiles, .. DfcPackageFiles, .. DfcForeignFiles, .. UpliftFiles, .. LegacyUpliftFiles];

    /// <summary>
    /// Whether <paramref name="relative"/> (a path relative to the game folder) is a file of DFC's 64-bit set: the add-on, the bridge,
    /// the present-support dll, anything in the neural folder and DFC's own ReShade effects. Records without
    /// <see cref="InstallManifest.DfcFiles"/> rely on it.
    /// </summary>
    public static bool IsDfcPackagePath(string relative)
    {
        var rel = relative.Replace('/', '\\').TrimStart('\\');
        if (rel.StartsWith(DfcNeuralDir + "\\", StringComparison.OrdinalIgnoreCase)) return true;
        var dir = Path.GetDirectoryName(rel) ?? "";
        var name = Path.GetFileName(rel);
        if (dir.Length == 0) return DfcPackageFiles.Contains(name, StringComparer.OrdinalIgnoreCase);
        return dir.Equals(ShaderDir, StringComparison.OrdinalIgnoreCase) && name.StartsWith(DfcShaderPrefix, StringComparison.OrdinalIgnoreCase);
    }

    public static readonly string[] DlssFiles = ["nvngx_dlss.dll", "nvngx_dlssd.dll", "nvngx_dlssg.dll"];

    /// <summary>SHA-256 values published in the fork's INSTALL-DLSSNR.md.</summary>
    public static readonly Dictionary<string, string> KnownDlssNr = new(StringComparer.OrdinalIgnoreCase)
    {
        ["e16bcf15e16e13f527491cdf7845b2fe6521a738d8f7c9c721866a8496e1fc8e"] = Loc.T("NVIDIA_original_RTX_50"),
        ["e67dee209320cdafe0e93e45675d7aa34323a53acc57a72b2e40a181581c989a"] = Loc.T("ShortFuse_compat_RTX_20_50"),
        ["2bc19bc09a7b89dd44f73e2ac0108fcc586e2154bdd0830f242f4f040e28789f"] = Loc.T("NVIDIA_original_RTX_50"),
        ["cdfa6c1ec784867182164c7836f324f087b5c9f374d0c9fe46f54999feabf3ed"] = Loc.T("ShortFuse_compat_RTX_20_50_CUDA"),
    };

    private static string CompatHint => Loc.T("Heavier_on_RTX_20_30_start");
    private static string OriginalHint => Loc.T("RTX_50_only");

    /// <summary>Plain advice per known build, shown under the NR version picker.</summary>
    public static readonly Dictionary<string, string> KnownDlssNrHints = new(StringComparer.OrdinalIgnoreCase)
    {
        ["e16bcf15e16e13f527491cdf7845b2fe6521a738d8f7c9c721866a8496e1fc8e"] = OriginalHint,
        ["e67dee209320cdafe0e93e45675d7aa34323a53acc57a72b2e40a181581c989a"] = CompatHint,
        ["2bc19bc09a7b89dd44f73e2ac0108fcc586e2154bdd0830f242f4f040e28789f"] = OriginalHint,
        ["cdfa6c1ec784867182164c7836f324f087b5c9f374d0c9fe46f54999feabf3ed"] = CompatHint,
    };

    private readonly GitHubClient _gh;
    private readonly Func<bool> _includePrereleases;
    private readonly Dictionary<Component, SemaphoreSlim> _locks = new()
    {
        [Component.OptiScaler] = new(1, 1),
        [Component.MfgUnlock] = new(1, 1),
        [Component.Uplift] = new(1, 1),
        [Component.Dlss] = new(1, 1),
        [Component.Streamline] = new(1, 1),
        [Component.ReShade] = new(1, 1),
    };

    public ComponentStore(GitHubClient gh, Func<bool> includePrereleases)
    {
        _gh = gh;
        _includePrereleases = includePrereleases;
    }

    /// <summary>The newest OptiScaler F5 release (what "Newest" installs).</summary>
    public ReleaseInfo? Opti { get; internal set; }
    /// <summary>The newest mainline OptiScaler release: offered next to F5 in the build pickers, never installed unless picked.</summary>
    public ReleaseInfo? OptiMain { get; internal set; }
    public ReleaseInfo? Uplift { get; internal set; }
    public ReleaseInfo? Mfg { get; internal set; }
    public ReleaseInfo? Dlss { get; internal set; }
    public ReleaseInfo? Streamline { get; internal set; }
    /// <summary>Latest ReShade with full add-on support from reshade.me.</summary>
    public ReleaseInfo? ReShade { get; internal set; }
    /// <summary>Download ReShade automatically when none was imported.</summary>
    public Func<bool> AutoReShade { get; set; } = () => true;
    /// <summary>Every DLSS SDK release, newest first, for pinning an older version.</summary>
    public IReadOnlyList<ReleaseInfo> DlssReleases { get; internal set; } = [];

    public ReleaseInfo? Get(Component c) => c switch
    {
        Component.OptiScaler => Opti,
        Component.MfgUnlock => Mfg,
        Component.Uplift => Uplift,
        Component.Streamline => Streamline,
        Component.ReShade => ReShade,
        _ => Dlss,
    };

    public Func<string?> SelectedDlssNr { get; set; } = () => null;
    public string DlssNrPath => DlssNrFor(SelectedDlssNr());
    /// <summary>Where 2.x kept a ReShade64.dll the user imported; <see cref="MigrateReShade"/> moves it into the ReShade library.</summary>
    public static string ReShadePath => Path.Combine(AppPaths.Components, ReShadeFile);
    /// <summary>The user has imported a ReShade build (or still has the old single file).</summary>
    public bool ReShadeImported => File.Exists(ReShadePath) || ReShadeBuilds.Any(b => b.Channel == ReShadeChannel.Custom);

    /// <summary>The ReShade64.dll installs use right now: the default build's (null when the library has none).</summary>
    public string? CurrentReShadePath
    {
        get
        {
            if (File.Exists(ReShadePath)) return ReShadePath;
            return DefaultReShadeBuild() is { Has64: true } build ? ReShadeFilePath(build, 64) : null;
        }
    }

    // ---------- resolve ----------

    public async Task RefreshAsync(CancellationToken ct)
    {
        await Task.WhenAll(
            Resolve(Component.OptiScaler, c => ResolveOptiAsync(OptiSources.F5, c), v => Opti = v, ct),
            ResolveMainlineAsync(ct),
            Resolve(Component.Uplift, ResolveUpliftAsync, v => Uplift = v, ct),
            Resolve(Component.MfgUnlock, ResolveMfgAsync, v => Mfg = v, ct),
            Resolve(Component.Dlss, ResolveDlssAsync, v => Dlss = v, ct),
            Resolve(Component.Streamline, ResolveStreamlineAsync, v => Streamline = v, ct),
            Resolve(Component.ReShade, ResolveReShadeAsync, v => ReShade = v, ct));
        if (DlssReleases.Count == 0 && Dlss is not null) DlssReleases = [Dlss];
    }

    private static async Task Resolve(Component c, Func<CancellationToken, Task<ReleaseInfo?>> resolve, Action<ReleaseInfo?> set, CancellationToken ct)
    {
        try
        {
            set(await resolve(ct) ?? Offline(c));
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException or JsonException or IOException)
        {
            var cached = Offline(c);
            Log.Info($"{c}: GitHub unreachable ({ex.Message}){(cached is null ? "" : $", using cached {cached.Tag}")}");
            set(cached);
        }
    }

    /// <summary>The newest downloaded release, with its notes from the API cache when GitHub had them.</summary>
    private static ReleaseInfo? Offline(Component c)
    {
        // OptiScaler-NR builds older versions downloaded stay on disk, but are never the newest.
        Func<ReleaseInfo, bool>? f5Only = c == Component.OptiScaler ? r => OptiSources.IsF5Tag(r.Tag) : null;
        if (NewestCached(c, f5Only) is not { } cached) return null;
        var repo = c switch
        {
            Component.OptiScaler => OptiSources.F5.Repo,
            Component.MfgUnlock => MfgRepo,
            Component.Uplift => UpliftRepo,
            Component.Dlss => DlssRepo,
            Component.Streamline => StreamlineRepo,
            _ => null,
        };
        var notes = repo is null ? null
            : GitHubClient.CachedReleases(repo).FirstOrDefault(r => string.Equals(r.TagName, c == Component.OptiScaler ? OptiSources.RawTag(cached.Tag) : cached.Tag, StringComparison.OrdinalIgnoreCase))?.Body;
        return notes is null ? cached : new ReleaseInfo
        {
            Tag = cached.Tag,
            Prerelease = cached.Prerelease,
            Published = cached.Published,
            FromCache = true,
            Notes = notes,
        };
    }

    private bool Accept(GhRelease r) => !r.Draft && (!r.Prerelease || _includePrereleases());

    /// <summary>The mainline release is a nice-to-have: an unreachable GitHub keeps the newest cached one, and nothing here ever throws at the user.</summary>
    private async Task ResolveMainlineAsync(CancellationToken ct)
    {
        try
        {
            OptiMain = await ResolveOptiAsync(OptiSources.Mainline, ct) ?? NewestCachedMainline();
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException or JsonException or IOException)
        {
            Log.Info($"{OptiSources.Mainline.Label}: GitHub unreachable ({ex.Message})");
            OptiMain = NewestCachedMainline();
        }
    }

    /// <summary>
    /// The newest mainline OptiScaler as a build-picker entry ("OptiScaler (mainline) v0.9.5 · download") while the library doesn't hold it,
    /// so the pickers can choose it next to F5 and the install fetches it. Empty when no release is known (offline, nothing cached) or it is in the library.
    /// </summary>
    public IReadOnlyList<PickerChoice> OptiOffers() =>
        OptiMain is { } r && !IsCached(Component.OptiScaler, r.Tag) ? [new PickerChoice(r.Tag, $"{OptiSources.Mainline.Name} {OptiSources.RawTag(r.Tag)}", Download: true)] : [];

    private static ReleaseInfo? NewestCachedMainline() => NewestCached(Component.OptiScaler, r => OptiSources.IsMainTag(r.Tag));

    private async Task<ReleaseInfo?> ResolveOptiAsync(OptiSource source, CancellationToken ct)
    {
        foreach (var r in await _gh.GetReleasesAsync(source.Repo, 15, ct))
        {
            if (!Accept(r)) continue;
            var zip = r.Assets.FirstOrDefault(a => source.Asset.IsMatch(a.Name));
            if (zip is null) continue;
            return new ReleaseInfo
            {
                Tag = r.TagName + source.TagSuffix,
                Prerelease = r.Prerelease,
                Published = r.PublishedAt,
                Notes = r.Body,
                Stale = r.Stale,
                Files = [(zip.Name, zip.Url, zip.Sha256)],
            };
        }
        return null;
    }

    private async Task<ReleaseInfo?> ResolveMfgAsync(CancellationToken ct)
    {
        foreach (var r in await _gh.GetReleasesAsync(MfgRepo, 10, ct))
        {
            if (!Accept(r)) continue;
            var addon = r.Assets.FirstOrDefault(a => a.Name.Equals(MfgFile, StringComparison.OrdinalIgnoreCase));
            if (addon is null) continue;
            // 1.12.2 and newer also publish the standalone; older releases have the add-on only.
            var standalone = r.Assets.FirstOrDefault(a => a.Name.Equals(MfgStandaloneFile, StringComparison.OrdinalIgnoreCase));
            return new ReleaseInfo
            {
                Tag = r.TagName,
                Prerelease = r.Prerelease,
                Published = r.PublishedAt,
                Notes = r.Body,
                Stale = r.Stale,
                Files = standalone is null ? [(MfgFile, addon.Url, addon.Sha256)] : [(MfgFile, addon.Url, addon.Sha256), (MfgStandaloneFile, standalone.Url, standalone.Sha256)],
            };
        }
        return null;
    }

    private async Task<ReleaseInfo?> ResolveDlssAsync(CancellationToken ct)
    {
        DlssReleases = (await _gh.GetReleasesAsync(DlssRepo, 40, ct))
            .Where(Accept)
            .Select(r => DlssRelease(r.TagName, r.Prerelease, r.PublishedAt, r.Body, r.Stale))
            .ToList();
        return DlssReleases is [var newest, ..] ? newest : null;
    }

    private static ReleaseInfo DlssRelease(string tag, bool pre = false, DateTime? published = null, string? notes = null, bool stale = false) => new()
    {
        Tag = tag,
        Prerelease = pre,
        Published = published,
        Notes = notes,
        Stale = stale,
        Files = DlssFiles.Select(f => (f, DlssRawUrl(tag, f), (string?)null)).ToList(),
    };

    /// <summary>The release to install for a pinned tag, or the latest when <paramref name="tag"/> is null.</summary>
    public ReleaseInfo? DlssFor(string? tag) =>
        tag is null ? Dlss : DlssReleases.FirstOrDefault(r => r.Tag.Equals(tag, StringComparison.OrdinalIgnoreCase)) ?? DlssRelease(tag);

    [GeneratedRegex(@"^streamline-sdk-v[\d.]+\.zip$", RegexOptions.IgnoreCase)]
    private static partial Regex StreamlineAsset();

    private async Task<ReleaseInfo?> ResolveStreamlineAsync(CancellationToken ct)
    {
        foreach (var r in await _gh.GetReleasesAsync(StreamlineRepo, 10, ct))
        {
            if (!Accept(r)) continue;
            var zip = r.Assets.FirstOrDefault(a => StreamlineAsset().IsMatch(a.Name));
            if (zip is null) continue;
            return new ReleaseInfo
            {
                Tag = r.TagName,
                Prerelease = r.Prerelease,
                Published = r.PublishedAt,
                Notes = r.Body,
                Stale = r.Stale,
                Files = [(zip.Name, zip.Url, zip.Sha256)],
            };
        }
        return null;
    }

    [GeneratedRegex(@"downloads/ReShade_Setup_(\d+(?:\.\d+)+)_Addon\.exe", RegexOptions.IgnoreCase)]
    private static partial Regex ReShadeDownload();

    internal static string ReShadeUrl(string version) => $"{ReShadeSite}/downloads/ReShade_Setup_{version}_Addon.exe";

    /// <summary>Newest version linked as an add-on setup on a reshade.me page, or null.</summary>
    internal static string? ParseReShadePage(string html) =>
        ReShadeDownload().Matches(html).Select(m => m.Groups[1].Value)
            .OrderByDescending(FileUtil.ParseTag).FirstOrDefault();

    /// <summary>
    /// reshade.me links the current add-on build on its front page; crosire/reshade's newest tag is the fallback
    /// when the page layout changes. Both resolve to the official setup download.
    /// </summary>
    private async Task<ReleaseInfo?> ResolveReShadeAsync(CancellationToken ct)
    {
        string? version = null;
        try
        {
            var (addon, plain) = ReShadeSource.ParseSitePage(await _gh.GetStringAsync(ReShadeSite, ct));
            version = addon;
            ReShadeNoAddonsVersion = plain ?? ReShadeNoAddonsVersion;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException)
        { Log.Info($"reshade.me unreachable ({ex.Message}), trying GitHub tags"); }

        version ??= (await _gh.GetTagsAsync(ReShadeRepo, 10, ct))
            .Select(t => t.TrimStart('v', 'V'))
            .Where(t => FileUtil.ParseTag(t) is not null)
            .OrderByDescending(FileUtil.ParseTag)
            .FirstOrDefault();
        return version is null ? null : new ReleaseInfo { Tag = version, Files = [($"ReShade_Setup_{version}_Addon.exe", ReShadeUrl(version), null)] };
    }

    private static string DlssRawUrl(string refName, string file) =>
        $"https://raw.githubusercontent.com/{DlssRepo}/{refName}/lib/Windows_x86_64/rel/{file}";

    // ---------- cache ----------

    /// <summary>OptiScaler and GITC Uplift downloads are kept as a build library under components; the rest is cache.</summary>
    private static string ComponentDir(Component c) =>
        Path.Combine(c is Component.OptiScaler or Component.Uplift ? AppPaths.Components : AppPaths.Cache, c.ToString().ToLowerInvariant());
    internal static string TagDir(Component c, string tag) => Path.Combine(ComponentDir(c), SafeName(tag));
    private static string SafeName(string s) => string.Concat(s.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
    private const string CompleteMarker = ".complete";

    public static bool IsCached(Component c, string tag) => File.Exists(Path.Combine(TagDir(c, tag), CompleteMarker));

    /// <summary>
    /// The complete builds under one component's folder with their .complete records: one folder per tag, never the
    /// rest of a build the cleanup is deleting. An unreadable record is logged and skipped.
    /// </summary>
    private static List<(string Dir, CachedComponent Meta)> CompleteBuilds(Component c, string? root = null)
    {
        root ??= ComponentDir(c);
        var found = new List<(string, CachedComponent)>();
        if (!Directory.Exists(root)) return found;
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            var marker = Path.Combine(dir, CompleteMarker);
            if (dir.EndsWith(DeletingSuffix, StringComparison.OrdinalIgnoreCase) || !File.Exists(marker)) continue;
            try
            {
                if (JsonSerializer.Deserialize(File.ReadAllText(marker), JsonCtx.Default.CachedComponent) is { } meta && !string.IsNullOrWhiteSpace(meta.Tag))
                    found.Add((dir, meta));
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            { Log.Error($"Could not read cached component {marker}", ex); }
        }
        return found;
    }

    internal static ReleaseInfo? NewestCached(Component c, Func<ReleaseInfo, bool>? filter = null)
    {
        var releases = CompleteBuilds(c).Select(b => (Release: new ReleaseInfo
        {
            Tag = b.Meta.Tag,
            Prerelease = b.Meta.Prerelease,
            Published = b.Meta.Published,
            FromCache = true,
        }, Date: b.Meta.Published ?? b.Meta.Fetched)).Where(r => filter is null || filter(r.Release));
        return BuildOrder.NewestFirst(releases, r => c == Component.OptiScaler ? OptiSources.RawTag(r.Release.Tag) : r.Release.Tag, r => r.Date, r => r.Release.Tag)
            .Select(r => r.Release).FirstOrDefault();
    }

    internal static void MarkComplete(Component c, ReleaseInfo r)
    {
        var meta = new CachedComponent { Tag = r.Tag, Prerelease = r.Prerelease, Published = r.Published, Fetched = DateTime.UtcNow };
        FileUtil.AtomicWriteText(Path.Combine(TagDir(c, r.Tag), CompleteMarker), JsonSerializer.Serialize(meta, JsonCtx.Default.CachedComponent));
        ReleasesChanged();
    }

    // ---------- ensure (download + verify) ----------

    /// <summary>
    /// Returns the folder holding the extracted OptiScaler package. <paramref name="tag"/> null means the newest
    /// release; another tag must already be cached.
    /// </summary>
    public async Task<string> EnsureOptiAsync(string? tag, IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        var name = OptiSources.NameOf(tag);
        var r = CachedOrNewest(Component.OptiScaler, tag, OptiSources.IsMainTag(tag) ? OptiMain : Opti, name)
                ?? throw new InvalidOperationException(Loc.F("release_unknown_offline_and_nothing_cached", name));
        var dir = TagDir(Component.OptiScaler, r.Tag);
        var pkg = Path.Combine(dir, "pkg");
        await _locks[Component.OptiScaler].WaitAsync(ct);
        try
        {
            if (IsCached(Component.OptiScaler, r.Tag)) return pkg;
            if (r.FromCache) throw new InvalidOperationException(Loc.T("Cached_OptiScaler_package_is_incomplete"));

            var (file, url, sha) = r.Files[0];
            var zip = Path.Combine(dir, file);
            await _gh.DownloadAsync(url, zip, $"{name} {r.Tag}", progress, ct);
            progress?.Report(new TransferProgress($"Verifying {name}", null));
            await VerifyAsync(zip, sha, ct);

            progress?.Report(new TransferProgress($"Extracting {name}", null));
            if (Directory.Exists(pkg)) Directory.Delete(pkg, true);
            await Task.Run(() =>
            {
                if (file.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)) ExtractSevenZip(zip, pkg);
                else ZipFile.ExtractToDirectory(zip, pkg, true);
            }, ct);
            File.Delete(zip);
            if (!File.Exists(Path.Combine(pkg, "OptiScaler.dll")))
                throw new InvalidDataException(Loc.T("OptiScaler_dll_missing_from_release_package"));

            MarkComplete(Component.OptiScaler, r);
            NoteAdded(r.Tag);
            Log.Info($"Cached {name} {r.Tag}");
            return pkg;
        }
        finally { _locks[Component.OptiScaler].Release(); }
    }

    /// <summary>
    /// Takes a .7z (mainline OptiScaler) apart into <paramref name="pkg"/>. Entries are written by their own relative path only: a name that
    /// is rooted or climbs out of the folder (the archive is data from the internet) fails the whole extraction.
    /// </summary>
    internal static void ExtractSevenZip(string archivePath, string pkg)
    {
        var root = Path.GetFullPath(pkg).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(pkg);
        using var archive = ArchiveFactory.OpenArchive(archivePath);
        foreach (var entry in archive.Entries.Where(e => !e.IsDirectory && e.Key is not null))
        {
            var dest = Path.GetFullPath(Path.Combine(pkg, entry.Key!.Replace('/', Path.DirectorySeparatorChar)));
            if (Path.IsPathRooted(entry.Key) || !dest.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(Loc.F("refused_would_be_written_outside_the_package_folder", Path.GetFileName(archivePath), entry.Key));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            using var input = entry.OpenEntryStream();
            using var output = File.Create(dest);
            input.CopyTo(output);
        }
    }

    /// <summary>
    /// Returns the path of the MFG Unlock addon. <paramref name="tag"/> null means the newest release, "local" the
    /// imported file; another tag must already be cached. A release that has the standalone brings it into the same tag folder
    /// before the folder counts as complete; a tag cached before the app knew the standalone gets it on the next online call.
    /// </summary>
    public async Task<string> EnsureMfgAsync(string? tag, IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        var local = Path.Combine(AppPaths.Components, MfgFile);
        if (tag == LocalMfgTag)
            return File.Exists(local) ? local : throw new FileNotFoundException(Loc.T("The_imported_MFG_Unlock_add_on"), local);
        if (tag is null && Mfg is null && File.Exists(local)) return local;
        var r = CachedOrNewest(Component.MfgUnlock, tag, Mfg, "MFG Unlock")
                ?? throw new InvalidOperationException(Loc.T("MFG_Unlock_release_unknown_offline_and"));
        var dir = TagDir(Component.MfgUnlock, r.Tag);
        var file = Path.Combine(dir, MfgFile);
        await _locks[Component.MfgUnlock].WaitAsync(ct);
        try
        {
            var standalone = r.FromCache ? default : r.Files.FirstOrDefault(f => f.Name.Equals(MfgStandaloneFile, StringComparison.OrdinalIgnoreCase));
            var standalonePath = Path.Combine(dir, MfgStandaloneFile);
            if (IsCached(Component.MfgUnlock, r.Tag))
            {
                if (standalone.Name is not null && !File.Exists(standalonePath))
                    await TryDownloadStandaloneAsync(standalone, standalonePath, r.Tag, progress, ct);
                return file;
            }
            if (r.FromCache) throw new InvalidOperationException(Loc.T("Cached_MFG_Unlock_is_incomplete"));

            await DownloadMfgFileAsync(r.Files[0], file, r.Tag, progress, ct);
            if (standalone.Name is not null) await TryDownloadStandaloneAsync(standalone, standalonePath, r.Tag, progress, ct);
            MarkComplete(Component.MfgUnlock, r);
            Log.Info($"Cached MFG Unlock {r.Tag}");
            return file;
        }
        finally { _locks[Component.MfgUnlock].Release(); }
    }

    /// <summary>Downloads and verifies the asset under a temporary name; only a verified file ever takes <paramref name="path"/>.</summary>
    private async Task DownloadMfgFileAsync((string Name, string Url, string? Sha256) asset, string path, string tag, IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        var unverified = path + ".unverified";
        try
        {
            await _gh.DownloadAsync(asset.Url, unverified, Loc.F("MFG_Unlock_3", tag), progress, ct);
            await VerifyAsync(unverified, asset.Sha256, ct);
            File.Move(unverified, path, true);
        }
        finally { FileUtil.TryDeleteFile(unverified); }
    }

    /// <summary>
    /// Only the standalone route needs the standalone: a failed download or check leaves the add-on usable (the route falls back to it) and a
    /// later online call fetches it again. Cancelling still cancels.
    /// </summary>
    private async Task TryDownloadStandaloneAsync((string Name, string Url, string? Sha256) asset, string path, string tag, IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        try
        {
            await DownloadMfgFileAsync(asset, path, tag, progress, ct);
            Log.Info($"Cached the MFG Unlock {tag} standalone");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or IOException or InvalidDataException or TaskCanceledException)
        { Log.Warn($"MFG Unlock {tag}: the standalone could not be downloaded ({ex.Message}); the add-on works without it"); }
    }

    /// <summary>Tag recorded for an MFG Unlock add-on the user imported instead of a release.</summary>
    public const string LocalMfgTag = "local";

    /// <summary>True when that MFG Unlock version can be installed without a download.</summary>
    public static bool HasMfg(string tag) =>
        tag == LocalMfgTag ? File.Exists(Path.Combine(AppPaths.Components, MfgFile)) : IsCached(Component.MfgUnlock, tag);

    /// <summary>The MFG Unlock build an install with <paramref name="tag"/> uses: that tag, else the newest release, else the imported file.</summary>
    public string? EffectiveMfgTag(string? tag) =>
        tag ?? Mfg?.Tag ?? (File.Exists(Path.Combine(AppPaths.Components, MfgFile)) ? LocalMfgTag : null);

    /// <summary>The standalone of that MFG Unlock build on disk (the cached release's, or the one imported beside the add-on); null when there is none.</summary>
    public string? MfgStandalonePath(string? tag)
    {
        var effective = EffectiveMfgTag(tag);
        if (effective is null) return null;
        if (effective == LocalMfgTag)
            return Path.Combine(AppPaths.Components, MfgStandaloneFile) is var imported && File.Exists(imported) ? imported : null;
        var path = Path.Combine(TagDir(Component.MfgUnlock, effective), MfgStandaloneFile);
        return IsCached(Component.MfgUnlock, effective) && File.Exists(path) ? path : null;
    }

    /// <summary>
    /// Whether that MFG Unlock build has a standalone: on disk, or listed by the release GitHub just returned (the install downloads it).
    /// Offline only what is on disk counts.
    /// </summary>
    public bool MfgHasStandalone(string? tag)
    {
        if (MfgStandalonePath(tag) is not null) return true;
        var effective = EffectiveMfgTag(tag);
        return Mfg is { FromCache: false } r && effective is not null && r.Tag.Equals(effective, StringComparison.OrdinalIgnoreCase)
               && r.Files.Any(f => f.Name.Equals(MfgStandaloneFile, StringComparison.OrdinalIgnoreCase));
    }

    private static ReleaseInfo? CachedOrNewest(Component c, string? tag, ReleaseInfo? newest, string label)
    {
        if (tag is null || (newest is not null && newest.Tag.Equals(tag, StringComparison.OrdinalIgnoreCase))) return newest;
        return IsCached(c, tag)
            ? new ReleaseInfo { Tag = tag, FromCache = true }
            : throw new InvalidOperationException(Loc.F("is_no_longer_cached", label, tag));
    }

    /// <summary>
    /// Returns file name -> cached path for the nvngx_dlss / dlssd / dlssg files the release has
    /// (older SDKs ship without RR or FG). <paramref name="tag"/> null means the latest release.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, string>> EnsureDlssAsync(string? tag, IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        var r = DlssFor(tag) ?? throw new InvalidOperationException(Loc.T("DLSS_release_unknown_offline_and_nothing"));
        var dir = TagDir(Component.Dlss, r.Tag);
        IReadOnlyDictionary<string, string> Present() => DlssFiles
            .Select(f => (Name: f, Path: Path.Combine(dir, f)))
            .Where(x => File.Exists(x.Path))
            .ToDictionary(x => x.Name, x => x.Path, StringComparer.OrdinalIgnoreCase);

        await _locks[Component.Dlss].WaitAsync(ct);
        try
        {
            if (IsCached(Component.Dlss, r.Tag)) return Present();
            if (r.FromCache) throw new InvalidOperationException(Loc.T("Cached_DLSS_files_are_incomplete"));

            var expected = r.Version;
            var latest = ReferenceEquals(r, Dlss);
            foreach (var (name, url, _) in r.Files)
            {
                var src = url;
                if (!await _gh.ExistsAsync(src, ct))
                {
                    if (!latest) continue; // this SDK version has no such file
                    src = DlssRawUrl("main", name);
                }
                var dest = Path.Combine(dir, name);
                await _gh.DownloadAsync(src, dest, $"{name} {r.Tag}", progress, ct);

                var v = FileUtil.ReadVersion(dest) ?? throw new InvalidDataException(Loc.F("not_a_valid_DLL", name));
                if (expected is not null && (v.Major != expected.Major || v.Minor != expected.Minor))
                    Log.Info($"{name}: file version {FileUtil.Format(v)} differs from tag {r.Tag}");
            }
            if (!File.Exists(Path.Combine(dir, DlssFiles[0])))
                throw new InvalidDataException(Loc.F("DLSS_nvngx_dlss_dll_not_found", r.Tag));
            MarkComplete(Component.Dlss, r);
            Log.Info($"Cached DLSS {r.Tag}");
            return Present();
        }
        finally { _locks[Component.Dlss].Release(); }
    }

    /// <summary>Returns the folder with the signed production sl.*.dll files (bin/x64 of the SDK zip).</summary>
    public async Task<string> EnsureStreamlineAsync(IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        var r = Streamline ?? throw new InvalidOperationException(Loc.T("Streamline_release_unknown_offline_and_nothi"));
        var dir = TagDir(Component.Streamline, r.Tag);
        var bin = Path.Combine(dir, "x64");
        await _locks[Component.Streamline].WaitAsync(ct);
        try
        {
            if (IsCached(Component.Streamline, r.Tag)) return bin;
            if (r.FromCache) throw new InvalidOperationException(Loc.T("Cached_Streamline_files_are_incomplete"));

            var (name, url, sha) = r.Files[0];
            var zip = Path.Combine(dir, name);
            await _gh.DownloadAsync(url, zip, $"Streamline {r.Tag}", progress, ct);
            progress?.Report(new TransferProgress(Loc.T("Verifying_Streamline"), null));
            await VerifyAsync(zip, sha, ct);

            progress?.Report(new TransferProgress(Loc.T("Extracting_Streamline"), null));
            await Task.Run(() =>
            {
                Directory.CreateDirectory(bin);
                using var archive = ZipFile.OpenRead(zip);
                foreach (var e in archive.Entries)
                {
                    // Signed production runtime only; bin/x64/development holds unsigned debug builds.
                    var n = e.FullName.Replace('\\', '/');
                    if (!n.StartsWith("bin/x64/", StringComparison.OrdinalIgnoreCase) || n.Count(c => c == '/') != 2) continue;
                    if (!e.Name.StartsWith("sl.", StringComparison.OrdinalIgnoreCase) || !e.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) continue;
                    e.ExtractToFile(Path.Combine(bin, e.Name), true);
                }
            }, ct);
            File.Delete(zip);
            if (!File.Exists(Path.Combine(bin, "sl.interposer.dll")))
                throw new InvalidDataException(Loc.T("sl_interposer_dll_missing_from_the"));

            MarkComplete(Component.Streamline, r);
            Log.Info($"Cached Streamline {r.Tag}");
            return bin;
        }
        finally { _locks[Component.Streamline].Release(); }
    }

    /// <summary>ReShade's setup is an exe with a zip appended; ReShade64.dll is one of its entries.</summary>
    internal static void ExtractReShade(string setupExe, string destDll)
    {
        var bytes = File.ReadAllBytes(setupExe);
        var start = AppendedZipStart(bytes);
        using var archive = new ZipArchive(new MemoryStream(bytes, start, bytes.Length - start, writable: false), ZipArchiveMode.Read);
        var entry = archive.Entries.FirstOrDefault(e => e.FullName.Equals(ReShadeFile, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidDataException(Loc.T("ReShade64_dll_missing_from_the_ReShade"));
        Directory.CreateDirectory(Path.GetDirectoryName(destDll)!);
        entry.ExtractToFile(destDll, true);
    }

    /// <summary>
    /// Where a zip appended to other data begins. The archive's offsets are relative to its own start, which
    /// ZipArchive can't handle with the exe in front: the real central directory sits right before the
    /// end-of-central-directory record, so start = that position minus the offset the record claims.
    /// </summary>
    internal static int AppendedZipStart(byte[] data)
    {
        for (var i = data.Length - 22; i >= Math.Max(0, data.Length - 22 - 65535); i--)
        {
            if (data[i] != 0x50 || data[i + 1] != 0x4B || data[i + 2] != 0x05 || data[i + 3] != 0x06) continue;
            var cdSize = BitConverter.ToUInt32(data, i + 12);
            var cdOffset = BitConverter.ToUInt32(data, i + 16);
            var start = (long)i - cdSize - cdOffset;
            if (start >= 0) return (int)start;
        }
        throw new InvalidDataException(Loc.T("No_zip_archive_found_in_the"));
    }

    /// <summary>Checks a GitHub release asset against the digest GitHub published for it; no digest is a failure.</summary>
    private static async Task VerifyAsync(string file, string? sha256, CancellationToken ct)
    {
        if (sha256 is null)
        {
            File.Delete(file);
            throw new InvalidDataException(Loc.F("GitHub_published_no_SHA_256_digest", Path.GetFileName(file)));
        }
        var actual = await Task.Run(() => FileUtil.Sha256(file), ct);
        if (!actual.Equals(sha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(file);
            throw new InvalidDataException(Loc.F("SHA_256_mismatch", Path.GetFileName(file)));
        }
    }

    public static bool IsDownloaded(ReleaseInfo? r, Component c) => r is not null && IsCached(c, r.Tag);

    // ---------- user-supplied components ----------

    public void Import(string source, string fileName)
    {
        if (fileName == DlssNrFile) { ImportDlssNr(source); return; }
        if (fileName == RenoDxFile) { ImportRenoDx(source); return; }
        if (LecramFiles.Contains(fileName)) { ImportLecram(source); return; }
        if (fileName == ReShadeFile) { ImportReShade(source); return; }
        if (fileName != MfgFile) throw new ArgumentException(Loc.T("Unsupported_component"), nameof(fileName));
        Directory.CreateDirectory(AppPaths.Components);
        FileUtil.AtomicCopy(source, Path.Combine(AppPaths.Components, fileName));
        Log.Info($"Imported {fileName} from {source}");
        // The release's standalone comes along when it sits beside the add-on; an import replaces the previous one, standalone included.
        var standalone = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(source))!, MfgStandaloneFile);
        var imported = Path.Combine(AppPaths.Components, MfgStandaloneFile);
        if (File.Exists(standalone))
        {
            FileUtil.AtomicCopy(standalone, imported);
            Log.Info($"Imported {MfgStandaloneFile} from {standalone}");
        }
        else FileUtil.DeleteFile(imported);
    }

    /// <summary>First run: pick up nvngx_dlssnr.dll / ReShade64.dll lying next to the exe.</summary>
    public void AutoImport()
    {
        MigrateDlssNr();
        MigrateAddons();
        MigrateReShade();
        MigrateReleaseLibraries();
        var dirs = new[] { Path.GetDirectoryName(Environment.ProcessPath), AppContext.BaseDirectory, Environment.CurrentDirectory }
            .Where(d => !string.IsNullOrEmpty(d)).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var file in new[] { DlssNrFile, ReShadeFile, MfgFile, RenoDxFile })
        {
            if (File.Exists(Path.Combine(AppPaths.Components, file)) || (file == DlssNrFile && DlssNrVersions.Count > 0)
                || (file == RenoDxFile && RenoDxImported) || (file == ReShadeFile && ReShadeImported)) continue;
            var src = dirs.Select(d => Path.Combine(d!, file)).FirstOrDefault(File.Exists);
            if (src is null) continue;
            try { Import(src, file); }
            catch (Exception ex) when (ex is IOException or InvalidDataException) { Log.Error($"Auto-import of {file} failed", ex); }
        }
    }
}
