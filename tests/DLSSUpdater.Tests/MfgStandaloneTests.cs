using System.Net;
using System.Security.Cryptography;
using DLSSUpdater.Core;
using DLSSUpdater.Scan;
using DLSSUpdater.ViewModels;

namespace DLSSUpdater.Tests;

/// <summary>
/// MFG Unlock 1.12.2+ standalone (docs/addons/mfg-unlock.md, MfgRoute): when it is used, the file name it takes, install, uninstall and
/// switching to and from the add-on, MFGUnlock-Core.ini, the cache with one and two assets, and the game page's rule.
/// </summary>
public sealed class MfgStandaloneTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "dlssu-mfgsa-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string _root;
    private readonly string _target;
    private readonly ComponentStore _store;

    public MfgStandaloneTests()
    {
        AppPaths.Root = Path.Combine(_tmp, "appdata");
        AppPaths.Ensure();
        _root = Path.Combine(_tmp, "Game");
        _target = Path.Combine(_root, @"Game\Binaries\Win64");
        _store = new ComponentStore(new GitHubClient(), () => true);
        Write(Path.Combine(AppPaths.Components, ComponentStore.ReShadeFile), "RESHADE");
        Write(Path.Combine(_target, "Game-Win64-Shipping.exe"), "EXE");
        Write(Path.Combine(_root, "Game.exe"), "BOOT");
        // Frame generation through Streamline, which MFG Unlock needs.
        Write(Path.Combine(_target, "sl.dlss_g.dll"), "SL-FG");
        Write(Path.Combine(_target, "nvngx_dlssg.dll"), "OLD-FG");
        // Another mod's dxgi.dll: the standalone must never take its place.
        Write(Path.Combine(_target, "dxgi.dll"), "OTHER-MOD");
    }

    public void Dispose()
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(_tmp, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(_tmp, true);
        }
        catch (IOException) { }
    }

    private static void Write(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    /// <summary>A cached MFG Unlock release, with the standalone when <paramref name="standalone"/> is given.</summary>
    private void SeedMfg(string tag, string addon, string? standalone)
    {
        var dir = ComponentStore.TagDir(Component.MfgUnlock, tag);
        Write(Path.Combine(dir, ComponentStore.MfgFile), addon);
        if (standalone is not null) Write(Path.Combine(dir, ComponentStore.MfgStandaloneFile), standalone);
        var r = new ReleaseInfo { Tag = tag };
        ComponentStore.MarkComplete(Component.MfgUnlock, r);
        _store.Mfg = r;
    }

    private Dictionary<string, string> Snapshot() =>
        Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(_root, f), File.ReadAllText, StringComparer.OrdinalIgnoreCase);

    private GameInfo Game() => GameScanner.Inspect(new GameEntry("Game", _root, "Manual"));

    private static InstallOptions MfgOnly => new() { Mode = InstallMode.ReShadeOnly, Mfg = true, Proxy = "dxgi.dll" };

    private string T(string rel) => File.ReadAllText(Path.Combine(_target, rel));
    private bool Has(string rel) => File.Exists(Path.Combine(_target, rel));

    // ---------- the route ----------

    [Fact]
    public void Route_IsStandaloneOnlyWhenMfgUnlockIsTheOnlyInjector()
    {
        var dir = Path.Combine(_tmp, "route");
        Directory.CreateDirectory(dir);
        MfgRoute.Choice For(InstallOptions o, InstallManifest? m = null, bool build = true) => MfgRoute.For(o, dir, m, build, "1.13.0", null);

        Assert.Equal("dxgi.dll", For(MfgOnly).Proxy);
        Assert.False(For(MfgOnly with { ReShade = true }).Standalone);
        Assert.False(For(MfgOnly with { Mode = InstallMode.OptiScaler, Opti = true }).Standalone);
        Assert.False(For(MfgOnly with { Mode = InstallMode.OptiScaler }).Standalone);
        Assert.False(For(MfgOnly with { RenoDx = true }).Standalone);
        Assert.False(For(MfgOnly with { Lecram = true }).Standalone);
        Assert.False(For(MfgOnly with { Uplift = true }).Standalone);
        Assert.False(For(MfgOnly with { Mfg = false }).Standalone);

        var noBuild = For(MfgOnly, build: false);
        Assert.False(noBuild.Standalone);
        Assert.Contains("1.13.0", noBuild.Reason);

        foreach (var id in MfgRoute.ReShadeComponents)
        {
            var hdr = new InstallManifest { Components = [new InstalledComponent { Id = id }] };
            Assert.False(For(MfgOnly, hdr).Standalone, id);
        }
        // DXVK and the Unreal frame cap don't need ReShade.
        Assert.True(For(MfgOnly, new InstallManifest { Components = [new InstalledComponent { Id = ComponentRegistry.UnrealFrameCap }] }).Standalone);

        Write(Path.Combine(dir, "d3d11.dll"), "xx ReShadeVersion xx");
        var beside = For(MfgOnly);
        Assert.False(beside.Standalone);
        Assert.Contains("d3d11.dll", beside.Reason);
    }

    [Theory]
    [InlineData("dxgi.dll")]
    [InlineData("d3d9.dll")]
    [InlineData("d3d10.dll")]
    [InlineData("d3d11.dll")]
    [InlineData("d3d12.dll")]
    [InlineData("dinput8.dll")]
    [InlineData("opengl32.dll")]
    [InlineData("ddraw.dll")]
    [InlineData("winmm.dll")]
    [InlineData("version.dll")]
    [InlineData("ReShade64.dll")]
    [InlineData("ReShade64.asi")]
    public void ReShadeBeside_FindsReShadeUnderEveryNameUpstreamChecks(string name)
    {
        var dir = Path.Combine(_tmp, "beside-" + name);
        Directory.CreateDirectory(dir);
        Assert.Null(MfgRoute.ReShadeBeside(dir));
        // A dll that isn't ReShade doesn't count; one whose text holds the export name does, wherever it sits in the file.
        Write(Path.Combine(dir, name), "some other dll");
        Assert.Null(MfgRoute.ReShadeBeside(dir));
        // Across the end of the first 1 MB read.
        var bytes = new byte[3 << 20];
        "ReShadeVersion"u8.CopyTo(bytes.AsSpan((1 << 20) + 8));
        File.WriteAllBytes(Path.Combine(dir, name), bytes);
        Assert.Equal(name, MfgRoute.ReShadeBeside(dir));
    }

    [Fact]
    public void ReShadeBeside_IgnoresOurOwnFilesThatGo_ButNotAnOriginalTheyPutBack()
    {
        var dir = Path.Combine(_tmp, "ours");
        Write(Path.Combine(dir, "dxgi.dll"), "ReShadeVersion (our ReShade)");
        Write(Path.Combine(dir, "winmm.dll"), "ReShadeVersion (our standalone has the text too)");
        var m = new InstallManifest { Mode = InstallMode.ReShadeOnly, ReShade = true, Proxy = "dxgi.dll", MfgStandalone = "winmm.dll", Files = ["dxgi.dll", "winmm.dll"] };

        Assert.Null(MfgRoute.ReShadeBeside(dir, m));
        Assert.Null(MfgRoute.After(dir, m, "dxgi.dll"));
        // Auto keeps the name the standalone has.
        Assert.Equal("winmm.dll", MfgRoute.PickProxy(dir, m, null).Proxy);
        Assert.Equal("dxgi.dll", MfgRoute.PickProxy(dir, m, "dxgi.dll").Proxy);

        // Our ReShade replaced the user's own ReShade: removing ours brings that one back.
        m.Backups.Add(new BackupEntry { Original = "dxgi.dll", Backup = "dxgi.dll.dlssbak" });
        Write(Path.Combine(InstallManifest.BackupDirFor(dir), "dxgi.dll.dlssbak"), "ReShadeVersion (the user's)");
        Assert.Equal("dxgi.dll", MfgRoute.ReShadeBeside(dir, m));
        Assert.False(MfgRoute.PickProxy(dir, m, "dxgi.dll").Standalone);
    }

    [Fact]
    public void ProxyPick_TakesTheFirstFreeName_NeverAnotherFile()
    {
        var dir = Path.Combine(_tmp, "pick");
        Directory.CreateDirectory(dir);
        Assert.Equal("dxgi.dll", MfgRoute.PickProxy(dir, null, null).Proxy);

        Write(Path.Combine(dir, "dxgi.dll"), "OTHER");
        Assert.Equal("winmm.dll", MfgRoute.PickProxy(dir, null, null).Proxy);
        Assert.Equal("version.dll", MfgRoute.PickProxy(dir, null, "version.dll").Proxy);
        var taken = MfgRoute.PickProxy(dir, null, "dxgi.dll");
        Assert.False(taken.Standalone);
        Assert.Contains("dxgi.dll", taken.Reason);
        Assert.False(MfgRoute.PickProxy(dir, null, "d3d12.dll").Standalone);

        foreach (var name in MfgRoute.ProxyNames) Write(Path.Combine(dir, name), "OTHER");
        var none = MfgRoute.PickProxy(dir, null, null);
        Assert.False(none.Standalone);
        Assert.Contains("version.dll", none.Reason);

        // The name our standalone holds is free for it.
        var m = new InstallManifest { MfgStandalone = "dinput8.dll", Mfg = true, Files = ["dinput8.dll"] };
        Assert.Equal("dinput8.dll", MfgRoute.PickProxy(dir, m, null).Proxy);
    }

    // ---------- install, uninstall, switching ----------

    [Fact]
    public async Task MfgUnlockAlone_InstallsTheStandaloneUnderTheFirstFreeName_AndUninstallLeavesTheFolderAsItWas()
    {
        SeedMfg("1.13.0", "ADDON", "STANDALONE");
        var before = Snapshot();
        var installer = new Installer(_store);

        await installer.InstallAsync(Game(), _target, MfgOnly, null, default);

        var m = InstallManifest.Read(_target)!;
        Assert.Equal("OTHER-MOD", T("dxgi.dll"));
        Assert.Equal("STANDALONE", T("winmm.dll"));
        Assert.False(Has(ComponentStore.MfgFile));
        Assert.False(Has(ComponentStore.ReShadeFile));
        Assert.False(Has("ReShade.ini"));
        Assert.True(m.Mfg);
        Assert.Equal("1.13.0", m.MfgTag);
        Assert.Equal("winmm.dll", m.MfgStandalone);
        Assert.False(m.ReShade);
        Assert.Null(m.Proxy);
        Assert.Equal(InstallMode.ReShadeOnly, m.Mode);
        Assert.Equal("MFG", m.ModLabel());
        var legacy = Assert.Single(LegacyComponents.Project(m), c => c.Id == ComponentRegistry.MfgUnlock);
        Assert.Contains(legacy.Files, f => f.Path.EndsWith("winmm.dll", StringComparison.OrdinalIgnoreCase));

        // The standalone's runtime log is the game's, not ours.
        Write(Path.Combine(_target, "MFGUnlock-Core.log"), "log");
        await Installer.UninstallAsync(Game(), _target, default);
        File.Delete(Path.Combine(_target, "MFGUnlock-Core.log"));
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public async Task TheNamePickedForTheGame_IsUsed_AndATakenOneFallsBackToNeedingReShade()
    {
        SeedMfg("1.13.0", "ADDON", "STANDALONE");
        var installer = new Installer(_store);

        await installer.InstallAsync(Game(), _target, MfgOnly with { MfgStandaloneProxy = "version.dll" }, null, default);
        Assert.Equal("STANDALONE", T("version.dll"));
        Assert.False(Has("winmm.dll"));

        // Auto keeps the name it has; another name picked moves it and the old file goes.
        await installer.InstallAsync(Game(), _target, MfgOnly, null, default);
        Assert.Equal("STANDALONE", T("version.dll"));
        await installer.InstallAsync(Game(), _target, MfgOnly with { MfgStandaloneProxy = "winmm.dll" }, null, default);
        Assert.Equal("STANDALONE", T("winmm.dll"));
        Assert.False(Has("version.dll"));
        Assert.Equal("winmm.dll", InstallManifest.Read(_target)!.MfgStandalone);

        var before = Snapshot();
        await Assert.ThrowsAsync<InvalidOperationException>(() => installer.InstallAsync(Game(), _target, MfgOnly with { MfgStandaloneProxy = "dxgi.dll" }, null, default));
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public async Task AReShadeBesideTheExe_KeepsTodaysRule_MfgUnlockNeedsReShade()
    {
        SeedMfg("1.13.0", "ADDON", "STANDALONE");
        Write(Path.Combine(_target, "d3d11.dll"), "a ReShade: ReShadeVersion");
        var before = Snapshot();

        await Assert.ThrowsAsync<InvalidOperationException>(() => new Installer(_store).InstallAsync(Game(), _target, MfgOnly, null, default));
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public async Task TickingReShade_SwapsTheStandaloneForTheAddon_AndUntickingSwapsBack()
    {
        SeedMfg("1.13.0", "ADDON", "STANDALONE");
        var before = Snapshot();
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, MfgOnly, null, default);
        Assert.Equal("STANDALONE", T("winmm.dll"));

        await installer.InstallAsync(Game(), _target, MfgOnly with { ReShade = true }, null, default);

        var m = InstallManifest.Read(_target)!;
        Assert.Equal("RESHADE", T("dxgi.dll"));
        Assert.Equal("ADDON", T(ComponentStore.MfgFile));
        Assert.False(Has("winmm.dll"));
        Assert.Null(m.MfgStandalone);
        Assert.True(m is { Mfg: true, ReShade: true, Proxy: "dxgi.dll" });

        await installer.InstallAsync(Game(), _target, MfgOnly, null, default);

        m = InstallManifest.Read(_target)!;
        Assert.Equal("OTHER-MOD", T("dxgi.dll")); // the other mod's file is back
        Assert.Equal("STANDALONE", T("winmm.dll"));
        Assert.False(Has(ComponentStore.MfgFile));
        Assert.Equal("winmm.dll", m.MfgStandalone);
        Assert.False(m.ReShade);

        // Unticking MFG Unlock takes the standalone out.
        await installer.InstallAsync(Game(), _target, MfgOnly with { Mfg = false }, null, default);
        Assert.False(Has("winmm.dll"));
        Assert.Null(InstallManifest.Read(_target)?.MfgStandalone);

        await installer.InstallAsync(Game(), _target, MfgOnly, null, default);
        await Installer.UninstallAsync(Game(), _target, default);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public async Task AnHdrInstallBringingReShade_SwapsTheStandaloneForTheAddon()
    {
        SeedMfg("1.13.0", "ADDON", "STANDALONE");
        File.Delete(Path.Combine(_target, "dxgi.dll"));
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, MfgOnly, null, default);
        Assert.Equal("STANDALONE", T("dxgi.dll"));

        // The RenoDX HDR install's first step: a game without ReShade gets it (ReShade + add-ons mode), MFG Unlock kept.
        await new ReShadeAddonHost(_store, installer).EnsureAsync(Game(), _target, new HdrReShade(Proxy: "dxgi.dll"), new AddonPurpose("RenoDX HDR", "old"), null, default);

        var m = InstallManifest.Read(_target)!;
        Assert.Equal("RESHADE", T("dxgi.dll"));
        Assert.Equal("ADDON", T(ComponentStore.MfgFile));
        Assert.Null(m.MfgStandalone);
        Assert.True(m is { Mfg: true, ReShade: true });
    }

    [Fact]
    public async Task AnHdrInstall_KeepsTheMfgUnlockBuildTheGameHas()
    {
        SeedMfg("1.12.2", "ADDON-1122", "STANDALONE-1122");
        File.Delete(Path.Combine(_target, "dxgi.dll"));
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, MfgOnly, null, default);
        SeedMfg("1.13.0", "ADDON-1130", "STANDALONE-1130");

        await new ReShadeAddonHost(_store, installer).EnsureAsync(Game(), _target, new HdrReShade(Proxy: "dxgi.dll"), new AddonPurpose("RenoDX HDR", "old"), null, default);

        var m = InstallManifest.Read(_target)!;
        Assert.Equal("ADDON-1122", T(ComponentStore.MfgFile));
        Assert.Equal("1.12.2", m.MfgTag);
        Assert.Null(m.MfgStandalone);
    }

    [Fact]
    public async Task ADllOnlyUpdate_LeavesTheStandaloneAlone()
    {
        SeedMfg("1.13.0", "ADDON", "STANDALONE");
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, MfgOnly, null, default);

        await installer.InstallAsync(Game(), _target, new InstallOptions { Mode = InstallMode.OptiScaler, Proxy = "dxgi.dll" }, null, default);

        Assert.Equal("STANDALONE", T("winmm.dll"));
        Assert.Equal("winmm.dll", InstallManifest.Read(_target)!.MfgStandalone);
    }

    // ---------- MFGUnlock-Core.ini ----------

    [Fact]
    public async Task TheOptions_GoToMFGUnlockCoreIni_EarlyLoadAsItsOwnKey_AndLeaveWithTheStandalone()
    {
        SeedMfg("1.13.0", "ADDON", "STANDALONE");
        var installer = new Installer(_store);
        IniOverride[] picks =
        [
            new(MfgConfig.Section, "ForceMultiplier", "3"),
            new(MfgConfig.Section, MfgConfig.FgPresetKey, "2"),
            new("ADDON", "LoadFromDllMain", ComponentStore.MfgFile),
            new("GENERAL", "PerformanceMode", "1"),
        ];

        await installer.InstallAsync(Game(), _target, MfgOnly with { ReShadeOverrides = picks }, null, default);

        var ini = IniFile.Load(Path.Combine(_target, MfgRoute.CoreIni));
        Assert.Equal("3", ini.Get(MfgConfig.Section, "ForceMultiplier"));
        Assert.Equal("2", ini.Get(MfgConfig.Section, MfgConfig.FgPresetKey));
        Assert.Equal("1", ini.Get(MfgRoute.CoreSection, MfgRoute.EarlyLoadKey));
        Assert.Null(ini.Get("ADDON", "LoadFromDllMain"));
        Assert.Null(ini.Get("GENERAL", "PerformanceMode"));
        Assert.False(Has("ReShade.ini"));

        // The add-on's panel changed a value; early load was turned off in the app.
        ini.Set(MfgConfig.Section, "MaxCount", "5");
        ini.Save(Path.Combine(_target, MfgRoute.CoreIni));
        await installer.InstallAsync(Game(), _target, MfgOnly with { ReShadeOverrides = picks[..2] }, null, default);
        ini = IniFile.Load(Path.Combine(_target, MfgRoute.CoreIni));
        Assert.Null(ini.Get(MfgRoute.CoreSection, MfgRoute.EarlyLoadKey));
        Assert.Equal("5", ini.Get(MfgConfig.Section, "MaxCount"));

        // To the add-on route: our keys go to ReShade.ini and leave the core's ini; the panel's value stays there.
        await installer.InstallAsync(Game(), _target, MfgOnly with { ReShade = true, ReShadeOverrides = picks[..2] }, null, default);
        ini = IniFile.Load(Path.Combine(_target, MfgRoute.CoreIni));
        Assert.Null(ini.Get(MfgConfig.Section, "ForceMultiplier"));
        Assert.Equal("5", ini.Get(MfgConfig.Section, "MaxCount"));
        Assert.Empty(InstallManifest.Read(_target)!.MfgCoreIni);
        Assert.Equal("3", IniFile.Load(Path.Combine(_target, "ReShade.ini")).Get(MfgConfig.Section, "ForceMultiplier"));
        Assert.Equal("2", IniFile.Load(Path.Combine(_target, "ReShade.ini")).Get(MfgConfig.Section, MfgConfig.FgPresetKey));

        await Installer.UninstallAsync(Game(), _target, default);
        Assert.False(Has(MfgRoute.CoreIni));
    }

    [Fact]
    public async Task AnMFGUnlockCoreIniTheGameAlreadyHad_IsBackedUpAndRestored()
    {
        SeedMfg("1.13.0", "ADDON", "STANDALONE");
        Write(Path.Combine(_target, MfgRoute.CoreIni), "[RenoDX.MFGUnlock]\nMaxCount=5\n");
        var installer = new Installer(_store);

        await installer.InstallAsync(Game(), _target, MfgOnly with { ReShadeOverrides = [new(MfgConfig.Section, "ForceMultiplier", "4")] }, null, default);
        Assert.Equal("4", IniFile.Load(Path.Combine(_target, MfgRoute.CoreIni)).Get(MfgConfig.Section, "ForceMultiplier"));

        await Installer.UninstallAsync(Game(), _target, default);
        Assert.Equal("[RenoDX.MFGUnlock]\nMaxCount=5\n", T(MfgRoute.CoreIni));
    }

    [Fact]
    public void TheCoreProfile_SkipsTheFgPresetForBuildsBefore1122()
    {
        var o = MfgOnly with { ReShadeOverrides = [new(MfgConfig.Section, MfgConfig.FgPresetKey, "1"), new(MfgConfig.Section, "MaxCount", "3")] };
        Assert.DoesNotContain(Installer.MfgCoreProfile(o, "1.12.1"), x => x.Key == MfgConfig.FgPresetKey);
        Assert.Contains(Installer.MfgCoreProfile(o, "1.12.2"), x => x.Key == MfgConfig.FgPresetKey);
        Assert.Contains(Installer.MfgCoreProfile(o, ComponentStore.LocalMfgTag), x => x.Key == MfgConfig.FgPresetKey);
        Assert.Contains(Installer.MfgCoreProfile(o, "1.12.1"), x => x.Key == "MaxCount");
    }

    // ---------- keeping the installed version ----------

    [Fact]
    public async Task UpdateAll_KeepsTheStandalonesName_AndTheCacheCleanupKeepsAStandaloneGamesRelease()
    {
        SeedMfg("1.12.2", "ADDON-1122", "STANDALONE-1122");
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, MfgOnly with { MfgStandaloneProxy = "version.dll" }, null, default);
        var m = InstallManifest.Read(_target)!;
        Assert.DoesNotContain(_store.StaleDownloads(new AppSettings(), [m]), i => i.Path == ComponentStore.TagDir(Component.MfgUnlock, "1.12.2"));

        // dxgi.dll is free now and the game has no name of its own picked: Update all still keeps version.dll.
        File.Delete(Path.Combine(_target, "dxgi.dll"));
        SeedMfg("1.13.0", "ADDON", "STANDALONE");
        var vm = NewPage();
        var o = vm.UpdateOptions(m);
        Assert.Null(o.MfgStandaloneProxy);
        await installer.InstallAsync(Game(), _target, o, null, default);

        m = InstallManifest.Read(_target)!;
        Assert.Equal("STANDALONE", T("version.dll"));
        Assert.False(Has("dxgi.dll"));
        Assert.Equal("version.dll", m.MfgStandalone);
        Assert.Equal("1.13.0", m.MfgTag);
        Assert.Contains(_store.StaleDownloads(new AppSettings(), [m]), i => i.Path == ComponentStore.TagDir(Component.MfgUnlock, "1.12.2"));
    }

    [Fact]
    public async Task FromOptiScalerWithReShade_ToTheStandalone_TheRecordLosesReShade_AndUpdateAllKeepsTheStandalone()
    {
        SeedMfg("1.13.0", "ADDON", "STANDALONE");
        File.Delete(Path.Combine(_target, "dxgi.dll"));
        Write(Path.Combine(_target, "dxgi.dll"), "OPTI");
        Write(Path.Combine(_target, ComponentStore.ReShadeFile), "RESHADE");
        Write(Path.Combine(_target, ComponentStore.MfgFile), "ADDON");
        new InstallManifest
        {
            Mode = InstallMode.OptiScaler,
            Opti = true,
            OptiTag = "v0.1.30-f5",
            Proxy = "dxgi.dll",
            ReShade = true,
            ReShadeSha = "abc",
            ReShadeId = "abc",
            Mfg = true,
            MfgTag = "1.13.0",
            Files = ["Game\\Binaries\\Win64\\dxgi.dll", "Game\\Binaries\\Win64\\ReShade64.dll", "Game\\Binaries\\Win64\\" + ComponentStore.MfgFile],
            RootRel = "..\\..\\..",
        }.Save(_target);

        await new Installer(_store).InstallAsync(Game(), _target, MfgOnly, null, default);

        var m = InstallManifest.Read(_target)!;
        Assert.Equal("STANDALONE", T("dxgi.dll"));
        Assert.False(Has(ComponentStore.ReShadeFile));
        Assert.False(Has(ComponentStore.MfgFile));
        Assert.True(m is { ReShade: false, ReShadeSha: null, ReShadeId: null, Opti: false, Mode: InstallMode.ReShadeOnly, MfgStandalone: "dxgi.dll" });

        var o = NewPage().UpdateOptions(m);
        Assert.False(o.ReShade);
        await new Installer(_store).InstallAsync(Game(), _target, o, null, default);
        m = InstallManifest.Read(_target)!;
        Assert.Equal("STANDALONE", T("dxgi.dll"));
        Assert.Equal("dxgi.dll", m.MfgStandalone);
        Assert.False(m.ReShade);
    }

    [Fact]
    public async Task AFailedPlacement_LeavesTheAddonRouteAndARecordThatMatchesTheFolder()
    {
        SeedMfg("1.13.0", "ADDON", "STANDALONE");
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, MfgOnly with { ReShade = true, Proxy = "d3d12.dll" }, null, default);
        Assert.Equal("ADDON", T(ComponentStore.MfgFile));
        // Something in the way of the file the standalone goes to (winmm.dll looks free: it is a folder).
        Directory.CreateDirectory(Path.Combine(_target, "winmm.dll"));

        await Assert.ThrowsAnyAsync<Exception>(() => installer.InstallAsync(Game(), _target, MfgOnly, null, default));

        var m = InstallManifest.Read(_target)!;
        Assert.Null(m.MfgStandalone);
        Assert.True(m.Mfg);
        Assert.Equal("ADDON", T(ComponentStore.MfgFile));
        Assert.Contains(m.Files, f => f.EndsWith(ComponentStore.MfgFile, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(m.Files, f => f.EndsWith("winmm.dll", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task AStandaloneAnOlderVersionLeftWithoutMfgUnlock_GoesWithTheNextInstall()
    {
        SeedMfg("1.13.0", "ADDON", "STANDALONE");
        var before = Snapshot();
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, MfgOnly, null, default);
        // An older version took MFG Unlock "out": the add-on it knows, not the standalone it kept in the record.
        var m = InstallManifest.Read(_target)!;
        m.Mfg = false;
        m.MfgTag = null;
        m.Save(_target);

        await installer.InstallAsync(Game(), _target, MfgOnly with { Mfg = false }, null, default);

        Assert.False(Has("winmm.dll"));
        Assert.Null(InstallManifest.Read(_target)?.MfgStandalone);
        Assert.Equal(before, Snapshot());
    }

    // ---------- the cache ----------

    private sealed class FakeGitHub(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> Downloads { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var url = request.RequestUri!.ToString();
            if (url.StartsWith("https://example.invalid/")) lock (Downloads) Downloads.Add(url);
            return Task.FromResult(respond(request));
        }
    }

    private static readonly byte[] AddonBytes = [1, 2, 3];
    private static readonly byte[] StandaloneBytes = [4, 5, 6, 7];

    private static string Asset(string tag, string name, byte[] content) =>
        $$"""{"name":"{{name}}","browser_download_url":"https://example.invalid/{{tag}}/{{name}}","digest":"sha256:{{Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant()}}"}""";

    private static FakeGitHub Releases(string json) => new(r =>
    {
        var url = r.RequestUri!.ToString();
        if (url.Contains(ComponentStore.MfgRepo + "/releases")) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) };
        if (url.StartsWith("https://api.github.com/")) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]") };
        if (url.EndsWith(ComponentStore.MfgFile)) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(AddonBytes) };
        if (url.EndsWith(ComponentStore.MfgStandaloneFile)) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(StandaloneBytes) };
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    });

    [Fact]
    public async Task AReleaseWithBothAssets_IsCachedWithBoth_OneWithTheAddonOnly_HasNoStandalone()
    {
        var both = new ComponentStore(new GitHubClient(Releases($"[{{\"tag_name\":\"1.13.0\",\"assets\":[{Asset("1.13.0", ComponentStore.MfgFile, AddonBytes)},{Asset("1.13.0", ComponentStore.MfgStandaloneFile, StandaloneBytes)}]}}]")), () => true);
        await both.RefreshAsync(default);
        Assert.Equal(2, both.Mfg!.Files.Count);
        Assert.True(both.MfgHasStandalone(null));
        Assert.Null(both.MfgStandalonePath(null));

        await both.EnsureMfgAsync(null, null, default);
        Assert.True(ComponentStore.IsCached(Component.MfgUnlock, "1.13.0"));
        Assert.Equal(StandaloneBytes, File.ReadAllBytes(both.MfgStandalonePath(null)!));

        var one = new ComponentStore(new GitHubClient(Releases($"[{{\"tag_name\":\"1.12.1\",\"assets\":[{Asset("1.12.1", ComponentStore.MfgFile, AddonBytes)}]}}]")), () => true);
        await one.RefreshAsync(default);
        Assert.Single(one.Mfg!.Files);
        Assert.False(one.MfgHasStandalone(null));
        await one.EnsureMfgAsync(null, null, default);
        Assert.True(ComponentStore.IsCached(Component.MfgUnlock, "1.12.1"));
        Assert.Null(one.MfgStandalonePath(null));
        Assert.False(one.MfgHasStandalone(null));
    }

    [Fact]
    public async Task ATagCachedWithoutTheStandalone_GetsItOnTheNextOnlineCall_OfflineItHasNone()
    {
        SeedMfg("1.13.0", "ADDON", null);
        Assert.False(_store.MfgHasStandalone(null));

        var gh = Releases($"[{{\"tag_name\":\"1.13.0\",\"assets\":[{Asset("1.13.0", ComponentStore.MfgFile, AddonBytes)},{Asset("1.13.0", ComponentStore.MfgStandaloneFile, StandaloneBytes)}]}}]");
        var online = new ComponentStore(new GitHubClient(gh), () => true);
        await online.RefreshAsync(default);
        Assert.False(online.Mfg!.FromCache);
        Assert.True(online.MfgHasStandalone(null));

        var addon = await online.EnsureMfgAsync(null, null, default);
        Assert.Equal("ADDON", File.ReadAllText(addon)); // the cached add-on is not fetched again
        Assert.Equal([$"https://example.invalid/1.13.0/{ComponentStore.MfgStandaloneFile}"], gh.Downloads);
        Assert.NotNull(online.MfgStandalonePath(null));

        // Offline: the newest cached tag, with what it has on disk.
        var offline = new ComponentStore(new GitHubClient(new FakeGitHub(_ => throw new HttpRequestException("offline"))), () => true);
        await offline.RefreshAsync(default);
        Assert.True(offline.Mfg!.FromCache);
        Assert.True(offline.MfgHasStandalone(null));
        File.Delete(offline.MfgStandalonePath(null)!);
        Assert.False(offline.MfgHasStandalone(null));
    }

    [Fact]
    public async Task AStandaloneThatFailsItsCheck_NeverSitsInTheCache_AndTheAddonStillInstalls()
    {
        var wrong = $"{{\"name\":\"{ComponentStore.MfgStandaloneFile}\",\"browser_download_url\":\"https://example.invalid/1.13.0/{ComponentStore.MfgStandaloneFile}\",\"digest\":\"sha256:{new string('0', 64)}\"}}";
        var store = new ComponentStore(new GitHubClient(Releases($"[{{\"tag_name\":\"1.13.0\",\"assets\":[{Asset("1.13.0", ComponentStore.MfgFile, AddonBytes)},{wrong}]}}]")), () => true);
        await store.RefreshAsync(default);

        var addon = await store.EnsureMfgAsync(null, null, default);

        Assert.Equal(AddonBytes, File.ReadAllBytes(addon));
        Assert.True(ComponentStore.IsCached(Component.MfgUnlock, "1.13.0"));
        var dir = ComponentStore.TagDir(Component.MfgUnlock, "1.13.0");
        Assert.Equal(new[] { ".complete", ComponentStore.MfgFile }.Order(StringComparer.Ordinal), Directory.GetFiles(dir).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal));
        Assert.Null(store.MfgStandalonePath(null));
        // Asked again online, it tries again and still keeps nothing unverified.
        await store.EnsureMfgAsync(null, null, default);
        Assert.Equal(2, Directory.GetFiles(dir).Length);
    }

    [Fact]
    public void AnImport_TakesTheStandaloneBesideTheAddon_AndANewImportWithoutOneDropsIt()
    {
        var release = Path.Combine(_tmp, "download");
        Write(Path.Combine(release, ComponentStore.MfgFile), "ADDON-LOCAL");
        Write(Path.Combine(release, ComponentStore.MfgStandaloneFile), "STANDALONE-LOCAL");

        _store.Import(Path.Combine(release, ComponentStore.MfgFile), ComponentStore.MfgFile);
        Assert.Equal(ComponentStore.LocalMfgTag, _store.EffectiveMfgTag(null));
        Assert.Equal("STANDALONE-LOCAL", File.ReadAllText(_store.MfgStandalonePath(ComponentStore.LocalMfgTag)!));
        Assert.True(_store.MfgHasStandalone(null));

        var older = Path.Combine(_tmp, "older");
        Write(Path.Combine(older, ComponentStore.MfgFile), "ADDON-OLD");
        _store.Import(Path.Combine(older, ComponentStore.MfgFile), ComponentStore.MfgFile);
        Assert.Null(_store.MfgStandalonePath(ComponentStore.LocalMfgTag));
        Assert.False(_store.MfgHasStandalone(null));
    }

    // ---------- the game page ----------

    private GameViewModel Page(bool standalone)
    {
        SeedMfg("1.13.0", "ADDON", standalone ? "STANDALONE" : null);
        var info = Game();
        info.Id = _root;
        info.Installs = [_target];
        return new GameViewModel(info, new Services { Settings = new AppSettings(), Store = _store, Installer = new Installer(_store) });
    }

    private GameViewModel NewPage()
    {
        var info = Game();
        info.Id = _root;
        info.Installs = [_target];
        return new GameViewModel(info, new Services { Settings = new AppSettings(), Store = _store, Installer = new Installer(_store) });
    }

    private static ComponentRow Row(GameViewModel vm, string key) => vm.Components.Single(c => c.Key == key);

    private static MethodRow Card(Method method, InstallMode? mode, params string[] components) =>
        new(new MethodOption(method, method.ToString(), Availability.Available, "reason", components, [], mode, false), false);

    [Fact]
    public async Task SwitchingCards_KeepsAnInstalledReShade_OnlyUntickingItTakesTheStandalone()
    {
        SeedMfg("1.13.0", "ADDON", "STANDALONE");
        await new Installer(_store).InstallAsync(Game(), _target, MfgOnly with { ReShade = true, Proxy = "d3d12.dll" }, null, default);
        var vm = NewPage();
        Assert.True(Row(vm, "reshade").Enabled);
        Assert.True(Row(vm, "mfg").Enabled);
        vm.Methods.Clear();
        vm.AddOns.Clear();
        var withReShade = Card(Method.NeuralAddon, InstallMode.ReShadeOnly, ComponentRegistry.ReShade, ComponentRegistry.DlssNr, ComponentRegistry.Lecram);
        var dlss = Card(Method.DlssUpdate, null, ComponentRegistry.Dlss);
        var mfg = Card(Method.MfgUnlock, null, ComponentRegistry.MfgUnlock);
        vm.Methods.Add(withReShade);
        vm.Methods.Add(dlss);
        vm.AddOns.Add(mfg);
        vm.PickMethodCommand.Execute(withReShade);

        vm.PickMethodCommand.Execute(dlss);

        Assert.True(Row(vm, "reshade").Enabled);
        Assert.True(Row(vm, "mfg").Enabled);
        Assert.False(vm.MfgStandaloneRoute);

        Row(vm, "reshade").Enabled = false;
        Assert.True(Row(vm, "mfg").Enabled);
        Assert.True(vm.MfgStandaloneRoute);
    }

    [Fact]
    public void ThePage_RunsMfgUnlockAloneAsTheStandalone_AndSaysSo()
    {
        var vm = Page(standalone: true);
        Row(vm, "opti").Enabled = false;
        Row(vm, "mfg").Enabled = true;
        Row(vm, "lecram").Enabled = true;

        Row(vm, "reshade").Enabled = false;

        Assert.True(Row(vm, "mfg").Enabled);
        Assert.False(Row(vm, "lecram").Enabled);
        Assert.True(vm.MfgStandaloneRoute);
        Assert.Contains("standalone as winmm.dll", vm.MfgRouteText);
        Assert.Equal(["winmm.dll", "dinput8.dll", "version.dll"], vm.MfgProxyChoices.Skip(1).Select(c => c.Tag));
        var o = vm.BuildOptions(dlssOnly: false, acConfirmed: false);
        Assert.True(MfgRoute.Ticked(o));

        // Picking a name is stored for the game and goes into the install.
        vm.MfgProxyChoice = vm.MfgProxyChoices.Single(c => c.Tag == "version.dll");
        Assert.Contains("standalone as version.dll", vm.MfgRouteText);
        Assert.Equal("version.dll", vm.BuildOptions(false, false).MfgStandaloneProxy);

        // Ticking ReShade makes it the add-on again; ticking MFG Unlock with ReShade off doesn't bring ReShade.
        Row(vm, "reshade").Enabled = true;
        Assert.False(vm.MfgStandaloneRoute);
        Assert.Contains("Untick ReShade", vm.MfgRouteText);
        Row(vm, "reshade").Enabled = false;
        Row(vm, "mfg").Enabled = false;
        Row(vm, "mfg").Enabled = true;
        Assert.False(Row(vm, "reshade").Enabled);
    }

    [Fact]
    public void ThePage_WithoutAStandalone_KeepsTodaysRule()
    {
        var vm = Page(standalone: false);
        Row(vm, "opti").Enabled = false;
        Row(vm, "mfg").Enabled = true;

        Row(vm, "reshade").Enabled = false;

        Assert.False(Row(vm, "mfg").Enabled);
        Row(vm, "mfg").Enabled = true;
        Assert.True(Row(vm, "reshade").Enabled);
        Assert.False(vm.MfgStandaloneRoute);
        Assert.Contains("1.13.0", vm.MfgRouteText);

        // Next to OptiScaler nothing changes, standalone or not.
        Row(vm, "opti").Enabled = true;
        Row(vm, "reshade").Enabled = false;
        Assert.False(Row(vm, "mfg").Enabled);
    }

    [Fact]
    public void ThePage_ShowsLoadEarlyInTheGroupOfTheRoute()
    {
        var vm = Page(standalone: true);
        vm.DetailTab = "Config";
        GameOptionViewModel Early(IEnumerable<GameOptionViewModel> rows) => rows.Single(r => r.Topic == "load-early");
        Row(vm, "opti").Enabled = false;
        Row(vm, "mfg").Enabled = true;
        Assert.True(Early(vm.ReShadeRows).IsAvailable);
        Assert.False(Early(vm.MfgRows).IsAvailable);

        Row(vm, "reshade").Enabled = false;

        Assert.False(Early(vm.ReShadeRows).IsAvailable);
        Assert.True(Early(vm.MfgRows).IsAvailable);
    }

    [Fact]
    public void TheFollowRule_OnlyLetsMfgUnlockGoAloneWithOptiScalerOff()
    {
        Assert.Empty(ComponentTable.Follow(ComponentRegistry.MfgUnlock, true, InstallMode.ReShadeOnly, standaloneOk: true));
        Assert.Equal([(ComponentRegistry.ReShade, true)], ComponentTable.Follow(ComponentRegistry.MfgUnlock, true, InstallMode.OptiScaler, standaloneOk: true));
        Assert.Equal([.. ComponentTable.NrAddonIds.Select(a => (a, false))], ComponentTable.Follow(ComponentRegistry.ReShade, false, InstallMode.ReShadeOnly, standaloneOk: true));
        Assert.Equal([(ComponentRegistry.MfgUnlock, false)], ComponentTable.Follow(ComponentRegistry.ReShade, false, InstallMode.OptiScaler, standaloneOk: true));
        var mfg = new MethodOption(Method.OptiScaler, "MFG", Availability.Available, "reason", [ComponentRegistry.MfgUnlock], [], null, false);
        Assert.Equal("Turns on: MFG Unlock", MethodMatch.TurnsOnText(mfg, InstallMode.ReShadeOnly, standaloneOk: true));
        Assert.Equal("Turns on: MFG Unlock · ReShade", MethodMatch.TurnsOnText(mfg, InstallMode.OptiScaler, standaloneOk: true));
    }
}
