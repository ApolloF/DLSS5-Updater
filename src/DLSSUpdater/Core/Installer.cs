using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Serialization;
using DLSSUpdater.Scan;

namespace DLSSUpdater.Core;

/// <summary>OptiScaler loads ReShade (default), or ReShade alone is the proxy and loads the add-ons.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<InstallMode>))]
public enum InstallMode { OptiScaler, ReShadeOnly }

public sealed record InstallOptions
{
    public InstallMode Mode { get; init; }
    public bool ReShadeOnly => Mode == InstallMode.ReShadeOnly;
    public bool Opti { get; init; }
    public bool ReShade { get; init; }
    public bool Mfg { get; init; }
    public bool DlssNr { get; init; }
    public string? DlssNrId { get; init; }
    public bool RenoDx { get; init; }
    /// <summary>ShortFuse add-on build from the library; null = the default build.</summary>
    public string? RenoDxId { get; init; }
    /// <summary>Lecram's DLSS5 add-on (imported); may run next to <see cref="RenoDx"/>.</summary>
    public bool Lecram { get; init; }
    /// <summary>Lecram add-on build from the library (it decides v10 or v11 placement); null = the default build.</summary>
    public string? LecramId { get; init; }
    /// <summary>GITC Uplift, a downloaded ReShade add-on; excludes every other NR route.</summary>
    public bool Uplift { get; init; }
    public string? UpliftTag { get; init; }
    public bool Dlss { get; init; }
    /// <summary>Put nvngx_dlss.dll next to OptiScaler when the game has none (independent of <see cref="Dlss"/>).</summary>
    public bool AddMissingDlss { get; init; }
    /// <summary>DLSS release to install; null = latest (never downgrades a newer game DLL).</summary>
    public string? DlssTag { get; init; }
    public bool Streamline { get; init; }
    /// <summary>False = each installed mod starts from its defaults plus app settings (old configs backed up).</summary>
    public bool CarryOverIni { get; init; } = true;
    /// <summary>App settings replace values the game's config already has.</summary>
    public bool OverwriteIni { get; init; }
    public string Proxy { get; init; } = "dxgi.dll";
    public IReadOnlyList<IniOverride> Overrides { get; init; } = [];
    public IReadOnlyList<IniOverride> ReShadeOverrides { get; init; } = [];
    /// <summary>ReShade build for this game: a library id or "channel:..." (see <see cref="ReShadePick"/>); null = the default.</summary>
    public string? ReShadeBuildPick { get; init; }
    /// <summary>The user's ReShade.ini template (<see cref="ReShadeIniTemplate"/>), merged under <see cref="ReShadeOverrides"/>.</summary>
    public IReadOnlyList<IniOverride> ReShadeTemplate { get; init; } = [];
    /// <summary>ReShade loads through the Vulkan implicit layer: no dll goes into the game, its ReShade.ini switches ReShade on there.</summary>
    public bool ReShadeVulkan { get; init; }
    public bool AntiCheatConfirmed { get; init; }
    /// <summary>The clashes the user accepted for this selection (<see cref="Installer.ConflictKey"/>); an install with other clashes needs a new confirmation.</summary>
    public string? ConfirmedConflict { get; init; }
    /// <summary>OptiScaler F5 release to install from the cache; null = the newest.</summary>
    public string? OptiTag { get; init; }
    /// <summary>MFG Unlock release to install from the cache ("local" = the imported file); null = the newest.</summary>
    public string? MfgTag { get; init; }
    /// <summary>MFG Unlock is off here only because the installed release left the cache: the add-on in the game stays as it is.</summary>
    public bool KeepMfg { get; init; }
    /// <summary>The file name MFG Unlock's standalone goes in as (<see cref="MfgRoute.ProxyNames"/>); null = the first free one.</summary>
    public string? MfgStandaloneProxy { get; init; }

    /// <summary>
    /// The same install with OptiScaler and MFG Unlock held at the versions the game already has, for automatic
    /// reinstalls that must not pull in a release nobody chose. A component whose installed
    /// version is no longer cached is left as it is. OptiScaler-NR is never put back: it moves to the newest F5.
    /// </summary>
    public InstallOptions KeepingInstalledVersions(InstallManifest m) => this with
    {
        Opti = Opti && m.OptiTag is { } ot && (!OptiSources.IsInstallable(ot) || ComponentStore.IsCached(Component.OptiScaler, ot)),
        OptiTag = OptiSources.IsInstallable(m.OptiTag) ? m.OptiTag : null,
        Mfg = Mfg && m.MfgTag is { } mt && ComponentStore.HasMfg(mt),
        KeepMfg = Mfg && !(m.MfgTag is { } kt && ComponentStore.HasMfg(kt)),
        MfgTag = m.MfgTag,
        UpliftTag = m.UpliftTag,
        DlssNrId = m.DlssNrId,
        RenoDxId = m.RenoDxId ?? RenoDxId,
        LecramId = m.LecramId ?? LecramId,
    };
}

public sealed class NeedsAdminException(string path)
    : Exception(Loc.F("Windows_blocked_access_to_Close_the", path));

public sealed class GameFileInUseException(string gameName, Exception inner)
    : IOException(Loc.F("A_game_file_is_in_use", gameName), inner);

public sealed class GameRunningException(string exe)
    : Exception(Loc.F("is_running_Close_the_game_first", Path.GetFileName(exe)));

public sealed partial class Installer(ComponentStore store)
{
    /// <summary>The machine's Vulkan layer registration, read to see whether a Vulkan install can work; tests substitute a fake.</summary>
    public IVulkanLayerHost VulkanHost { get; init; } = new WindowsVulkanLayerHost();

    private static readonly string[] LegacyFiles =
        ["OptiScaler.asi", "nvngx.dll_dlssnr.dll", "Remove OptiScaler.bat", "Remove_OptiScaler.bat", "OptiScaler.dll"];

    /// <summary>Every folder an OptiScaler package of any source puts in a game; the removal only touches the ones the record owns.</summary>
    private static readonly string[] PackageDirs = [.. OptiSources.All.SelectMany(s => s.PackageDirs).Distinct(StringComparer.OrdinalIgnoreCase)];
    private static readonly string[] LogFiles = ["OptiScaler.log", "ReShade.log", "ReShade64.log"];

    private sealed record Ctx(string Root, string Target, InstallManifest M, IReadOnlySet<string>? Keep = null, GameInfo? Game = null)
    {
        public string Rel(string full) => InstallManifest.Entry(full, Target, Root);
        /// <summary>Entries live in the game or in the install folder, which the user may have picked outside the game.</summary>
        public string Full(string rel)
        {
            var full = InstallManifest.Resolve(rel, Target, Root);
            return FileUtil.IsUnder(full, Root) || FileUtil.IsUnder(full, Target)
                ? full
                : throw new UnsafeManifestException(Target, Loc.F("is_outside_and", rel, Root, Target));
        }
        public string BackupDir => InstallManifest.BackupDirFor(Target);
    }

    // ---------- install / update ----------

    public async Task InstallAsync(GameInfo game, string targetDir, InstallOptions o, IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        if (Demo.Active)
        {
            await Demo.InstallAsync(store, game, targetDir, o, progress, ct);
            return;
        }
        targetDir = FileUtil.Normalize(targetDir);
        EnsureNotRunning(game.Root);
        EnsureWritable(targetDir);
        try
        {
            await InstallCoreAsync(game, targetDir, o, progress, ct);
        }
        finally
        {
            FileUtil.TryDeleteEmptyDir(InstallManifest.DirFor(targetDir));
        }
    }

    private async Task InstallCoreAsync(GameInfo game, string targetDir, InstallOptions o, IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        if (o.Uplift)
        {
            if (!o.DlssNr) throw new InvalidOperationException(Loc.T("GITC_Uplift_needs_the_NR_runtime"));
            o = o with { ReShade = true };
            var exe = game.Exes.FirstOrDefault(f => string.Equals(Path.GetDirectoryName(f), targetDir, StringComparison.OrdinalIgnoreCase))
                ?? game.MainExe
                ?? throw new InvalidOperationException(Loc.T("GITC_Uplift_needs_a_game_executable"));
            {
                using var stream = File.OpenRead(exe);
                using var pe = new System.Reflection.PortableExecutable.PEReader(stream);
                if (pe.PEHeaders.CoffHeader.Machine != System.Reflection.PortableExecutable.Machine.Amd64)
                    throw new InvalidOperationException(Loc.T("GITC_Uplift_supports_64_bit_x64"));
            }
        }
        // OptiScaler and ReShade both off: no injector. What an earlier run set up comes out, and only the DLSS rows install.
        var injectorsOff = o.ReShadeOnly && !o.ReShade;
        // MFG Unlock alone may run as its standalone (MfgRoute); the build's dll is checked again once it is downloaded.
        if (injectorsOff && (o.RenoDx || o.Lecram || o.Mfg && !store.MfgHasStandalone(o.MfgTag)))
            throw new InvalidOperationException(Loc.T("ReShade_add_ons_mode_installs_ReShade"));
        if (injectorsOff && InstallManifest.Read(targetDir) is { ReShade: true, ReShadeVulkan: true })
            throw new InvalidOperationException(Loc.T("ReShade_runs_through_the_Vulkan_layer"));
        if (!AppSettings.IsKnownProxy(o.Proxy)) throw new InvalidOperationException(Loc.F("is_not_a_proxy_name_DLSS5", o.Proxy));
        var optiTag = o.OptiTag ?? store.Opti?.Tag;
        o = WithMfgDefaults(targetDir, o, optiTag);
        var conflictKey = EnsureConflictsConfirmed(targetDir, o, store.Opti?.Tag);
        // Fetch everything first so a network failure never leaves a half-installed game.
        var pkg = o.Opti && !o.ReShadeOnly ? await store.EnsureOptiAsync(o.OptiTag, progress, ct) : null;
        var dlssNr = o.DlssNr;
        if (pkg is not null && dlssNr && !OptiSources.OfTag(optiTag).HasNr)
            Log.Info($"  {OptiSources.OfTag(optiTag).Name} has no neural rendering of its own: the NR runtime is placed for the ReShade add-ons.");
        var nrPath = dlssNr ? ComponentStore.VerifiedDlssNrPath(o.DlssNrId ?? store.SelectedDlssNr()) : null;
        if (o.RenoDx && (!o.ReShade || !dlssNr))
            throw new InvalidOperationException(Loc.T("RenoDX_needs_ReShade_with_add_on"));
        // DLSS files an earlier install of ours added (for DFC or OptiScaler) don't make the game a DLSS game.
        var nativeDlss = (o.RenoDx || o.Lecram) && HasNativeDlss(game, InstallManifest.Read(targetDir), targetDir);
        if (o.RenoDx && !nativeDlss)
            throw new InvalidOperationException(Loc.T("RenoDX_needs_a_game_with_native"));
        if (o.Lecram && (!o.ReShade || !dlssNr))
            throw new InvalidOperationException(Loc.T("Lecram_s_DLSS5_add_on_needs"));
        var renoDx = o.RenoDx ? store.RequireAddon(AddonKind.RenoDx, o.RenoDxId) : null;
        var lecram = o.Lecram ? store.RequireAddon(AddonKind.Lecram, o.LecramId) : null;
        var lecramHost = lecram is not null ? ComponentStore.LecramHostOf(lecram.Build) : null;
        if (lecram is not null && LecramRoute.Refusal(game.Effective, lecram.Build, lecramHost is not null, nativeDlss) is { } lecramRefusal)
            throw new InvalidOperationException(lecramRefusal);
        var uplift = o.Uplift ? await store.EnsureUpliftAsync(o.UpliftTag, progress, ct) : null;
        if (o.Uplift && UpliftConfig.Warning(o.UpliftTag ?? store.Uplift?.Tag) is { } upliftWarning) Log.Warn($"{game.Name}: {upliftWarning}");
        var addMissing = o.AddMissingDlss && o.Opti;
        var dlss = o.Dlss || addMissing ? await store.EnsureDlssAsync(o.DlssTag, progress, ct) : null;
        var mfgPlan = o.Mfg ? PlanMfg(game, o, dlss, FileUtil.ParseTag(store.Streamline?.Tag)) : null;
        if (mfgPlan?.Skip is { } skip) Log.Info($"{game.Name}: MFG Unlock skipped. {skip}");
        foreach (var w in mfgPlan?.Warnings ?? []) Log.Warn($"{game.Name}: {w}");
        if (mfgPlan?.Install == true && MfgConfig.Warning(o.MfgTag ?? store.Mfg?.Tag) is { } mfgWarning) Log.Warn($"{game.Name}: {mfgWarning}");
        if (mfgPlan?.SwapStreamline == true) Log.Info($"{game.Name}: Dynamic MFG needs the matching Streamline set, so the game's sl.*.dll files are replaced too");
        var mfg = mfgPlan?.Install == true ? await store.EnsureMfgAsync(o.MfgTag, progress, ct) : null;
        var mfgTag = o.MfgTag ?? store.Mfg?.Tag ?? ComponentStore.LocalMfgTag;
        var standalone = mfg is not null && MfgRoute.Ticked(o) ? store.MfgStandalonePath(o.MfgTag) : null;
        var mfgRoute = mfg is not null
            ? MfgRoute.For(o, targetDir, InstallManifest.Read(targetDir), standalone is not null, store.EffectiveMfgTag(o.MfgTag), o.MfgStandaloneProxy)
            : new MfgRoute.Choice(null, null);
        if (injectorsOff && o.Mfg && !mfgRoute.Standalone)
        {
            if (mfgRoute.Reason is { } why) Log.Info($"{game.Name}: MFG Unlock can't run standalone here: {why}");
            throw new InvalidOperationException(Loc.T("ReShade_add_ons_mode_installs_ReShade"));
        }
        var swapSl = o.Streamline || mfgPlan?.SwapStreamline == true;
        var sl = swapSl && game.Streamline.Count > 0 ? await store.EnsureStreamlineAsync(progress, ct) : null;
        if (o.Streamline && game.Streamline.Count == 0) Log.Info($"{game.Name}: no Streamline files in this game, skipped");
        // MFG Unlock is a ReShade add-on: next to OptiScaler only the ReShade64.dll it loads (LoadReshade) brings the add-on in.
        if (o.Opti && !o.ReShadeOnly && !o.ReShade && (mfgPlan?.Install == true || (o.KeepMfg && InstallManifest.Read(targetDir)?.Mfg == true)))
        {
            o = o with { ReShade = true };
            Log.Info($"{game.Name}: MFG Unlock is a ReShade add-on, so ReShade is installed with it (OptiScaler loads it)");
        }
        // ReShade32.dll for a 32-bit game when ReShade is the proxy; beside OptiScaler it is always the 64-bit ReShade64.dll it loads.
        var reshadeFile = o.ReShade ? await store.EnsureReShadeAsync(o.ReShadeBuildPick, o.ReShadeOnly && game.Effective.Bits == 32 ? 32 : 64, progress, ct) : null;
        var reshade = reshadeFile?.Path;
        if (o.ReShade && o.ReShadeVulkan)
        {
            if (!o.ReShadeOnly) throw new InvalidOperationException(Loc.T("The_Vulkan_layer_route_needs_ReShade"));
            if (!VulkanLayer.Status(VulkanHost).IsInstalled)
                throw new InvalidOperationException(Loc.T("This_game_uses_Vulkan_so_ReShade"));
        }
        if (o.RenoDx && (reshade is null || FileUtil.ReadVersion(reshade) is not { Major: >= 6 }))
            throw new InvalidOperationException(Loc.T("RenoDX_needs_ReShade_6_or_newer"));
        if (o.Lecram && (reshade is null || FileUtil.ReadVersion(reshade) is not { Major: >= 6 }))
            throw new InvalidOperationException(Loc.T("Lecram_s_DLSS5_add_on_needs_2"));
        if (lecramHost is not null && FileUtil.ReadVersion(reshade!) < LecramRoute.HostReShade)
            throw new InvalidOperationException(Loc.F("Lecram_s_DLSS5_add_on_needs_3", lecram!.Build.Name, LecramRoute.HostReShade));
        if (o.Uplift && (reshade is null || FileUtil.ReadVersion(reshade) is not { Major: >= 6 }))
            throw new InvalidOperationException(Loc.T("GITC_Uplift_needs_ReShade_6_or"));
        if (o.Uplift && o.Proxy is "opengl32.dll" && FileUtil.ReadVersion(reshade!) < new Version(6, 8))
            throw new InvalidOperationException(Loc.T("GITC_Uplift_on_OpenGL_needs_ReShade"));
        if (store.SfLecramMessage(o.RenoDx, o.Lecram, renoDx?.Build.Id, lecram?.Build.Id) is { } compat)
            Log.Warn($"{game.Name}: {compat}");

        progress?.Report(new TransferProgress(Loc.F("Installing_to", game.Name), null));
        // An unreadable or unsafe record stops the install instead of starting over and burying the originals.
        var m = InstallManifest.Read(targetDir) ?? new InstallManifest();
        m.Contain(targetDir, game.Root);
        var ctx = new Ctx(FileUtil.Normalize(game.Root), targetDir, m, KeptAddonFiles(o), game);
        MigrateBackups(ctx);
        if (lecramHost is not null)
            foreach (var full in ComponentStore.LecramHostFiles.Select(f => Path.Combine(targetDir, f)))
                if (FileUtil.LinkBelow(targetDir, full) is { } link)
                    throw new UnsafeManifestException(targetDir, Loc.F("is_a_link", link));
        if (o.Uplift)
            foreach (var full in ComponentStore.UpliftFiles.Select(f => Path.Combine(targetDir, f)).Append(UpliftConfig.NrPath(targetDir)))
                if (FileUtil.LinkBelow(FileUtil.IsUnder(full, ctx.Root) ? ctx.Root : ctx.Target, full) is { } link)
                    throw new UnsafeManifestException(targetDir, Loc.F("is_a_link", link));
        if (m.Uplift && !o.Uplift && (o.ReShade || pkg is not null) && nrPath is null && m.DlssNr)
            nrPath = ComponentStore.VerifiedDlssNrPath(m.DlssNrId);

        await Task.Run(() =>
        {
            try
            {
                // Save fresh mode's original before route changes can clean up any add-on keys.
                var reShadeIni = Path.Combine(targetDir, "ReShade.ini");
                if (!o.CarryOverIni && reshade is not null && File.Exists(reShadeIni)
                    && !m.Owns(ctx.Rel(reShadeIni)) && m.BackupOf(ctx.Rel(reShadeIni)) is null)
                    Backup(ctx, reShadeIni, "file", copy: true);

                // With no injector nothing takes over the proxy name, so OptiScaler's goes whatever its name.
                if (o.ReShadeOnly) RemoveOpti(ctx, injectorsOff ? "" : o.Proxy, keepNr: dlssNr);
                if (injectorsOff)
                {
                    if (m.Mode == InstallMode.ReShadeOnly && m.ReShade)
                    {
                        RemoveReShadeProxy(ctx, null);
                        m.ReShade = false;
                        m.ReShadeSha = null;
                        m.ReShadeId = null;
                        Log.Info($"  ReShade removed ({m.Proxy})");
                    }
                    m.Proxy = null;
                }
                else if (m.Mode == InstallMode.ReShadeOnly && (pkg is not null || reshade is not null))
                {
                    // Without OptiScaler taking over the proxy name, ReShade's proxy goes whatever its name: ReShade64.dll waits for a loader.
                    RemoveReShadeProxy(ctx, pkg is not null ? o.Proxy : null);
                    if (pkg is null) m.Proxy = null;
                    if (reshade is null) { m.ReShade = false; m.ReShadeSha = null; }
                }
                // One proxy per install: a new name takes ours out under the old one and puts back what it replaced.
                if ((o.ReShadeOnly || pkg is not null) && m.Proxy is { } oldProxy && (!oldProxy.Equals(o.Proxy, StringComparison.OrdinalIgnoreCase) || (o.ReShadeVulkan && reshade is not null)))
                    RemoveOwned(ctx, Path.Combine(targetDir, oldProxy));
                if (o.ReShadeOnly || pkg is not null || reshade is not null) m.Mode = o.Mode;

                // Only a run that sets up the injectors, or turns both off, drops the add-on; a DLSS-only update keeps it.
                var injectors = o.ReShade || pkg is not null || injectorsOff;
                if (!o.RenoDx && m.RenoDx && injectors) RemoveRenoDx(ctx);
                if (!o.Lecram && m.Lecram && injectors) RemoveLecram(ctx);
                // DLSS5-Feeder and Deep Fried Chicken left the app: a run that sets up the injectors takes out what an older version
                // installed, Feeder before the consumer it fed.
                if (m.Component(ComponentRegistry.Feeder) is { } oldFeeder && injectors) UndoComponent(ctx, oldFeeder);
                if ((m.Dfc || m.DfcFiles.Count > 0 || m.DfcRuntimes.Count > 0) && injectors) RemoveDfc(ctx);
                if (!o.Uplift && m.Uplift && injectors) RemoveUplift(ctx);
                if (!o.Mfg && !o.KeepMfg && m.Mfg && injectors) RemoveMfg(ctx);
                if (!o.ReShade && m.ReShade && !o.ReShadeOnly && pkg is not null) RemoveReShade(ctx);
                // Never the standalone next to a ReShade or OptiScaler of ours, nor next to the add-on: it goes before they are placed (its
                // name may be the proxy ReShade takes), or moves when its name changes. Without the add-on to take over, MFG Unlock goes with it.
                // A record without MFG Unlock that still names a standalone (an older app version took the add-on out) loses it too.
                if (m.MfgStandalone is { } placed && (!m.Mfg || reshade is not null || pkg is not null
                                                     || mfg is not null && !placed.Equals(mfgRoute.Proxy, StringComparison.OrdinalIgnoreCase)))
                {
                    if (mfg is null && m.Mfg) RemoveMfg(ctx);
                    else RemoveMfgStandalone(ctx);
                }

                if (pkg is not null)
                {
                    InstallOpti(ctx, pkg, o, optiTag);
                    if (dlssNr || m.DlssNr) DisplaceForeignNrAddons(ctx, [ComponentStore.RenoDxFile, .. ComponentStore.LecramFiles, .. ComponentStore.DfcPackageFiles, .. ComponentStore.DfcForeignFiles, .. ComponentStore.UpliftFiles, .. ComponentStore.LegacyUpliftFiles]);
                    m.Opti = true;
                    m.OptiTag = o.OptiTag ?? store.Opti?.Tag;
                    m.Proxy = o.Proxy;
                }
                if (reshade is not null)
                {
                    WriteReShadeIni(ctx, o, addonEffects: uplift is not null, lecram: lecram?.Build, mfgTag: mfg is not null ? mfgTag : m.MfgTag);
                    if (o.ReShadeVulkan)
                    {
                        // The layer in ProgramData carries ReShade; the game only gets the ReShade.ini that switches it on.
                        m.Proxy = null;
                        Log.Info("  ReShade loads through the Vulkan layer (ReShade.ini written, no dll placed)");
                    }
                    else
                    {
                        // ReShade-only: ReShade itself is the proxy the game loads; otherwise OptiScaler loads ReShade64.dll.
                        var proxyName = o.ReShadeOnly ? o.Proxy : ComponentStore.ReShadeFile;
                        var proxyPath = Path.Combine(targetDir, proxyName);
                        if (!m.Owns(ctx.Rel(proxyPath)) && ForeignDll.Warning(proxyName, ForeignDll.Identify(proxyPath)) is { } foreign)
                            Log.Warn($"{game.Name}: {foreign}");
                        Place(ctx, reshade, proxyPath);
                        if (o.ReShadeOnly)
                        {
                            m.Proxy = o.Proxy;
                            Log.Info($"  {o.Proxy} ← ReShade {reshadeFile!.Build.Version}");
                        }
                    }
                    m.ReShade = true;
                    m.ReShadeSha = HashCache.Get(reshade);
                    m.ReShadeId = reshadeFile!.Build.Id;
                    m.ReShadeVulkan = o.ReShadeVulkan;
                }
                if (mfg is not null && mfgRoute.Proxy is { } standaloneName)
                {
                    // The record names the standalone before the file is in place, so a run stopped part-way never leaves a dll of ours the next
                    // run takes for someone else's; a failed placement puts the record back. One file or the other, never both: the add-on of an
                    // earlier run goes once the standalone is there.
                    var before = (m.MfgStandalone, m.Mfg, m.MfgTag);
                    (m.MfgStandalone, m.Mfg, m.MfgTag) = (standaloneName, true, mfgTag);
                    try { Place(ctx, standalone!, Path.Combine(targetDir, standaloneName)); }
                    catch
                    {
                        (m.MfgStandalone, m.Mfg, m.MfgTag) = before;
                        TryPersist(ctx);
                        throw;
                    }
                    RemoveOwned(ctx, Path.Combine(targetDir, ComponentStore.MfgFile));
                    WriteMfgCoreIni(ctx, o, mfgTag);
                    Log.Info($"  {standaloneName} ← MFG Unlock {mfgTag} standalone (no ReShade in this game)");
                }
                else if (mfg is not null)
                {
                    Place(ctx, mfg, Path.Combine(targetDir, ComponentStore.MfgFile));
                    m.Mfg = true;
                    m.MfgTag = mfgTag;
                }
                if (renoDx is not null)
                {
                    // An add-on this run also installs stays; its placement below sorts out its own files.
                    foreach (var name in ComponentStore.ForeignNrAddons.Where(n => !ctx.Keep!.Contains(n)))
                    {
                        var other = Path.Combine(targetDir, name);
                        if (m.Owns(ctx.Rel(other))) { RemoveOwned(ctx, other); Log.Info($"  removed {ctx.Rel(other)} (replaced by {ComponentStore.RenoDxFile})"); }
                        else if (File.Exists(other)) Displace(ctx, other);
                    }
                    Place(ctx, renoDx.Path, Path.Combine(targetDir, ComponentStore.RenoDxFile));
                    m.RenoDx = true;
                    m.RenoDxTag = renoDx.Build.Tag;
                    m.RenoDxId = renoDx.Build.Id;
                }
                if (lecram is not null)
                {
                    var file = lecram.Build.FileName;
                    // v11 goes inert when v10 is also loaded, so only the chosen build's generation may be in the game.
                    foreach (var name in ComponentStore.LecramFiles.Where(n => !n.Equals(file, StringComparison.OrdinalIgnoreCase)))
                    {
                        var other = Path.Combine(targetDir, name);
                        if (m.Owns(ctx.Rel(other))) { RemoveOwned(ctx, other); Log.Info($"  removed {ctx.Rel(other)} (replaced by {file})"); }
                        if (File.Exists(other)) Displace(ctx, other);
                    }
                    DisplaceForeignNrAddons(ctx, [.. ComponentStore.ForeignNrAddons.Where(n => !ComponentStore.LecramFiles.Contains(n, StringComparer.OrdinalIgnoreCase))]);
                    Place(ctx, lecram.Path, Path.Combine(targetDir, file));
                    if (lecramHost is not null) PlaceLecramHost(ctx, lecramHost);
                    else RemoveLecramHost(ctx);
                    m.Lecram = true;
                    m.LecramFile = file;
                    m.LecramTag = lecram.Build.Tag;
                    m.LecramId = lecram.Build.Id;
                }
                if (uplift is not null)
                {
                    DisplaceForeignNrAddons(ctx, [ComponentStore.RenoDxFile, .. ComponentStore.ForeignNrAddons.Where(f => !ComponentStore.UpliftFiles.Contains(f))]);
                    foreach (var rel in ComponentStore.UpliftFiles) Place(ctx, Path.Combine(uplift, rel), Path.Combine(targetDir, rel));
                    m.Uplift = true;
                    m.UpliftTag = o.UpliftTag ?? store.Uplift?.Tag;
                }
                if (nrPath is not null) PlaceDlssNr(ctx, nrPath);

                if (dlss is not null)
                {
                    SwapDlss(ctx, dlss, replace: o.Dlss, addMissing, exact: o.DlssTag is not null);
                    if (o.Dlss)
                    {
                        m.Dlss = true;
                        m.DlssTag = store.DlssFor(o.DlssTag)?.Tag;
                        m.DlssPinned = o.DlssTag is not null;
                    }
                }
                if (sl is not null)
                {
                    SwapStreamline(ctx, sl);
                    m.Streamline = true;
                    m.StreamlineTag = store.Streamline?.Tag;
                }
                m.AntiCheatConfirmed |= o.AntiCheatConfirmed;
                m.ConfirmedConflict = conflictKey;
                Log.Info($"{game.Name}: done ({targetDir})");
            }
            catch (UnauthorizedAccessException) { throw new NeedsAdminException(targetDir); }
            catch (IOException ex) when (IsSharingViolation(ex)) { throw new GameFileInUseException(game.Name, ex); }
            finally
            {
                // A run that took everything of ours out (OptiScaler and ReShade both unticked) leaves no record behind.
                if (m.IsEmpty) FileUtil.DeleteFile(InstallManifest.PathFor(targetDir));
                else m.Save(targetDir);
            }
        }, ct);
    }

    /// <summary>
    /// The neural routes this run leaves in the game, with the DX11 bridge when one sits in the folder (nothing of ours removes it).
    /// </summary>
    internal static List<NrAddon> RoutesOf(InstallOptions o, string targetDir)
    {
        var routes = new List<NrAddon>();
        // Any OptiScaler counts, mainline too: it takes over the NGX calls an add-on needs, so the two are warned about together.
        if (o.Opti && !o.ReShadeOnly) routes.Add(NrAddon.OptiScaler);
        if (o.RenoDx) routes.Add(NrAddon.RenoDx);
        if (o.Lecram) routes.Add(NrAddon.Lecram);
        if (o.Uplift) routes.Add(NrAddon.Uplift);
        if (NrAddons.PresentIn(targetDir, null).Contains(NrAddon.Bridge)) routes.Add(NrAddon.Bridge);
        return routes;
    }

    /// <summary>
    /// Why this selection is a poor mix, one line each; empty when it is fine. Never blocks by itself: the user confirms the
    /// lines (<see cref="InstallOptions.ConfirmedConflict"/>), the install goes ahead and the warning stays on the game.
    /// Covers the one-neural-consumer rule (docs/advisor.md, decision table row 18) and OptiScaler's built-in MFG unlock next to
    /// the MFG Unlock add-on, and OptiScaler in a folder the game's exe doesn't run from (<see cref="GameProcess"/>).
    /// </summary>
    /// <param name="latestOptiTag">The newest OptiScaler release, which a run without a pinned build installs.</param>
    public static IReadOnlyList<string> Conflicts(string targetDir, InstallOptions o, string? latestOptiTag = null)
    {
        var routes = RoutesOf(o, targetDir);
        var found = new List<string>(NrAddons.Conflicts(routes));
        var optiTag = o.OptiTag ?? latestOptiTag;
        if (MfgUnlockConflict(targetDir, WithMfgDefaults(targetDir, o, optiTag), optiTag) is { } mfg) found.Add(mfg);
        if (o.Opti && !o.ReShadeOnly && GameProcess.OptiScalerFolderWarning(targetDir) is { } folder) found.Add(folder);
        if (InjectsFiles(o) && IsStorePath(targetDir)) found.Add(MethodAdvisor.StoreCaution);
        return found;
    }

    private static bool InjectsFiles(InstallOptions o) => o.Opti || o.ReShade || o.Mfg || o.DlssNr || o.RenoDx || o.Lecram || o.Uplift;

    private static bool IsStorePath(string dir) => dir.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase);

    /// <summary>The identity of a set of conflicts: a stored confirmation counts while the key stays the same.</summary>
    public static string ConflictKey(IReadOnlyList<string> conflicts) => string.Join("\n", conflicts);

    private static string? EnsureConflictsConfirmed(string targetDir, InstallOptions o, string? latestOptiTag)
    {
        var conflicts = Conflicts(targetDir, o, latestOptiTag);
        if (conflicts.Count == 0) return null;
        var key = ConflictKey(conflicts);
        if (o.ConfirmedConflict != key) throw new InvalidOperationException(Loc.T("This_selection_needs_your_confirmation_first") + string.Join(" ", conflicts));
        return key;
    }

    /// <summary>The file names of the add-ons this run installs: they must not displace each other.</summary>
    private static IReadOnlySet<string> KeptAddonFiles(InstallOptions o)
    {
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (o.RenoDx) keep.Add(ComponentStore.RenoDxFile);
        if (o.Lecram) keep.UnionWith(ComponentStore.LecramFiles);
        if (o.Uplift) keep.UnionWith(ComponentStore.UpliftFiles);
        return keep;
    }

    private static void InstallOpti(Ctx ctx, string pkg, InstallOptions o, string? tag)
    {
        var m = ctx.M;
        var source = OptiSources.OfTag(tag);

        // The other source's package goes (its folder and files, not the ini and proxy this run replaces anyway); a build of the same source is updated in place.
        if (m.Opti && m.OptiTag is { } was && OptiSources.OfTag(was) != source)
        {
            RemoveOptiPackage(ctx, OptiSources.OfTag(was));
            Log.Info($"  {OptiSources.NameOf(was)} replaced by {source.Name}");
        }

        // Other proxies that are OptiScaler, plus files the fork no longer uses.
        foreach (var name in AppSettings.ProxyNames.Where(n => !n.Equals(o.Proxy, StringComparison.OrdinalIgnoreCase)))
        {
            var f = Path.Combine(ctx.Target, name);
            if (File.Exists(f) && IsOptiScaler(f)) Displace(ctx, f);
        }
        foreach (var name in LegacyFiles.Where(n => !source.ExtraFiles.Contains(n, StringComparer.OrdinalIgnoreCase)))
        {
            var f = Path.Combine(ctx.Target, name);
            if (File.Exists(f)) Displace(ctx, f);
        }

        Place(ctx, Path.Combine(pkg, "OptiScaler.dll"), Path.Combine(ctx.Target, o.Proxy));
        foreach (var name in source.ExtraFiles)
        {
            var extra = Path.Combine(pkg, name);
            if (File.Exists(extra)) Place(ctx, extra, Path.Combine(ctx.Target, name));
        }
        if (source.Flat) PlaceLooseFiles(ctx, pkg);

        foreach (var dir in source.PackageDirs)
        {
            var src = Path.Combine(pkg, dir);
            if (!Directory.Exists(src)) continue;
            var dest = Path.Combine(ctx.Target, dir);
            var owned = m.Dirs.Contains(ctx.Rel(dest), StringComparer.OrdinalIgnoreCase);
            if (owned || !Directory.Exists(dest))
            {
                if (!owned)
                {
                    m.AddDir(ctx.Rel(dest));
                    Persist(ctx);
                }
                MirrorDir(src, dest);
            }
            else
            {
                // Folder predates us (e.g. an earlier manual install): track file by file so uninstall leaves it as it was.
                foreach (var file in PackageFiles(src))
                    Place(ctx, file, Path.Combine(dest, Path.GetRelativePath(src, file)));
            }
        }

        var iniPath = Path.Combine(ctx.Target, "OptiScaler.ini");
        var releaseIni = File.ReadAllText(Path.Combine(pkg, "OptiScaler.ini"));
        string? currentIni = File.Exists(iniPath) ? File.ReadAllText(iniPath) : null;
        if (currentIni is not null && !m.Owns(ctx.Rel(iniPath))) Backup(ctx, iniPath, "file", copy: true);
        // Keys this build doesn't have are not written, and the ones an older build got from us go (F5 0.1.33 reads an old ForceHDR=true as HDR output on).
        bool Lacks(string id)
        {
            var slash = id.IndexOf('/');
            return slash > 0 && source.Lacks(id[..slash], id[(slash + 1)..], tag);
        }
        if (currentIni is not null && m.Owns(ctx.Rel(iniPath)) && m.OptiIni.Keys.Any(Lacks))
        {
            var cur = IniFile.Parse(currentIni);
            var dropped = new List<string>();
            foreach (var id in m.OptiIni.Keys.Where(Lacks).ToList())
            {
                var slash = id.IndexOf('/');
                if (string.Equals(cur.Get(id[..slash], id[(slash + 1)..]), m.OptiIni[id], StringComparison.OrdinalIgnoreCase))
                {
                    cur.Remove(id[..slash], id[(slash + 1)..]);
                    dropped.Add($"[{id[..slash]}] {id[(slash + 1)..]}={m.OptiIni[id]}");
                }
                m.OptiIni.Remove(id);
            }
            currentIni = cur.ToString();
            // Not mapped to the new HDR output keys on purpose: ForceHDR only set the colour space, HDR output does much more.
            if (dropped.Count > 0)
                Log.Info($"  OptiScaler {tag} doesn't read {string.Join(", ", dropped)} any more, removed from OptiScaler.ini"
                         + (dropped.Any(d => d.StartsWith("[HDR] ForceHDR", StringComparison.OrdinalIgnoreCase)) ? Loc.T("HDR_output_is_off_until_you") : ""));
        }
        var profile = ConfigProfile.WithRequired(o.Overrides, o);
        profile.RemoveAll(x => Lacks(x.Id));
        // Without a ReShade64.dll beside it, LoadReshade from the profile goes back to the release's value (off).
        if (!o.ReShade && !File.Exists(Path.Combine(ctx.Target, ComponentStore.ReShadeFile)))
            profile.RemoveAll(x => x.Id.Equals("Plugins/LoadReshade", StringComparison.OrdinalIgnoreCase));
        if (currentIni is not null && m.Owns(ctx.Rel(iniPath)) && m.OptiIni.Count == 0)
        {
            // Installs from 1.0.0 didn't record what they wrote; values still equal to the profile are ours.
            var cur = IniFile.Parse(currentIni);
            foreach (var ov in profile)
                if (string.Equals(cur.Get(ov.Section, ov.Key), ov.Value, StringComparison.OrdinalIgnoreCase)) m.OptiIni[ov.Id] = ov.Value;
        }
        var merged = ConfigProfile.Merge(releaseIni, currentIni, profile, o.CarryOverIni, m.OptiIni, o.OverwriteIni);
        if (!o.CarryOverIni && currentIni is not null && m.Owns(ctx.Rel(iniPath)) && merged.Text != currentIni) KeepPrevious(ctx, iniPath);
        if (!m.Owns(ctx.Rel(iniPath)))
        {
            m.AddFile(ctx.Rel(iniPath));
            Persist(ctx);
        }
        FileUtil.AtomicWriteText(iniPath, merged.Text);
        m.OptiIni = merged.Applied;
        Log.Info($"  {o.Proxy} ← {source.Name}, OptiScaler.ini merged");
    }

    /// <summary>
    /// Mainline OptiScaler goes next to the game's exe file by file, as its setup_windows.bat does it: every file at the top of the package
    /// except the proxy dll, the ini (merged separately), the setup scripts and the text files. Each is recorded, a game file of the same name is
    /// backed up first, and a file an older mainline build had that this one doesn't is removed again.
    /// </summary>
    private static void PlaceLooseFiles(Ctx ctx, string pkg)
    {
        var m = ctx.M;
        var names = Directory.EnumerateFiles(pkg).Select(f => Path.GetFileName(f)!).Where(IsLooseOptiFile).ToList();
        foreach (var gone in m.OptiLoose.Where(r => !names.Contains(r, StringComparer.OrdinalIgnoreCase)).ToList())
            RemoveOwned(ctx, ctx.Full(gone));
        m.OptiLoose.RemoveAll(r => !names.Contains(r, StringComparer.OrdinalIgnoreCase));
        foreach (var name in names)
        {
            var dest = Path.Combine(ctx.Target, name);
            Place(ctx, Path.Combine(pkg, name), dest);
            if (!m.OptiLoose.Contains(ctx.Rel(dest), StringComparer.OrdinalIgnoreCase)) m.OptiLoose.Add(ctx.Rel(dest));
        }
        Persist(ctx);
    }

    internal static bool IsLooseOptiFile(string name) =>
        !name.Equals("OptiScaler.dll", StringComparison.OrdinalIgnoreCase) && !name.Equals("OptiScaler.ini", StringComparison.OrdinalIgnoreCase)
        && !name.StartsWith("setup_", StringComparison.OrdinalIgnoreCase) && !name.StartsWith('!')
        && !name.EndsWith(".md", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase);

    /// <summary>Takes one source's own package out (its folders and loose or extra files), restoring what they replaced. Proxy and ini stay for the new build to replace.</summary>
    private static void RemoveOptiPackage(Ctx ctx, OptiSource source)
    {
        var m = ctx.M;
        foreach (var rel in m.OptiLoose.ToList()) RemoveOwned(ctx, ctx.Full(rel));
        m.OptiLoose.Clear();
        foreach (var name in source.ExtraFiles) RemoveOwned(ctx, Path.Combine(ctx.Target, name));
        foreach (var dir in source.PackageDirs.Where(d => !d.Equals("Licenses", StringComparison.OrdinalIgnoreCase)))
            RemoveOwnedDir(ctx, dir);
    }

    /// <summary>A folder of ours goes whole when the record owns it, file by file when it only owns some of its files.</summary>
    private static void RemoveOwnedDir(Ctx ctx, string dir)
    {
        var m = ctx.M;
        var rel = ctx.Rel(Path.Combine(ctx.Target, dir));
        if (m.Dirs.Remove(m.Dirs.FirstOrDefault(d => d.Equals(rel, StringComparison.OrdinalIgnoreCase)) ?? ""))
        {
            if (Directory.Exists(ctx.Full(rel))) Directory.Delete(ctx.Full(rel), true);
            return;
        }
        foreach (var f in m.Files.Where(f => f.StartsWith(rel + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)).ToList())
            RemoveOwned(ctx, ctx.Full(f));
    }

    /// <summary>
    /// ReShade.ini sits next to ReShade64.dll. ReShade's own settings stay; fresh mode clears the installed
    /// add-ons' sections before applying our profile. Otherwise user edits are kept unless overwrite is selected.
    /// <paramref name="addonEffects"/>: Add-on effects go to reshade-shaders\Shaders, which EffectSearchPaths must cover.
    /// <paramref name="lecram"/>: the Lecram build installed; Lecram keys it doesn't read are left out.
    /// </summary>
    private static void WriteReShadeIni(Ctx ctx, InstallOptions o, bool addonEffects, AddonBuild? lecram, string? mfgTag)
    {
        var lecramGen = lecram?.Generation;
        var path = Path.Combine(ctx.Target, "ReShade.ini");
        var rel = ctx.Rel(path);
        var exists = File.Exists(path);
        var original = exists ? File.ReadAllText(path) : null;
        var profile = ConfigProfile.Layer(o.ReShadeVulkan ? [.. o.ReShadeTemplate, .. ReShadeIniTemplate.VulkanExtras] : o.ReShadeTemplate, o.ReShadeOverrides)
            .Where(x => o.RenoDx || !RenoDxIni.IsRenoDx(x))
            .Where(x => !LecramIni.IsLecram(x) || o.Lecram && LecramIni.IsAvailable(x.Key.Trim(), lecramGen, lecram?.DetectedLabel))
            .Where(x => o.Uplift || !UpliftConfig.IsUplift(x))
            .Where(x => !IsMfgKey(x) || MfgConfig.Reads(x.Key, mfgTag)).ToList();
        // Without a version marker, NeuralUplift makes v11 treat even a fresh profile as v10 and reset its hook point.
        if (!o.CarryOverIni && o.Lecram && lecramGen == LecramGeneration.V11 &&
            profile.Any(x => LecramIni.IsLecram(x) && x.Key.Trim().Equals("NRHookPoint", StringComparison.OrdinalIgnoreCase)) &&
            profile.Any(x => LecramIni.IsLecram(x) && x.Key.Trim().Equals("NeuralUplift", StringComparison.OrdinalIgnoreCase)))
        {
            profile.RemoveAll(x => LecramIni.IsLecram(x) && x.Key.Trim().Equals("ConfigVersion", StringComparison.OrdinalIgnoreCase));
            profile.Add(new(LecramIni.Section, "ConfigVersion", "11"));
        }
        // Uplift's default is off; written as a profile value so turning it off in the overlay later sticks.
        if (o.Uplift)
        {
            profile.RemoveAll(x => UpliftConfig.IsUplift(x) && x.Key.Equals("Enabled", StringComparison.OrdinalIgnoreCase));
            profile.Add(new(UpliftConfig.Section, "Enabled", "1"));
        }
        // Next to ShortFuse's add-on a v11 build stands down unless told to observe (v12's auto runs beside it); the user's own ForeignNr wins.
        var explicitForeignNr = profile.Any(LecramIni.IsForeignNr);
        var observe = o.RenoDx && o.Lecram && !explicitForeignNr && !LecramIni.AutoRunsBesideForeignNr(lecramGen, lecram?.DetectedLabel);
        if (observe) profile.Add(new(LecramIni.Section, LecramIni.ForeignNrKey, "observe"));
        if (o.RenoDx)
        {
            var addons = EarlyAddons(IniFile.Parse(original ?? ""));
            addons.RemoveAll(a => ComponentStore.LegacyRenoDxFiles.Contains(a, StringComparer.OrdinalIgnoreCase));
            if (!addons.Contains(ComponentStore.RenoDxFile, StringComparer.OrdinalIgnoreCase)) addons.Add(ComponentStore.RenoDxFile);
            profile.RemoveAll(x => x.Id.Equals("ADDON/LoadFromDllMain", StringComparison.OrdinalIgnoreCase));
            profile.Add(new("ADDON", "LoadFromDllMain", string.Join(',', addons)));
        }

        // Keys an earlier version wrote for the wrong add-on go, unless the user changed them since.
        var cleaned = IniFile.Parse(original ?? "");
        var hadStale = false;
        if (!o.CarryOverIni)
        {
            if (o.RenoDx)
            {
                hadStale |= cleaned.RemoveSection(RenoDxIni.Section);
                hadStale |= cleaned.RemoveSection(RenoDxIni.PresetSection);
            }
            if (o.Lecram) hadStale |= cleaned.RemoveSection(LecramIni.Section);
            if (o.Uplift) hadStale |= cleaned.RemoveSection(UpliftConfig.Section);
        }
        // The section also held keys of a different add-on that older versions of this app wrote; Lecram's own keys stay.
        hadStale |= !o.Lecram && DropWrittenKeys(cleaned, ctx.M.ReShadeIni, LecramIni.Section);
        // A key written for a newer Lecram build goes when the game switches to a build that doesn't read it.
        hadStale |= o.Lecram && DropWrittenKeys(cleaned, ctx.M.ReShadeIni, LecramIni.Section, k => !LecramIni.IsAvailable(k, lecramGen, lecram?.DetectedLabel));
        hadStale |= !o.Uplift && DropWrittenKeys(cleaned, ctx.M.ReShadeIni, UpliftConfig.Section);
        // Uplift saves Enabled=0 itself; until we have written Enabled once, that is its default, not the user's choice.
        if (o.Uplift && !ctx.M.ReShadeIni.ContainsKey($"{UpliftConfig.Section}/Enabled"))
            hadStale |= cleaned.Remove(UpliftConfig.Section, "Enabled");
        // The add-on writes ForeignNr=yield itself on first run; that is its default, not a choice, so it makes way for observe.
        if (observe && string.Equals(cleaned.Get(LecramIni.Section, LecramIni.ForeignNrKey), "yield", StringComparison.OrdinalIgnoreCase))
            hadStale |= cleaned.Remove(LecramIni.Section, LecramIni.ForeignNrKey);
        // observe was only needed next to ShortFuse's add-on, and only for a v11 build.
        if (o.Lecram && !observe && !explicitForeignNr)
            hadStale |= DropWrittenKeys(cleaned, ctx.M.ReShadeIni, LecramIni.Section, k => k.Equals(LecramIni.ForeignNrKey, StringComparison.OrdinalIgnoreCase));
        hadStale |= DropWrittenKeys(cleaned, ctx.M.ReShadeIni, RenoDxIni.Section, RenoDxIni.IsPresetKey);
        if (o.CarryOverIni && o.Lecram && lecramGen == LecramGeneration.V11 &&
            profile.Any(x => LecramIni.IsLecram(x) && x.Key.Trim().Equals("NRHookPoint", StringComparison.OrdinalIgnoreCase)))
            hadStale |= LecramIni.MigrateToV11(cleaned);
        var needsEffectPath = addonEffects && UpliftConfig.EffectSearchPathsFor(cleaned.Get("GENERAL", "EffectSearchPaths"), ctx.Target) is not null;
        if (profile.Count == 0 && ctx.M.ReShadeIni.Count == 0 && !hadStale && !needsEffectPath) return;

        var current = hadStale ? cleaned.ToString() : original;
        var merged = ConfigProfile.Merge(current ?? "", current, profile, carryOver: true, ctx.M.ReShadeIni,
            overwrite: o.OverwriteIni || !o.CarryOverIni);
        if (o.RenoDx)
        {
            var ini = IniFile.Parse(merged.Text);
            var early = profile.First(x => x.Id == "ADDON/LoadFromDllMain");
            ini.Set(early.Section, early.Key, early.Value);
            merged.Applied[early.Id] = early.Value;
            merged = merged with { Text = ini.ToString() };
        }
        // Not recorded as a profile value: the folder is ReShade's standard one and stays covered when Uplift goes.
        if (addonEffects && IniFile.Parse(merged.Text) is var withPaths
            && UpliftConfig.EffectSearchPathsFor(withPaths.Get("GENERAL", "EffectSearchPaths"), ctx.Target) is { } paths)
        {
            withPaths.Set("GENERAL", "EffectSearchPaths", paths);
            merged = merged with { Text = withPaths.ToString() };
        }
        if (original == merged.Text) { ctx.M.ReShadeIni = merged.Applied; return; }

        if (exists && !ctx.M.Owns(rel) && ctx.M.BackupOf(rel) is null) Backup(ctx, path, "file", copy: true);
        if (!exists) RecordNew(ctx, rel);
        FileUtil.AtomicWriteText(path, merged.Text);
        ctx.M.ReShadeIni = merged.Applied;
    }

    private static List<string> EarlyAddons(IniFile ini) =>
        (ini.Get("ADDON", "LoadFromDllMain") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    /// <summary>Removes keys of <paramref name="section"/> (only those matching <paramref name="keyFilter"/>, if given) that still hold the value we wrote, and forgets all we wrote there.</summary>
    private static bool DropWrittenKeys(IniFile ini, Dictionary<string, string> applied, string section, Func<string, bool>? keyFilter = null)
    {
        var dropped = false;
        foreach (var (id, value) in applied.ToList())
        {
            var slash = id.IndexOf('/');
            if (slash <= 0 || !id[..slash].Equals(section, StringComparison.OrdinalIgnoreCase)) continue;
            var key = id[(slash + 1)..];
            if (keyFilter is not null && !keyFilter(key)) continue;
            if (string.Equals(ini.Get(section, key), value, StringComparison.OrdinalIgnoreCase)) dropped |= ini.Remove(section, key);
            applied.Remove(id);
        }
        return dropped;
    }

    /// <summary>
    /// The install no longer has the RenoDX add-on: take it out (restoring what it replaced), our entry out of the
    /// early-load list and the settings we wrote for it out of ReShade.ini.
    /// </summary>
    private static void RemoveRenoDx(Ctx ctx)
    {
        var m = ctx.M;
        foreach (var name in new[] { ComponentStore.RenoDxFile }.Concat(ComponentStore.LegacyRenoDxFiles))
            RemoveOwned(ctx, Path.Combine(ctx.Target, name));
        var path = Path.Combine(ctx.Target, "ReShade.ini");
        if (File.Exists(path))
        {
            var ini = IniFile.Load(path);
            var addons = EarlyAddons(ini);
            var kept = addons.Where(a => !a.Equals(ComponentStore.RenoDxFile, StringComparison.OrdinalIgnoreCase)
                                         && !ComponentStore.LegacyRenoDxFiles.Contains(a, StringComparer.OrdinalIgnoreCase)).ToList();
            var changed = kept.Count != addons.Count;
            if (changed)
            {
                if (kept.Count == 0) ini.Remove("ADDON", "LoadFromDllMain");
                else ini.Set("ADDON", "LoadFromDllMain", string.Join(',', kept));
                if (kept.Count == 0) m.ReShadeIni.Remove("ADDON/LoadFromDllMain");
                else if (m.ReShadeIni.ContainsKey("ADDON/LoadFromDllMain")) m.ReShadeIni["ADDON/LoadFromDllMain"] = string.Join(',', kept);
            }
            changed |= DropWrittenKeys(ini, m.ReShadeIni, RenoDxIni.Section);
            changed |= DropWrittenKeys(ini, m.ReShadeIni, RenoDxIni.PresetSection);
            if (changed) ini.Save(path);
        }
        m.RenoDx = false;
        m.RenoDxTag = null;
        m.RenoDxId = null;
        Log.Info($"  {ComponentStore.RenoDxFile} removed");
    }

    /// <summary>
    /// The install no longer has Lecram's add-on: take the file we placed out (restoring what it replaced) and the
    /// settings we wrote for it out of ReShade.ini.
    /// </summary>
    private static void RemoveLecram(Ctx ctx)
    {
        var m = ctx.M;
        foreach (var name in ComponentStore.LecramFiles)
            RemoveOwned(ctx, Path.Combine(ctx.Target, name));
        RemoveLecramHost(ctx);
        var path = Path.Combine(ctx.Target, "ReShade.ini");
        if (File.Exists(path))
        {
            var ini = IniFile.Load(path);
            if (DropWrittenKeys(ini, m.ReShadeIni, LecramIni.Section)) ini.Save(path);
        }
        m.Lecram = false;
        m.LecramTag = null;
        m.LecramId = null;
        m.LecramFile = null;
        Log.Info("  Lecram's DLSS5 add-on removed");
    }

    /// <summary>
    /// Places the 32-bit add-on and NR's host folder from the build's folder <paramref name="buildDir"/> beside the game's ReShade, as the
    /// author's INSTALL.txt asks: the whole set, whatever the game. ReShade loads only the add-on that matches the game's bitness and NR
    /// starts its host only for the games it relays, so a 64-bit Direct3D 11 game with in-game MSAA (which the app can't see) is covered
    /// too. A host folder that wasn't there is ours as a whole, so the ReShade.ini and log NR's host writes in it leave with it; one that
    /// was there (a hand install) is changed file by file and its originals come back on removal.
    /// </summary>
    private static void PlaceLecramHost(Ctx ctx, string buildDir)
    {
        var dir = Path.Combine(ctx.Target, ComponentStore.LecramHostDir);
        var rel = ctx.Rel(dir);
        if (!Directory.Exists(dir) && !ctx.M.Dirs.Contains(rel, StringComparer.OrdinalIgnoreCase))
        {
            ctx.M.AddDir(rel);
            Persist(ctx);
        }
        foreach (var file in ComponentStore.LecramHostFiles) Place(ctx, Path.Combine(buildDir, file), Path.Combine(ctx.Target, file));
        Log.Info($"  {ComponentStore.Lecram32File} and NR's host ({ComponentStore.LecramHostDir}) placed");
    }

    /// <summary>Takes out the 32-bit add-on and NR's host we placed (restoring what they replaced), and the host folder when it is ours.</summary>
    private static void RemoveLecramHost(Ctx ctx)
    {
        var placed = ComponentStore.LecramHostFiles.Any(f => ctx.M.Owns(ctx.Rel(Path.Combine(ctx.Target, f))));
        foreach (var file in ComponentStore.LecramHostFiles) RemoveOwned(ctx, Path.Combine(ctx.Target, file));
        var dir = Path.Combine(ctx.Target, ComponentStore.LecramHostDir);
        if (ctx.M.Dirs.FirstOrDefault(d => d.Equals(ctx.Rel(dir), StringComparison.OrdinalIgnoreCase)) is { } owned)
        {
            FileUtil.DeleteDirectory(dir);
            ctx.M.Dirs.Remove(owned);
            Persist(ctx);
        }
        if (placed) Log.Info($"  {ComponentStore.Lecram32File} and NR's host ({ComponentStore.LecramHostDir}) removed");
    }

    /// <summary>The install no longer has MFG Unlock: take the add-on or the standalone out (restoring what it replaced).</summary>
    private static void RemoveMfg(Ctx ctx)
    {
        RemoveOwned(ctx, Path.Combine(ctx.Target, ComponentStore.MfgFile));
        RemoveMfgStandalone(ctx);
        ctx.M.Mfg = false;
        ctx.M.MfgTag = null;
        Log.Info($"  {ComponentStore.MfgFile} removed");
    }

    /// <summary>
    /// Takes the standalone out (restoring what its name held) and the keys we wrote into MFGUnlock-Core.ini, as an add-on's keys leave
    /// ReShade.ini; the ini itself, the core's log and its folder under %LOCALAPPDATA%\MFGUnlock stay (docs/addons/mfg-unlock.md).
    /// </summary>
    private static void RemoveMfgStandalone(Ctx ctx)
    {
        if (ctx.M.MfgStandalone is not { } name) return;
        RemoveOwned(ctx, Path.Combine(ctx.Target, name));
        var path = Path.Combine(ctx.Target, MfgRoute.CoreIni);
        if (File.Exists(path))
        {
            var ini = IniFile.Load(path);
            var changed = DropWrittenKeys(ini, ctx.M.MfgCoreIni, MfgConfig.Section);
            changed |= DropWrittenKeys(ini, ctx.M.MfgCoreIni, MfgRoute.CoreSection);
            if (changed) FileUtil.AtomicWriteText(path, ini.ToString());
        }
        ctx.M.MfgCoreIni.Clear();
        ctx.M.MfgStandalone = null;
        Persist(ctx);
        Log.Info($"  MFG Unlock standalone ({name}) removed");
    }

    private static bool IsMfgKey(IniOverride x) => x.Section.Trim().Equals(MfgConfig.Section, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The standalone's keys: the <c>[RenoDX.MFGUnlock]</c> part of the ReShade.ini profile (template and overrides; the add-on reads them
    /// from the core's ini there, ReShadeGetConfigValue with no runtime), and "Load MFG Unlock early" as <c>[MFGUNLOCK] EarlyLoad=1</c>,
    /// which 1.13.0's DllMain reads. ReShade's LoadFromDllMain is never written there: in the core's ini it named a stale file.
    /// </summary>
    internal static List<IniOverride> MfgCoreProfile(InstallOptions o, string? mfgTag)
    {
        var layered = ConfigProfile.Layer(o.ReShadeTemplate, o.ReShadeOverrides);
        var profile = layered.Where(x => IsMfgKey(x) && MfgConfig.Reads(x.Key, mfgTag)).ToList();
        if (layered.Any(x => x.Id.Equals("ADDON/LoadFromDllMain", StringComparison.OrdinalIgnoreCase)
                             && x.Value.Split(',', StringSplitOptions.TrimEntries).Contains(ComponentStore.MfgFile, StringComparer.OrdinalIgnoreCase)))
            profile.Add(new(MfgRoute.CoreSection, MfgRoute.EarlyLoadKey, "1"));
        return profile;
    }

    /// <summary>
    /// MFGUnlock-Core.ini beside the exe, merged like ReShade.ini (<see cref="WriteReShadeIni"/>): a value the add-on's panel or the user set
    /// wins unless it is still the one we wrote; keys we wrote that the profile dropped go while they hold our value.
    /// </summary>
    private static void WriteMfgCoreIni(Ctx ctx, InstallOptions o, string? mfgTag)
    {
        var path = Path.Combine(ctx.Target, MfgRoute.CoreIni);
        var rel = ctx.Rel(path);
        var exists = File.Exists(path);
        var original = exists ? File.ReadAllText(path) : null;
        var profile = MfgCoreProfile(o, mfgTag);
        var wanted = profile.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var cleaned = IniFile.Parse(original ?? "");
        var hadStale = DropWrittenKeys(cleaned, ctx.M.MfgCoreIni, MfgConfig.Section, k => !wanted.Contains($"{MfgConfig.Section}/{k}"));
        hadStale |= DropWrittenKeys(cleaned, ctx.M.MfgCoreIni, MfgRoute.CoreSection, k => !wanted.Contains($"{MfgRoute.CoreSection}/{k}"));
        if (profile.Count == 0 && ctx.M.MfgCoreIni.Count == 0 && !hadStale) return;

        var current = hadStale ? cleaned.ToString() : original;
        var merged = ConfigProfile.Merge(current ?? "", current, profile, carryOver: true, ctx.M.MfgCoreIni, overwrite: o.OverwriteIni || !o.CarryOverIni);
        if (original == merged.Text) { ctx.M.MfgCoreIni = merged.Applied; return; }

        if (exists && !ctx.M.Owns(rel) && ctx.M.BackupOf(rel) is null) Backup(ctx, path, "file", copy: true);
        if (!exists) RecordNew(ctx, rel);
        FileUtil.AtomicWriteText(path, merged.Text);
        ctx.M.MfgCoreIni = merged.Applied;
    }

    /// <summary>OptiScaler mode without ReShade any more: take out the ReShade64.dll we placed (restoring what it replaced).</summary>
    private static void RemoveReShade(Ctx ctx)
    {
        RemoveOwned(ctx, Path.Combine(ctx.Target, ComponentStore.ReShadeFile));
        ctx.M.ReShade = false;
        ctx.M.ReShadeSha = null;
        Log.Info($"  {ComponentStore.ReShadeFile} removed");
    }

    private static void RemoveUplift(Ctx ctx)
    {
        foreach (var rel in ComponentStore.UpliftFiles) RemoveOwned(ctx, Path.Combine(ctx.Target, rel));
        var path = Path.Combine(ctx.Target, "ReShade.ini");
        if (File.Exists(path))
        {
            var ini = IniFile.Load(path);
            if (DropWrittenKeys(ini, ctx.M.ReShadeIni, UpliftConfig.Section)) ini.Save(path);
        }
        ctx.M.Uplift = false;
        ctx.M.UpliftTag = null;
    }

    /// <summary>A file we are about to create is recorded (and saved) first, so a run stopped part-way never leaves it unrecorded.</summary>
    private static void RecordNew(Ctx ctx, string rel)
    {
        ctx.M.AddFile(rel);
        Persist(ctx);
    }

    /// <summary>
    /// Fresh mode is about to rebuild a config whose original is already saved (or that we created), which would drop the
    /// user's edits since: the version it replaces is kept as .dlssupdater\previous\&lt;name&gt;, one copy per file.
    /// </summary>
    private static void KeepPrevious(Ctx ctx, string path)
    {
        var dest = Path.Combine(InstallManifest.DirFor(ctx.Target), PreviousDir, Path.GetFileName(path));
        if (FileUtil.LinkBelow(ctx.Target, dest) is { } link) throw new InvalidOperationException(Loc.F("Couldn_t_keep_a_copy_of", Path.GetFileName(path), link, InstallManifest.DirName));
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        FileUtil.ClearReadOnly(dest);
        FileUtil.AtomicCopy(path, dest);
        FileUtil.ClearReadOnly(dest);
        Log.Info($"  previous {Path.GetFileName(path)} kept in {Path.Combine(InstallManifest.DirName, PreviousDir)}");
    }

    private const string PreviousDir = "previous";

    /// <summary>Files of the DFC set (not the cfg) this install placed, as full paths; records older than DfcFiles by name.</summary>
    private static List<string> OwnedDfcFiles(Ctx ctx) =>
        ctx.M.Files.Where(e => ctx.M.DfcFiles.Contains(e, StringComparer.OrdinalIgnoreCase)
                               || (FileUtil.IsUnder(ctx.Full(e), ctx.Target) && ComponentStore.IsDfcPackagePath(Path.GetRelativePath(ctx.Target, ctx.Full(e)))))
            .Select(ctx.Full)
            .ToList();

    /// <summary>Takes out Deep Fried Chicken's files we placed (restoring what they replaced).</summary>
    private static void RemoveDfc(Ctx ctx)
    {
        foreach (var full in OwnedDfcFiles(ctx).Append(Path.Combine(ctx.Target, ComponentStore.DfcConfigFile)))
            RemoveOwned(ctx, full);
        RemoveDfcRuntimes(ctx, keep: []);
        // A cfg that was already there and changed by us is not owned, but its original is saved.
        if (ctx.M.BackupOf(ctx.Rel(Path.Combine(ctx.Target, ComponentStore.DfcConfigFile))) is { } b)
        {
            Restore(ctx, b);
            ctx.M.Backups.Remove(b);
        }
        ctx.M.DfcCfg.Clear();
        ctx.M.DfcFiles.Clear();
        ctx.M.Dfc = false;
        ctx.M.DfcTag = null;
        ctx.M.DfcId = null;
        Log.Info($"  {ComponentStore.DfcFile} removed");
    }

    /// <summary>Takes out the runtimes placed for DFC except <paramref name="keep"/>, restoring what they replaced.</summary>
    private static void RemoveDfcRuntimes(Ctx ctx, IReadOnlyCollection<string> keep)
    {
        foreach (var rel in ctx.M.DfcRuntimes.Where(r => !keep.Contains(r, StringComparer.OrdinalIgnoreCase)).ToList())
        {
            if (ctx.M.Owns(rel)) Log.Info($"  removed {rel} (placed for Deep Fried Chicken)");
            RemoveOwned(ctx, ctx.Full(rel));
            ctx.M.DfcRuntimes.Remove(rel);
        }
    }

    /// <summary>
    /// Whether the game ships DLSS Super Resolution itself (nvngx_dlss.dll or Streamline's sl.dlss.dll), not counting the
    /// copies an install of ours added beside the exe (for DFC, or OptiScaler's "add missing DLSS").
    /// </summary>
    public static bool HasNativeDlss(GameInfo game, InstallManifest? m, string targetDir) =>
        game.Dlss.Concat(game.Streamline)
            .Where(d => GameInfo.FeatureOf(d) == GameFeatures.SR)
            .Any(d => m is null || !OwnedBy(m, d.Path, targetDir, game.Root));

    private static bool OwnedBy(InstallManifest m, string path, string targetDir, string root)
    {
        if (string.IsNullOrEmpty(path)) return false;
        // A DLSS update replaces the game's own file: ours now, but the backed-up original makes the game native.
        try
        {
            var rel = InstallManifest.Entry(FileUtil.Normalize(path), FileUtil.Normalize(targetDir), FileUtil.Normalize(root));
            return m.Owns(rel) && m.BackupOf(rel) is null;
        }
        catch (UnsafeManifestException) { return false; }
    }

    /// <summary>Another NR injector next to OptiScaler's DLSSNR would run the model twice: move the ones we don't own away.</summary>
    private static void DisplaceForeignNrAddons(Ctx ctx, params string[] names)
    {
        foreach (var name in names.Where(n => ctx.Keep?.Contains(n) != true))
        {
            var f = Path.Combine(ctx.Target, name);
            if (File.Exists(f) && !ctx.M.Owns(ctx.Rel(f))) Displace(ctx, f);
        }
    }

    /// <summary>Checks the game's Streamline / DLSS-G against MFG Unlock, with the DLSS update this run applies.</summary>
    internal static MfgPlan PlanMfg(GameInfo game, InstallOptions o, IReadOnlyDictionary<string, string>? dlss, Version? sdk)
    {
        var fg = game.FgVersion;
        if (o.Dlss && dlss is not null && dlss.TryGetValue("nvngx_dlssg.dll", out var src) && FileUtil.ReadVersion(src) is { } newFg)
            fg = o.DlssTag is not null || fg is null || newFg > fg ? newFg : fg;
        var dynamic = o.ReShadeOverrides.Any(x => x.Section.Equals("RenoDX.MFGUnlock", StringComparison.OrdinalIgnoreCase)
                                                && x.Key.Equals("DynamicMFG", StringComparison.OrdinalIgnoreCase) && x.Value == "1");
        return MfgCompat.Plan(game.Streamline, fg, sdk, o.Streamline, dynamic, o.RenoDx || o.Lecram);
    }

    /// <summary>
    /// OptiScaler's own MFG unlock must not run together with the MFG Unlock add-on. Builds up to F5 0.1.32 (and OptiScaler-NR)
    /// have [DLSSG] AdaMfgUnlock / AmpereMfgUnlock, F5 0.1.33 has none, F5 0.1.34 has [MFGUnlock] XeFG / RTX40 / RTX2030; all
    /// ship off. With the add-on in play a run that sets up OptiScaler writes the build's keys as off unless the user sets them:
    /// an override or a value they changed in the ini wins and shows up as a conflict.
    /// </summary>
    internal static readonly (string Section, string Key)[] MfgConflictKeys =
        [("DLSSG", "AdaMfgUnlock"), ("DLSSG", "AmpereMfgUnlock"), .. OptiSources.MfgUnlockKeys.Select(k => ("MFGUnlock", k))];

    /// <summary>The unlock keys the build behind <paramref name="optiTag"/> has; all of them when the build is unknown.</summary>
    private static IEnumerable<(string Section, string Key)> MfgKeysOf(string? optiTag) =>
        optiTag is null ? MfgConflictKeys : MfgConflictKeys.Where(k => !OptiSources.OfTag(optiTag).Lacks(k.Section, k.Key, optiTag));

    /// <summary>
    /// [DLSSG] keys are true/false (1 counts as on). [MFGUnlock] keys follow F5's MfgUnlock::ParseMode: true/on and detect run the
    /// unlock; auto, empty, false/off and anything else leave it off.
    /// </summary>
    private static bool IsUnlockOn(string section, string? value) =>
        value is not null && (section.Equals("MFGUnlock", StringComparison.OrdinalIgnoreCase)
            ? value.Equals("true", StringComparison.OrdinalIgnoreCase) || value.Equals("on", StringComparison.OrdinalIgnoreCase) || value.Equals("detect", StringComparison.OrdinalIgnoreCase)
            : value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1");

    private static bool MfgAddonInPlay(string targetDir, InstallOptions o) =>
        !o.ReShadeOnly && (o.Mfg || (o.KeepMfg && o.Opti && InstallManifest.Read(targetDir)?.Mfg == true));

    private static InstallOptions WithMfgDefaults(string targetDir, InstallOptions o, string? optiTag)
    {
        if (!o.Opti || !MfgAddonInPlay(targetDir, o)) return o;
        var ours = MfgKeysOf(optiTag)
            .Where(k => !o.Overrides.Any(x => x.Section.Equals(k.Section, StringComparison.OrdinalIgnoreCase) && x.Key.Equals(k.Key, StringComparison.OrdinalIgnoreCase)))
            .Select(k => new IniOverride(k.Section, k.Key, "false"));
        return o with { Overrides = [.. ours, .. o.Overrides] };
    }

    private static string? MfgUnlockConflict(string targetDir, InstallOptions o, string? optiTag)
    {
        if (!MfgAddonInPlay(targetDir, o)) return null;
        var iniPath = Path.Combine(targetDir, "OptiScaler.ini");
        var record = InstallManifest.Read(targetDir);
        // An MFG-only update still runs next to the OptiScaler already in the game.
        if (!o.Opti) { if (!File.Exists(iniPath)) return null; o = o with { Overrides = [], CarryOverIni = true }; optiTag = record?.OptiTag; }
        var current = o.CarryOverIni && File.Exists(iniPath) ? File.ReadAllText(iniPath) : null;
        var effective = IniFile.Parse(ConfigProfile.Merge(current ?? "", current, o.Overrides, o.CarryOverIni, record?.OptiIni, o.OverwriteIni).Text);
        // One section tag per group keeps the 3.0.0 text ("[DLSSG] AdaMfgUnlock, AmpereMfgUnlock"): it is the conflict key stored confirmations match.
        var on = MfgKeysOf(optiTag).Where(k => IsUnlockOn(k.Section, effective.Get(k.Section, k.Key)))
            .GroupBy(k => k.Section).Select(g => $"[{g.Key}] {string.Join(", ", g.Select(k => k.Key))}").ToList();
        return on.Count == 0 ? null
            : Loc.F("OptiScaler_s_built_in_MFG_unlock", string.Join(", ", on));
    }

    /// <summary>Copies the package folder in place, skipping unchanged files and docs (the licence texts in Licenses stay, mainline's are .md).</summary>
    private static IEnumerable<string> PackageFiles(string src) =>
        Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(src).Equals("Licenses", StringComparison.OrdinalIgnoreCase));

    private static void MirrorDir(string src, string dest)
    {
        foreach (var file in PackageFiles(src))
        {
            var target = Path.Combine(dest, Path.GetRelativePath(src, file));
            if (FileUtil.SameFile(file, target)) continue;
            FileUtil.AtomicCopy(file, target);
        }
    }

    /// <summary>
    /// Replaces every sl.*.dll the game ships with the same file from one Streamline release, so the set
    /// never mixes versions. Plugins the SDK doesn't have (rare, game-specific) are left alone and logged.
    /// </summary>
    private static void SwapStreamline(Ctx ctx, string slDir)
    {
        var m = ctx.M;
        var scan = new GameInfo { Root = ctx.Root };
        GameInspector.Inspect(scan);
        if (ClaimedByOtherInstalls(ctx, scan, Loc.T("Streamline_files")) is not { } claimed) return;
        foreach (var dll in scan.Streamline)
        {
            var rel = ctx.Rel(dll.Path);
            var src = Path.Combine(slDir, dll.Name);
            if (!File.Exists(src))
            {
                Log.Info($"  {rel}: not in the Streamline SDK, left as is");
                continue;
            }
            if (FileUtil.SameFile(src, dll.Path)) continue;
            if (LeftToOtherInstall(ctx, claimed, dll.Path)) continue;
            var entry = m.BackupOf(rel);
            var ours = entry?.InstalledSha is { } s && s == HashCache.Get(dll.Path);
            Replace(ctx, src, dll.Path, ours ? null : "streamline", installedSha: HashCache.Get(src));
            Log.Info($"  {rel}: {FileUtil.Format(dll.Version)} → {FileUtil.Format(FileUtil.ReadVersion(src))}");
        }
    }

    /// <summary>
    /// <paramref name="replace"/>: update every DLSS dll the game has. <paramref name="addMissing"/>: give OptiScaler an
    /// nvngx_dlss.dll when the game ships none (or only the one we added earlier, which is then kept current).
    /// </summary>
    private static void SwapDlss(Ctx ctx, IReadOnlyDictionary<string, string> latest, bool replace, bool addMissing, bool exact = false)
    {
        var m = ctx.M;
        var scan = new GameInfo { Root = ctx.Root };
        GameInspector.Inspect(scan);
        var claimed = replace ? ClaimedByOtherInstalls(ctx, scan, Loc.T("DLSS_files_2")) : null;

        foreach (var dll in claimed is not null ? scan.Dlss : [])
        {
            if (FileUtil.IsUnder(dll.Path, InstallManifest.DirFor(ctx.Target))) continue;
            if (!latest.TryGetValue(dll.Name, out var src)) continue;
            var newVer = FileUtil.ReadVersion(src);
            var rel = ctx.Rel(dll.Path);
            // Latest: only ever upgrade. Pinned: move to exactly that version, up or down.
            if (dll.Version is not null && newVer is not null && (exact ? dll.Version == newVer : dll.Version >= newVer)) continue;
            if (LeftToOtherInstall(ctx, claimed!, dll.Path)) continue;

            var srcSha = HashCache.Get(src);
            var entry = m.BackupOf(rel);
            var ours = m.Owns(rel) || (entry?.InstalledSha is { } s && s == HashCache.Get(dll.Path));
            Replace(ctx, src, dll.Path, ours ? null : "dlss", installedSha: srcSha);
            Log.Info($"  {rel}: {FileUtil.Format(dll.Version)} → {FileUtil.Format(newVer)}");
        }

        var sr = scan.Dlss.Where(d => d.Name.Equals("nvngx_dlss.dll", StringComparison.OrdinalIgnoreCase)).ToList();
        if (addMissing && latest.TryGetValue("nvngx_dlss.dll", out var srSrc) && sr.All(d => m.Owns(ctx.Rel(d.Path))))
        {
            var dest = Path.Combine(ctx.Target, "nvngx_dlss.dll");
            var had = File.Exists(dest);
            if (had && FileUtil.SameFile(srSrc, dest)) return;
            Place(ctx, srSrc, dest);
            Log.Info($"  {(had ? "updated" : "added")} {ctx.Rel(dest)}");
        }
    }

    /// <summary>
    /// Game files (by full path) another install folder of this game has placed or backed up, with that folder. Swapping
    /// one from here would save that install's copy as the original, and uninstalling both would then lose the real one.
    /// The swap scans the whole game (DLSS often sits in an engine folder, not beside the exe), so such files are left to
    /// the install that holds them. Null when another install's record can't be read or is unsafe: then nobody can tell
    /// which files it holds, and the swap is skipped (logged with <paramref name="what"/>).
    /// </summary>
    private static Dictionary<string, string>? ClaimedByOtherInstalls(Ctx ctx, GameInfo scan, string what)
    {
        var claimed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in scan.Installs.Select(FileUtil.Normalize).Where(d => !d.Equals(ctx.Target, StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                var other = InstallManifest.Read(dir);
                if (other is null) continue;
                other.Contain(dir, ctx.Root);
                foreach (var entry in other.Files.Concat(other.Backups.Select(b => b.Original)))
                    claimed.TryAdd(InstallManifest.Resolve(entry, dir, ctx.Root), dir);
            }
            catch (Exception ex) when (ex is InvalidDataException or UnsafeManifestException)
            {
                Log.Warn($"  {what} left as they are: the install record in {dir} can't be used ({ex.Message}), so it is unclear " +
                         "which game files that install holds. Repair or uninstall that install, then update again.");
                return null;
            }
        }
        return claimed;
    }

    /// <summary>True when another install holds <paramref name="full"/> and this one has no claim on it.</summary>
    private static bool LeftToOtherInstall(Ctx ctx, Dictionary<string, string> claimed, string full)
    {
        var rel = ctx.Rel(full);
        if (ctx.M.Owns(rel) || ctx.M.BackupOf(rel) is not null || !claimed.TryGetValue(FileUtil.Normalize(full), out var dir)) return false;
        Log.Info($"  {rel}: managed by the install in {dir}, left to it");
        return true;
    }

    /// <summary>Puts <paramref name="src"/> at <paramref name="dest"/>, backing up anything we don't own.</summary>
    private static void Place(Ctx ctx, string src, string dest)
    {
        var rel = ctx.Rel(dest);
        if (File.Exists(dest) && ctx.M.Owns(rel) && FileUtil.SameFile(src, dest)) return;
        Replace(ctx, src, dest, ctx.M.Owns(rel) ? null : "file", own: true);
    }

    /// <summary>
    /// Puts <paramref name="src"/> at <paramref name="dest"/> so the game never goes without the file: the copy is staged
    /// beside it first, the original is saved to the backup (<paramref name="backupKind"/>; null = ours, not saved) and the
    /// copy then takes its place in one rename. A failure leaves <paramref name="dest"/> and the record as they were.
    /// The record of the swap (<paramref name="own"/>: the file is ours from now on; <paramref name="installedSha"/>: the
    /// hash of the file we put in place) is saved before the rename. A run killed part-way then leaves no original that the
    /// record doesn't know, and no newly placed file the record would back up as an original next time; only a file that
    /// was already ours under a reused entry can, in the moment between that save and the rename, look changed by the game.
    /// </summary>
    private static void Replace(Ctx ctx, string src, string dest, string? backupKind, bool own = false, string? installedSha = null)
    {
        var tmp = FileUtil.StageCopy(src, dest);
        var m = ctx.M;
        var rel = ctx.Rel(dest);
        var backedUp = backupKind is not null && File.Exists(dest);
        var entry = m.BackupOf(rel);
        var oldSha = entry?.InstalledSha;
        var wasOwned = m.Owns(rel);
        try
        {
            if (backedUp) Backup(ctx, dest, backupKind!, copy: true);
            var changed = backedUp;
            if (own && !wasOwned) { m.AddFile(rel); changed = true; }
            if (installedSha is not null && m.BackupOf(rel) is { } b && b.InstalledSha != installedSha) { b.InstalledSha = installedSha; changed = true; }
            if (changed) Persist(ctx);
            FileUtil.CommitStaged(tmp, dest);
        }
        catch
        {
            FileUtil.TryDeleteFile(tmp);
            // The original never left. A backup entry made for this swap goes again; a reused one now holds that same original.
            if (entry is null && backedUp && m.BackupOf(rel) is { } made)
            {
                FileUtil.TryDeleteFile(Path.Combine(ctx.BackupDir, made.Backup));
                m.Backups.Remove(made);
            }
            // A reused entry keeps its hash: if the copy into the backup failed, the backup still holds the older original.
            else if (entry is not null) entry.InstalledSha = oldSha;
            if (own && !wasOwned) m.Files.RemoveAll(f => f.Equals(rel, StringComparison.OrdinalIgnoreCase));
            TryPersist(ctx);
            throw;
        }
    }

    /// <summary>Saves the record now, so what is on disk and what it says never drift apart if the run stops here.</summary>
    private static void Persist(Ctx ctx)
    {
        if (ctx.M.IsEmpty) FileUtil.DeleteFile(InstallManifest.PathFor(ctx.Target));
        else ctx.M.Save(ctx.Target);
    }

    private static void TryPersist(Ctx ctx)
    {
        try { Persist(ctx); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Install record in {ctx.Target} not saved: {ex.Message}"); }
    }

    /// <summary>
    /// Switching to ReShade-only: takes out everything an earlier OptiScaler install of ours put here (proxy, package
    /// folders, OptiScaler.ini, ReShade64.dll, DLSSNR) and puts back what those files replaced.
    /// </summary>
    private static void RemoveOpti(Ctx ctx, string newProxy, bool keepNr)
    {
        var m = ctx.M;
        if (m.Mode == InstallMode.OptiScaler && m.Opti && m.Proxy is { } p && !p.Equals(newProxy, StringComparison.OrdinalIgnoreCase))
            RemoveOwned(ctx, Path.Combine(ctx.Target, p));
        foreach (var dir in PackageDirs) RemoveOwnedDir(ctx, dir);
        foreach (var rel in m.OptiLoose.ToList()) RemoveOwned(ctx, ctx.Full(rel));
        m.OptiLoose.Clear();
        foreach (var name in new[] { "OptiScaler.ini", ComponentStore.ReShadeFile, ComponentStore.DlssNrFile })
            if (!keepNr || name != ComponentStore.DlssNrFile) RemoveOwned(ctx, Path.Combine(ctx.Target, name));
        foreach (var name in OptiSources.All.SelectMany(x => x.ExtraFiles).Distinct())
            RemoveOwned(ctx, Path.Combine(ctx.Target, name));
        if (m.Opti || m.DlssNr) Log.Info($"  {OptiSources.NameOf(m.OptiTag)} removed (ReShade + add-ons mode)");
        // Next to OptiScaler, ReShade is the ReShade64.dll that just went; a run that installs ReShade records it again.
        if (m.Mode == InstallMode.OptiScaler && m.ReShade)
        {
            m.ReShade = false;
            m.ReShadeSha = null;
            m.ReShadeId = null;
        }
        m.Opti = false;
        m.OptiTag = null;
        m.OptiIni.Clear();
        if (!keepNr) { m.DlssNr = false; m.DlssNrSha = null; m.DlssNrId = null; }
    }

    /// <summary>Switching back from ReShade-only: the ReShade proxy goes unless OptiScaler takes over the same name.</summary>
    private static void RemoveReShadeProxy(Ctx ctx, string? newProxy)
    {
        if (ctx.M.Proxy is { } p && !p.Equals(newProxy, StringComparison.OrdinalIgnoreCase))
            RemoveOwned(ctx, Path.Combine(ctx.Target, p));
    }

    /// <summary>Deletes a file we placed and restores whatever it replaced. Files we don't own are left alone.</summary>
    private static void RemoveOwned(Ctx ctx, string full)
    {
        var rel = ctx.Rel(full);
        if (!ctx.M.Owns(rel)) return;
        TryDelete(full);
        ctx.M.Files.RemoveAll(f => f.Equals(rel, StringComparison.OrdinalIgnoreCase));
        if (ctx.M.BackupOf(rel) is { } b)
        {
            Restore(ctx, b);
            ctx.M.Backups.Remove(b);
        }
        DeleteEmptyDirs(ctx, Path.GetDirectoryName(full)!);
    }

    /// <summary>Deletes <paramref name="dir"/> and its parents while they are empty: up to the install folder when inside it, else just that one folder.</summary>
    private static void DeleteEmptyDirs(Ctx ctx, string dir)
    {
        var target = FileUtil.Normalize(ctx.Target);
        if (!FileUtil.IsUnder(dir, target))
        {
            FileUtil.TryDeleteEmptyDir(dir);
            return;
        }
        for (var d = FileUtil.Normalize(dir); d.Length > target.Length && FileUtil.IsUnder(d, target); d = Path.GetDirectoryName(d)!)
        {
            FileUtil.TryDeleteEmptyDir(d);
            if (Directory.Exists(d)) return;
        }
    }

    /// <summary>Removes a conflicting file: taken out if we placed it, and whatever is then there moved to the backup.</summary>
    private static void Displace(Ctx ctx, string full)
    {
        var rel = ctx.Rel(full);
        // Ours goes the usual way, which puts back what it replaced; that file must not stay here either.
        RemoveOwned(ctx, full);
        if (File.Exists(full)) Backup(ctx, full, "file");
        Log.Info($"  removed {rel}");
    }

    private static void Backup(Ctx ctx, string full, string kind, bool copy = false)
    {
        var rel = ctx.Rel(full);
        var entry = ctx.M.BackupOf(rel);
        var backupRel = entry?.Backup ?? FreeBackupName(ctx, BackupName(rel));
        var dest = Path.Combine(ctx.BackupDir, backupRel);
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        FileUtil.ClearReadOnly(dest);
        if (copy) File.Copy(full, dest, true);
        else File.Move(full, dest, true);
        if (entry is null) ctx.M.Backups.Add(new BackupEntry { Original = rel, Backup = backupRel, Kind = kind });
        else entry.InstalledSha = null;
        Persist(ctx);
    }

    /// <summary>
    /// Stored backups end in this, so no loader or search (OptiScaler looks through every folder below its dll, dot folders
    /// included) takes the game's old nvngx_dlss.dll or any other backed-up dll for a live one.
    /// </summary>
    internal const string BackupSuffix = ".dlssbak";

    /// <summary>The entry as a path inside the backup folder: install-folder entries go under "_install".</summary>
    private static string BackupName(string rel) =>
        rel.StartsWith(InstallManifest.InstallTag, StringComparison.Ordinal)
            ? "_install" + rel[InstallManifest.InstallTag.Length..]
            : rel.Replace("..", "_up");

    /// <summary>A backup name (<paramref name="name"/> + suffix) no entry uses and no file holds, so a new backup never overwrites a saved original. Collisions become "name.N.dlssbak".</summary>
    private static string FreeBackupName(Ctx ctx, string name)
    {
        var candidate = name + BackupSuffix;
        for (var i = 1; File.Exists(Path.Combine(ctx.BackupDir, candidate))
                        || ctx.M.Backups.Any(b => b.Backup.Equals(candidate, StringComparison.OrdinalIgnoreCase)); i++)
            candidate = $"{name}.{i}{BackupSuffix}";
        return candidate;
    }

    /// <summary>
    /// Records from before the suffix hold the backups under the original's name. Each such file is renamed (never over
    /// another file) and its entry follows; the record is saved right after. A missing file only renames the entry.
    /// </summary>
    private static void MigrateBackups(Ctx ctx)
    {
        var changed = false;
        foreach (var b in ctx.M.Backups.Where(b => b.Backup.Length > 0 && !InstallManifest.IsFullPath(b.Backup)
                     && !b.Backup.EndsWith(BackupSuffix, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            var old = b.Backup;
            var next = FreeBackupName(ctx, old);
            var src = Path.Combine(ctx.BackupDir, old);
            try
            {
                if (File.Exists(src)) File.Move(src, Path.Combine(ctx.BackupDir, next), false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"  backup {old} could not be renamed: {ex.Message}");
                continue;
            }
            b.Backup = next;
            foreach (var c in ctx.M.Components)
                foreach (var key in c.Backups.Where(kv => kv.Value.Equals(old, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key).ToList())
                    c.Backups[key] = next;
            changed = true;
        }
        if (changed) Persist(ctx);
    }

    private static void PlaceDlssNr(Ctx ctx, string source)
    {
        var target = ctx.M.Uplift ? UpliftConfig.NrPath(ctx.Target) : Path.Combine(ctx.Target, ComponentStore.DlssNrFile);
        var old = Path.Combine(ctx.Target, ctx.M.DlssNrFile ?? ComponentStore.DlssNrFile);
        var oldVersion = File.Exists(old) ? ComponentStore.RetainDlssNr(old) : null;
        if (!old.Equals(target, StringComparison.OrdinalIgnoreCase)) RemoveOwned(ctx, old);
        // Uplift refuses a runtime mapped from beside the game exe, including a restored original.
        if (ctx.M.Uplift && File.Exists(Path.Combine(ctx.Target, ComponentStore.DlssNrFile)))
            Displace(ctx, Path.Combine(ctx.Target, ComponentStore.DlssNrFile));
        var selected = ComponentStore.RetainDlssNr(source);
        var previous = File.Exists(target) ? ComponentStore.RetainDlssNr(target) : oldVersion;
        Place(ctx, source, target);
        ctx.M.DlssNrFile = Path.GetRelativePath(ctx.Target, target);
        if (previous is not null && previous.Id != selected.Id) ctx.M.PreviousDlssNrId = previous.Id;
        ctx.M.DlssNr = true;
        ctx.M.DlssNrId = selected.Id;
        ctx.M.DlssNrSha = selected.Sha256;
    }

    public Task SwitchDlssNrAsync(GameInfo game, string targetDir, string? id, CancellationToken ct) => Demo.Active ? Demo.SwitchNrAsync(targetDir, id, ct) : Task.Run(() =>
    {
        targetDir = FileUtil.Normalize(targetDir);
        EnsureNotRunning(game.Root);
        EnsureWritable(targetDir);
        var m = InstallManifest.Read(targetDir) ?? throw new InvalidOperationException(Loc.T("Install_NR_in_this_game_first"));
        m.Contain(targetDir, game.Root);
        if (!m.DlssNr) throw new InvalidOperationException(Loc.T("Install_NR_in_this_game_first"));
        var ctx = new Ctx(FileUtil.Normalize(game.Root), targetDir, m, null, game);
        var source = ComponentStore.VerifiedDlssNrPath(id ?? store.SelectedDlssNr());
        var target = m.Uplift ? UpliftConfig.NrPath(targetDir) : Path.Combine(targetDir, ComponentStore.DlssNrFile);
        var previous = File.Exists(target) ? ComponentStore.RetainDlssNr(target) : null;
        try
        {
            PlaceDlssNr(ctx, source);
            m.Save(targetDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A failed record write must not leave the game on an unrecorded version.
            if (previous is not null) FileUtil.AtomicCopy(ComponentStore.VerifiedDlssNrPath(previous.Id), target);
            else FileUtil.DeleteFile(target);
            if (ex is IOException io && IsSharingViolation(io)) throw new GameFileInUseException(game.Name, io);
            throw;
        }
    }, ct);

    // ---------- uninstall / restore ----------

    public static Task UninstallAsync(GameInfo game, string targetDir, CancellationToken ct) => Demo.Active ? Demo.UninstallAsync(game, targetDir, ct) : Task.Run(() =>
    {
        targetDir = FileUtil.Normalize(targetDir);
        EnsureNotRunning(game.Root);
        var m = InstallManifest.Read(targetDir) ?? throw new InvalidOperationException(Loc.T("No_DLSS5_Updater_install_found_here"));
        m.Contain(targetDir, game.Root);
        var ctx = new Ctx(FileUtil.Normalize(game.Root), targetDir, m, null, game);
        try
        {
            // Every step is recorded as soon as it is done, so a retry after a failure part-way (a locked file)
            // carries on where it stopped and never deletes an original that was already put back.
            foreach (var c in Enumerable.Reverse(m.Components).ToList()) UndoComponent(ctx, c);
            // Files of the components kept the old way whose placed version is known (ReShade, the NR runtime).
            var placed = LegacyComponents.Project(m).SelectMany(c => c.Files).Where(f => f.Sha256 is not null)
                .GroupBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Sha256!, StringComparer.OrdinalIgnoreCase);
            foreach (var rel in m.Files.ToList())
            {
                var full = ctx.Full(rel);
                if (placed.TryGetValue(rel, out var sha) && File.Exists(full) && !FileUtil.Sha256(full).Equals(sha, StringComparison.OrdinalIgnoreCase))
                {
                    // Changed by the user or the game since: it stays, and the original it replaced is not put back over it.
                    Log.Warn($"  {rel}: changed since it was installed (by you or the game), left in place");
                    if (m.BackupOf(rel) is { } stale)
                    {
                        FileUtil.DeleteFile(Path.Combine(ctx.BackupDir, stale.Backup));
                        m.Backups.Remove(stale);
                    }
                    m.Files.Remove(rel);
                    m.Save(targetDir);
                    continue;
                }
                TryDelete(full);
                // Only below the install folder: folders a file of ours needed (DFC's neural folder, reshade-shaders) go when empty.
                if (FileUtil.IsUnder(full, targetDir)) DeleteEmptyDirs(ctx, Path.GetDirectoryName(full)!);
                m.Files.Remove(rel);
                m.Save(targetDir);
            }
            foreach (var rel in m.Dirs.ToList())
            {
                var d = ctx.Full(rel);
                FileUtil.DeleteDirectory(d);
                m.Dirs.Remove(rel);
                m.Save(targetDir);
            }
            foreach (var b in m.Backups.ToList())
            {
                Restore(ctx, b);
                m.Backups.Remove(b);
                m.Save(targetDir);
            }
            foreach (var log in LogFiles) TryDelete(Path.Combine(targetDir, log));
            FileUtil.DeleteDirectory(InstallManifest.DirFor(targetDir));
            Log.Info($"{game.Name}: uninstalled, originals restored");
        }
        catch (UnauthorizedAccessException) { throw new NeedsAdminException(targetDir); }
        catch (IOException ex) when (IsSharingViolation(ex)) { throw new GameFileInUseException(game.Name, ex); }
    }, ct);

    public static Task RestoreDlssAsync(GameInfo game, string targetDir, CancellationToken ct) => Demo.Active ? Demo.RestoreDlssAsync(game, targetDir, ct) : Task.Run(() =>
    {
        targetDir = FileUtil.Normalize(targetDir);
        EnsureNotRunning(game.Root);
        var m = InstallManifest.Read(targetDir) ?? throw new InvalidOperationException(Loc.T("No_DLSS5_Updater_install_found_here"));
        m.Contain(targetDir, game.Root);
        var ctx = new Ctx(FileUtil.Normalize(game.Root), targetDir, m, null, game);
        try
        {
            foreach (var b in m.Backups.Where(b => b.Kind is "dlss" or "streamline").ToList())
            {
                Restore(ctx, b);
                m.Backups.Remove(b);
            }
            // The runtimes placed for DFC are part of that install, not a DLSS update: they leave with DFC.
            // So are files a component recorded the generic way placed: they leave with that component.
            foreach (var rel in m.Files.Where(f => ComponentStore.DlssFiles.Contains(Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
                                                   && !m.DfcRuntimes.Contains(f, StringComparer.OrdinalIgnoreCase)
                                                   && !m.Components.Any(c => c.FileAt(f) is not null)).ToList())
            {
                TryDelete(ctx.Full(rel));
                m.Files.Remove(rel);
            }
            m.Dlss = false;
            m.DlssTag = null;
            m.DlssPinned = false;
            m.Streamline = false;
            m.StreamlineTag = null;
            if (m.IsEmpty) FileUtil.DeleteDirectory(InstallManifest.DirFor(targetDir));
            else m.Save(targetDir);
            Log.Info($"{game.Name}: original DLSS and Streamline files restored");
        }
        catch (UnauthorizedAccessException) { throw new NeedsAdminException(targetDir); }
        catch (IOException ex) when (IsSharingViolation(ex)) { throw new GameFileInUseException(game.Name, ex); }
    }, ct);

    private static void Restore(Ctx ctx, BackupEntry b)
    {
        var src = Path.Combine(ctx.BackupDir, b.Backup);
        if (!File.Exists(src)) return;
        var dest = ctx.Full(b.Original);
        // A game patch replaced the file we put in: the game's newer file stays and the stale original goes.
        if (b.InstalledSha is { } ours && File.Exists(dest) && !string.Equals(HashCache.Get(dest), ours, StringComparison.OrdinalIgnoreCase))
        {
            FileUtil.DeleteFile(src);
            Log.Info($"  {b.Original}: changed by the game since, kept");
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        FileUtil.ClearReadOnly(dest);
        File.Move(src, dest, true);
    }

    private static void TryDelete(string path) => FileUtil.DeleteFile(path);

    // ---------- checks ----------

    public static bool IsOptiScaler(string path) =>
        string.Equals(FileUtil.OriginalFilename(path), "OptiScaler.dll", StringComparison.OrdinalIgnoreCase);

    public static bool IsReShade(string path) =>
        FileUtil.OriginalFilename(path) is { } n && n.StartsWith("ReShade", StringComparison.OrdinalIgnoreCase);

    private static bool IsSharingViolation(IOException ex) => (ex.HResult & 0xFFFF) is 32 or 33;

    private static void EnsureWritable(string dir)
    {
        try
        {
            Directory.CreateDirectory(InstallManifest.DirFor(dir));
            var probe = Path.Combine(InstallManifest.DirFor(dir), ".probe");
            File.WriteAllText(probe, "");
            File.Delete(probe);
        }
        catch (UnauthorizedAccessException) { throw new NeedsAdminException(dir); }
    }

    public static void EnsureNotRunning(string root)
    {
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                if (p.Id <= 4) continue;
                var path = ProcessPath(p.Id);
                if (path is not null && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && FileUtil.IsUnder(path, root))
                    throw new GameRunningException(path);
            }
        }
    }

    private static string? ProcessPath(int pid)
    {
        var h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            var size = sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString(0, size) : null;
        }
        finally { CloseHandle(h); }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
}
