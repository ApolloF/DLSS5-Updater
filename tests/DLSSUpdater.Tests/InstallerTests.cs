using DLSSUpdater.Core;
using DLSSUpdater.Scan;

namespace DLSSUpdater.Tests;

public class InstallerTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "dlssu-inst-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string _root;
    private readonly string _target;
    private readonly ComponentStore _store;

    private const string ReleaseIni = "[Menu]\nShortcutKey=auto\n[Plugins]\nLoadReshade=auto\n[Hotfix]\nManualInputPolling=auto\n[DlssNr]\nEnabled=auto\n";

    public InstallerTests()
    {
        AppPaths.Root = Path.Combine(_tmp, "appdata");
        AppPaths.Ensure();
        _root = Path.Combine(_tmp, "Game");
        _target = Path.Combine(_root, @"Game\Binaries\Win64");
        _store = new ComponentStore(new GitHubClient(), () => true);

        SeedOpti("v0.1.30-f5", "OPTI-1");
        SeedMfg("1.0", "MFG-1");
        SeedDlss("v310.9.1", "NEW");
        Write(Path.Combine(AppPaths.Components, ComponentStore.DlssNrFile), "NR");
        Write(Path.Combine(AppPaths.Components, ComponentStore.ReShadeFile), "RESHADE");

        // A game that already has another mod's dxgi.dll, a hand-edited ini and old DLSS dlls.
        Write(Path.Combine(_target, "Game-Win64-Shipping.exe"), "EXE");
        Write(Path.Combine(_root, "Game.exe"), "BOOT");
        Write(Path.Combine(_target, "dxgi.dll"), "OTHER-MOD");
        Write(Path.Combine(_target, "OptiScaler.ini"), "[Hotfix]\nManualInputPolling=true\n");
        Write(Path.Combine(_target, "nvngx.dll_dlssnr.dll"), "LEGACY");
        Write(Path.Combine(_target, "nvngx_dlssg.dll"), "OLD-FG");
        // Frame generation through Streamline, which MFG Unlock needs.
        Write(Path.Combine(_target, "sl.dlss_g.dll"), "SL-FG");
        Write(Path.Combine(_root, @"Engine\Plugins\Runtime\Nvidia\DLSS\Binaries\ThirdParty\Win64\nvngx_dlss.dll"), "OLD-SR");
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        try
        {
            // Tests lock files read-only the way users do; Directory.Delete refuses those.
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

    private void SeedOpti(string tag, string content)
    {
        var pkg = Path.Combine(ComponentStore.TagDir(Component.OptiScaler, tag), "pkg");
        Write(Path.Combine(pkg, "OptiScaler.dll"), content);
        Write(Path.Combine(pkg, "OptiScaler.ini"), ReleaseIni);
        Write(Path.Combine(pkg, "nvngx.dll_dlssnr.dll"), "FORWARDER");
        Write(Path.Combine(pkg, @"OptiScaler\libxess.dll"), "XESS");
        Write(Path.Combine(pkg, @"OptiScaler\dlssnr\README.md"), "doc");
        Write(Path.Combine(pkg, @"Licenses\XeSS_LICENSE.txt"), "lic");
        Write(Path.Combine(pkg, "setup_windows.bat"), "bat");
        var r = new ReleaseInfo { Tag = tag };
        ComponentStore.MarkComplete(Component.OptiScaler, r);
        _store.Opti = r;
    }

    private void SeedMfg(string tag, string content)
    {
        Write(Path.Combine(ComponentStore.TagDir(Component.MfgUnlock, tag), ComponentStore.MfgFile), content);
        var r = new ReleaseInfo { Tag = tag };
        ComponentStore.MarkComplete(Component.MfgUnlock, r);
        _store.Mfg = r;
    }

    private void SeedDlss(string tag, string content)
    {
        foreach (var f in ComponentStore.DlssFiles)
            Write(Path.Combine(ComponentStore.TagDir(Component.Dlss, tag), f), $"{content}-{f}");
        var r = new ReleaseInfo { Tag = tag };
        ComponentStore.MarkComplete(Component.Dlss, r);
        _store.Dlss = r;
    }

    private Dictionary<string, string> Snapshot(string? dir = null) =>
        Directory.EnumerateFiles(dir ?? _root, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(dir ?? _root, f), File.ReadAllText, StringComparer.OrdinalIgnoreCase);

    private GameInfo Game() => GameScanner.Inspect(new GameEntry("Game", _root, "Manual"));

    private static InstallOptions Full => new()
    {
        Opti = true,
        ReShade = true,
        Mfg = true,
        DlssNr = true,
        Dlss = true,
        AddMissingDlss = true,
        Proxy = "dxgi.dll",
        Overrides = TestProfiles.Recommended(),
        CarryOverIni = true,
    };

    private string T(string rel) => File.ReadAllText(Path.Combine(_target, rel));

    [Fact]
    public void Scan_PicksShippingDirAsTarget()
    {
        var g = Game();
        Assert.Equal(_target, Path.GetDirectoryName(g.Exes[0]));
        Assert.Equal(2, g.Dlss.Count);
    }

    [Fact]
    public async Task Install_Update_Uninstall_RoundTrip()
    {
        var before = Snapshot();
        var installer = new Installer(_store);

        await installer.InstallAsync(Game(), _target, Full, null, default);

        Assert.Equal("OPTI-1", T("dxgi.dll"));
        Assert.Equal("RESHADE", T("ReShade64.dll"));
        Assert.Equal("MFG-1", T(ComponentStore.MfgFile));
        Assert.Equal("NR", T("nvngx_dlssnr.dll"));
        Assert.Equal("XESS", T(@"OptiScaler\libxess.dll"));
        Assert.False(File.Exists(Path.Combine(_target, @"OptiScaler\dlssnr\README.md")));
        Assert.False(File.Exists(Path.Combine(_target, "setup_windows.bat")));
        Assert.Equal("FORWARDER", T("nvngx.dll_dlssnr.dll")); // F5's forwarder replaces the leftover of an older build
        Assert.Equal("NEW-nvngx_dlssg.dll", T("nvngx_dlssg.dll"));
        Assert.Equal("NEW-nvngx_dlss.dll", File.ReadAllText(Path.Combine(_root, @"Engine\Plugins\Runtime\Nvidia\DLSS\Binaries\ThirdParty\Win64\nvngx_dlss.dll")));
        Assert.False(File.Exists(Path.Combine(_target, "nvngx_dlss.dll"))); // game already ships SR

        var ini = IniFile.Load(Path.Combine(_target, "OptiScaler.ini"));
        Assert.Equal("true", ini.Get("Plugins", "LoadReshade"));
        Assert.Equal("0x2e", ini.Get("Menu", "ShortcutKey"));
        Assert.Equal("true", ini.Get("Hotfix", "ManualInputPolling"));

        var m = InstallManifest.Load(_target)!;
        Assert.Equal("v0.1.30-f5", m.OptiTag);
        Assert.Equal("v310.9.1", m.DlssTag);

        // New releases arrive: reinstall must replace our files without clobbering the original backups.
        SeedOpti("v0.1.31-f5", "OPTI-2");
        SeedDlss("v310.10.0", "NEWER");
        await installer.InstallAsync(Game(), _target, Full, null, default);
        Assert.Equal("OPTI-2", T("dxgi.dll"));
        Assert.Equal("NEWER-nvngx_dlssg.dll", T("nvngx_dlssg.dll"));

        // A game patch reverts FG to a new original: that one becomes the backup.
        File.WriteAllText(Path.Combine(_target, "nvngx_dlssg.dll"), "PATCHED-FG");
        await installer.InstallAsync(Game(), _target, Full, null, default);
        Assert.Equal("NEWER-nvngx_dlssg.dll", T("nvngx_dlssg.dll"));

        await Installer.UninstallAsync(Game(), _target, default);

        var after = Snapshot();
        var expected = new Dictionary<string, string>(before, StringComparer.OrdinalIgnoreCase)
        {
            [Path.Combine(@"Game\Binaries\Win64", "nvngx_dlssg.dll")] = "PATCHED-FG",
        };
        Assert.Equal(expected.OrderBy(k => k.Key), after.OrderBy(k => k.Key));
        Assert.False(Directory.Exists(Path.Combine(_target, "OptiScaler")));
        Assert.False(Directory.Exists(InstallManifest.DirFor(_target)));
    }

    [Fact]
    public async Task DlssOnly_ThenRestore_ReturnsOriginals()
    {
        var before = Snapshot();
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, new InstallOptions { Dlss = true }, null, default);

        Assert.Equal("OTHER-MOD", T("dxgi.dll"));
        Assert.Equal("NEW-nvngx_dlssg.dll", T("nvngx_dlssg.dll"));

        await Installer.RestoreDlssAsync(Game(), _target, default);
        Assert.Equal(before.OrderBy(k => k.Key), Snapshot().OrderBy(k => k.Key));
    }

    [Fact]
    public async Task Update_KeepsExistingIniSettings()
    {
        // Hand-made install: its ini has a different menu key and NR tuning.
        Write(Path.Combine(_target, "OptiScaler.ini"), "[Menu]\nShortcutKey=0x24\n[DlssNr]\nLocalTone=0.100000\nEnabled=false\n");
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, Full, null, default);

        var ini = IniFile.Load(Path.Combine(_target, "OptiScaler.ini"));
        Assert.Equal("0x24", ini.Get("Menu", "ShortcutKey"));
        Assert.Equal("0.100000", ini.Get("DlssNr", "LocalTone"));
        Assert.Equal("false", ini.Get("DlssNr", "Enabled"));
        Assert.Equal("true", ini.Get("Plugins", "LoadReshade"));  // was not set -> profile
        Assert.Equal("0xdc", ini.Get("DlssNr", "ToggleKey"));

        // Settings changed in the OptiScaler overlay survive the next release.
        ini.Set("DlssNr", "Passes", "2");
        ini.Save(Path.Combine(_target, "OptiScaler.ini"));
        SeedOpti("v0.1.31-f5", "OPTI-2");
        await installer.InstallAsync(Game(), _target, Full, null, default);
        ini = IniFile.Load(Path.Combine(_target, "OptiScaler.ini"));
        Assert.Equal("2", ini.Get("DlssNr", "Passes"));
        Assert.Equal("0x24", ini.Get("Menu", "ShortcutKey"));

        // Uninstall brings back the hand-made ini untouched.
        await Installer.UninstallAsync(Game(), _target, default);
        Assert.Equal("[Menu]\nShortcutKey=0x24\n[DlssNr]\nLocalTone=0.100000\nEnabled=false\n", T("OptiScaler.ini"));
    }

    [Fact]
    public async Task PreexistingPackageFolder_IsLeftAsItWas()
    {
        Write(Path.Combine(_target, @"Licenses\XeSS_LICENSE.txt"), "old-lic");
        Write(Path.Combine(_target, @"Licenses\Other.txt"), "keep");
        var before = Snapshot();
        var installer = new Installer(_store);

        await installer.InstallAsync(Game(), _target, Full, null, default);
        Assert.Equal("lic", T(@"Licenses\XeSS_LICENSE.txt"));
        Assert.DoesNotContain(@"Game\Binaries\Win64\Licenses", InstallManifest.Load(_target)!.Dirs);

        await Installer.UninstallAsync(Game(), _target, default);
        Assert.Equal(before.OrderBy(k => k.Key), Snapshot().OrderBy(k => k.Key));
    }

    [Fact]
    public async Task ReShadeIni_PatchedAndKept()
    {
        Write(Path.Combine(_target, "ReShade.ini"), "[INPUT]\nKeyOverlay=36,0,0,0\n[OVERLAY]\nShowFPS=2\n");
        var installer = new Installer(_store);
        var o = new InstallOptions
        {
            ReShade = true,
            ReShadeOverrides = [new("INPUT", "KeyOverlay", "35,0,0,0"), new("OVERLAY", "TutorialProgress", "4"), new("RenoDX.MFGUnlock", "DynamicMFG", "1")],
        };
        await installer.InstallAsync(Game(), _target, o, null, default);

        var ini = IniFile.Load(Path.Combine(_target, "ReShade.ini"));
        Assert.Equal("36,0,0,0", ini.Get("INPUT", "KeyOverlay"));   // the game's own ReShade.ini wins
        Assert.Equal("2", ini.Get("OVERLAY", "ShowFPS"));
        Assert.Equal("4", ini.Get("OVERLAY", "TutorialProgress"));
        Assert.Equal("1", ini.Get("RenoDX.MFGUnlock", "DynamicMFG"));

        // Profile change for a key we wrote rolls out on the next update.
        o = new InstallOptions { ReShade = true, ReShadeOverrides = [new("RenoDX.MFGUnlock", "DynamicMFG", "0"), new("OVERLAY", "TutorialProgress", "4")] };
        await installer.InstallAsync(Game(), _target, o, null, default);
        Assert.Equal("0", IniFile.Load(Path.Combine(_target, "ReShade.ini")).Get("RenoDX.MFGUnlock", "DynamicMFG"));

        await Installer.UninstallAsync(Game(), _target, default);
        Assert.Equal("[INPUT]\nKeyOverlay=36,0,0,0\n[OVERLAY]\nShowFPS=2\n", T("ReShade.ini"));
    }

    [Fact]
    public async Task Streamline_SwapsWholeSet_RestoreBringsBack()
    {
        var slCache = Path.Combine(ComponentStore.TagDir(Component.Streamline, "v2.14.1"), "x64");
        Write(Path.Combine(slCache, "sl.interposer.dll"), "SL-NEW-interposer");
        Write(Path.Combine(slCache, "sl.common.dll"), "SL-NEW-common");
        Write(Path.Combine(slCache, "sl.dlss_g.dll"), "SL-NEW-dlssg");
        var r = new ReleaseInfo { Tag = "v2.14.1" };
        ComponentStore.MarkComplete(Component.Streamline, r);
        _store.Streamline = r;

        var slDir = Path.Combine(_root, @"Game\Plugins\Streamline\Binaries\ThirdParty\Win64");
        Write(Path.Combine(slDir, "sl.interposer.dll"), "SL-OLD-interposer");
        Write(Path.Combine(slDir, "sl.common.dll"), "SL-OLD-common");
        Write(Path.Combine(slDir, "sl.gamespecific.dll"), "SL-CUSTOM");
        var before = Snapshot();

        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, new InstallOptions { Dlss = true, Streamline = true }, null, default);

        Assert.Equal("SL-NEW-interposer", File.ReadAllText(Path.Combine(slDir, "sl.interposer.dll")));
        Assert.Equal("SL-NEW-common", File.ReadAllText(Path.Combine(slDir, "sl.common.dll")));
        Assert.Equal("SL-CUSTOM", File.ReadAllText(Path.Combine(slDir, "sl.gamespecific.dll")));
        Assert.False(File.Exists(Path.Combine(slDir, "sl.dlss_g.dll"))); // never adds plugins the game didn't ship
        Assert.Equal("v2.14.1", InstallManifest.Load(_target)!.StreamlineTag);

        await Installer.RestoreDlssAsync(Game(), _target, default);
        Assert.Equal(before.OrderBy(k => k.Key), Snapshot().OrderBy(k => k.Key));
    }

    [Theory]
    [InlineData(true, false, "0x24", "true")]   // keep: game values stay
    [InlineData(true, true, "0x2e", "true")]    // apply: profile wins, other game keys stay
    [InlineData(false, false, "0x2e", null)]    // fresh: only release + profile
    public async Task IniModes(bool carryOver, bool overwrite, string menuKey, string? polling)
    {
        Write(Path.Combine(_target, "OptiScaler.ini"), "[Menu]\nShortcutKey=0x24\n[Hotfix]\nManualInputPolling=true\n");
        var o = new InstallOptions { Opti = true, Proxy = "dxgi.dll", Overrides = TestProfiles.Recommended(), CarryOverIni = carryOver, OverwriteIni = overwrite };
        await new Installer(_store).InstallAsync(Game(), _target, o, null, default);

        var ini = IniFile.Load(Path.Combine(_target, "OptiScaler.ini"));
        Assert.Equal(menuKey, ini.Get("Menu", "ShortcutKey"));
        Assert.Equal(polling ?? "auto", ini.Get("Hotfix", "ManualInputPolling"));
    }

    [Fact]
    public void Option_MatchesNumbersByValue()
    {
        var list = new System.Collections.ObjectModel.ObservableCollection<IniOverride> { new("DlssNr", "LocalStructure", "0.7") };
        var opt = ViewModels.SettingsOptions.Nr(list).First(x => x.Key == "LocalStructure");
        Assert.Equal("0.7", opt.Selected.Label);
        opt.Selected = opt.Choices.First(c => c.Label == "0.5");
        Assert.Equal("0.500000", list.Single().Value);
    }

    [Fact]
    public async Task AddsSrWhenGameHasNone()
    {
        File.Delete(Path.Combine(_root, @"Engine\Plugins\Runtime\Nvidia\DLSS\Binaries\ThirdParty\Win64\nvngx_dlss.dll"));
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, Full, null, default);
        Assert.Equal("NEW-nvngx_dlss.dll", T("nvngx_dlss.dll"));

        await Installer.UninstallAsync(Game(), _target, default);
        Assert.False(File.Exists(Path.Combine(_target, "nvngx_dlss.dll")));
    }

    [Fact]
    public async Task F5Build_PlacesForwarder_AndUninstallRestores()
    {
        var before = Snapshot();
        var installer = new Installer(_store);
        var o = new InstallOptions { Opti = true, Proxy = "dxgi.dll", Overrides = TestProfiles.Recommended() };

        SeedOpti("v0.1.32-f5", "OPTI-F5");
        Write(Path.Combine(ComponentStore.TagDir(Component.OptiScaler, "v0.1.32-f5"), "pkg", "nvngx.dll_dlssnr.dll"), "FORWARDER");
        await installer.InstallAsync(Game(), _target, o, null, default);
        Assert.Equal("OPTI-F5", T("dxgi.dll"));
        Assert.Equal("FORWARDER", T("nvngx.dll_dlssnr.dll"));
        Assert.Equal("v0.1.32-f5", InstallManifest.Load(_target)!.OptiTag);
        Assert.True(InstallManifest.Load(_target)!.Owns(Path.GetRelativePath(_root, Path.Combine(_target, "nvngx.dll_dlssnr.dll"))));

        await Installer.UninstallAsync(Game(), _target, default);
        Assert.Equal(before, Snapshot());
    }

    private void SeedF5Low(string tag)
    {
        SeedOpti(tag, "OPTI-F5");
        var pkg = Path.Combine(ComponentStore.TagDir(Component.OptiScaler, tag), "pkg");
        Write(Path.Combine(pkg, "nvngx.dll_dlssnr.dll"), "FORWARDER");
        Write(Path.Combine(pkg, @"OptiScaler\plugins\f5low.dll"), "F5LOW");
        Write(Path.Combine(pkg, @"OptiScaler\libxess_fg.dll"), "XESS-FG-NEW");
    }

    [Fact]
    public async Task F5Build_InstallsTheF5LowPlugin_RecordsTheFolder_AndUninstallRemovesIt()
    {
        var before = Snapshot();
        var installer = new Installer(_store);
        SeedF5Low("v0.1.38-f5");

        await installer.InstallAsync(Game(), _target, new InstallOptions { Opti = true, Proxy = "dxgi.dll" }, null, default);

        Assert.Equal("F5LOW", T(@"OptiScaler\plugins\f5low.dll"));
        Assert.Equal("XESS-FG-NEW", T(@"OptiScaler\libxess_fg.dll"));
        var m = InstallManifest.Load(_target)!;
        Assert.Equal("v0.1.38-f5", m.OptiTag);
        Assert.Contains(m.Dirs, d => d.EndsWith("OptiScaler", StringComparison.OrdinalIgnoreCase));

        await Installer.UninstallAsync(Game(), _target, default);
        Assert.False(Directory.Exists(Path.Combine(_target, "OptiScaler")));
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public async Task F5Build_WithAnOptiScalerFolderAlreadyInTheGame_TracksEachFile_AndUninstallRestoresTheGamesOwn()
    {
        Write(Path.Combine(_target, @"OptiScaler\libxess_fg.dll"), "GAME-XESS-FG");
        var before = Snapshot();
        var installer = new Installer(_store);
        SeedF5Low("v0.1.38-f5");

        await installer.InstallAsync(Game(), _target, new InstallOptions { Opti = true, Proxy = "dxgi.dll" }, null, default);

        Assert.Equal("F5LOW", T(@"OptiScaler\plugins\f5low.dll"));
        Assert.Equal("XESS-FG-NEW", T(@"OptiScaler\libxess_fg.dll"));
        var m = InstallManifest.Load(_target)!;
        Assert.True(m.Owns(Path.GetRelativePath(_root, Path.Combine(_target, @"OptiScaler\plugins\f5low.dll"))));

        await Installer.UninstallAsync(Game(), _target, default);
        Assert.Equal("GAME-XESS-FG", T(@"OptiScaler\libxess_fg.dll"));
        Assert.False(File.Exists(Path.Combine(_target, @"OptiScaler\plugins\f5low.dll")));
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public async Task F5Build_ReShadeOnlySwitch_RemovesForwarder()
    {
        var installer = new Installer(_store);
        SeedOpti("v0.1.32-f5", "OPTI-F5");
        Write(Path.Combine(ComponentStore.TagDir(Component.OptiScaler, "v0.1.32-f5"), "pkg", "nvngx.dll_dlssnr.dll"), "FORWARDER");
        await installer.InstallAsync(Game(), _target, new InstallOptions { Opti = true, Proxy = "dxgi.dll" }, null, default);
        Assert.Equal("FORWARDER", T("nvngx.dll_dlssnr.dll"));

        await installer.InstallAsync(Game(), _target, ReShadeOnly(), null, default);
        Assert.False(File.Exists(Path.Combine(_target, "nvngx.dll_dlssnr.dll")) && T("nvngx.dll_dlssnr.dll") == "FORWARDER");
    }

    [Fact]
    public async Task UpstreamDefaults_OnlyRequiredKeys_FollowComponents()
    {
        File.Delete(Path.Combine(_target, "OptiScaler.ini"));
        var installer = new Installer(_store);
        var o = new InstallOptions { Opti = true, ReShade = true, DlssNr = true, Proxy = "dxgi.dll", Overrides = ConfigProfile.Defaults() };
        await installer.InstallAsync(Game(), _target, o, null, default);

        var expected = IniFile.Parse(ReleaseIni);
        expected.Set("Plugins", "LoadReshade", "true");
        expected.Set("DlssNr", "Enabled", "true");
        Assert.Equal(expected.ToString(), T("OptiScaler.ini"));

        // ReShade and DLSSNR dropped: both keys go back to the release value.
        o = new InstallOptions { Opti = true, Proxy = "dxgi.dll", Overrides = ConfigProfile.Defaults() };
        await installer.InstallAsync(Game(), _target, o, null, default);
        Assert.Equal(ReleaseIni, T("OptiScaler.ini"));

        // An explicit profile value wins over the required one.
        o = new InstallOptions { Opti = true, DlssNr = true, Proxy = "dxgi.dll", Overrides = [new("DlssNr", "Enabled", "false")] };
        await installer.InstallAsync(Game(), _target, o, null, default);
        Assert.Equal("false", IniFile.Load(Path.Combine(_target, "OptiScaler.ini")).Get("DlssNr", "Enabled"));
    }

    [Fact]
    public void DefaultPreset_IsTheOnlyBuiltIn_WithoutOverrides_AndNotSaved()
    {
        var s = new AppSettings();
        Assert.Empty(s.IniOverrides);
        Assert.Empty(s.ReShadeOverrides);
        var def = Assert.Single(s.AllPresets);
        Assert.True(def.BuiltIn);
        Assert.Equal(ConfigProfile.DefaultName, def.Name);
        Assert.Empty(def.Opti);
        Assert.Empty(def.ReShade);

        s.Games["g"] = new GameOverride { Preset = ConfigProfile.DefaultName };
        Assert.Same(def.Name, s.PresetFor("g")!.Name);
        s.Save();
        Assert.Empty(AppSettings.Load().Presets);
    }

    [Fact]
    public void MigratePresets_ClearsRetiredRecommendedRefs_AndRenamesAClashingDefault()
    {
        var s = new AppSettings();
        s.Presets.Add(new ConfigPreset { Name = "Recommended (ApolloF)", Opti = [new("A", "b", "1")] });
        s.Presets.Add(new ConfigPreset { Name = "default", Opti = [new("A", "c", "2")] });
        s.Games["rec"] = new GameOverride { Preset = "Recommended (ApolloF)" };
        s.Games["def"] = new GameOverride { Preset = "default" };
        s.Games["local"] = new GameOverride { Preset = "Default", Presets = [new ConfigPreset { Name = "Default" }] };
        s.Games["other"] = new GameOverride { Preset = "Mine" };

        Assert.True(s.MigratePresets());

        Assert.Null(s.Games["rec"].Preset);
        var renamed = Assert.Single(s.Presets);
        Assert.Equal("Default (mine)", renamed.Name);
        Assert.Equal("A/c", Assert.Single(renamed.Opti).Id);
        Assert.Equal("Default (mine)", s.Games["def"].Preset);
        Assert.Equal("Default (mine)", s.Games["local"].Presets![0].Name);
        Assert.Equal("Default (mine)", s.Games["local"].Preset);
        Assert.Equal("Mine", s.Games["other"].Preset);
        Assert.False(s.MigratePresets());
    }

    [Fact]
    public async Task AddsSr_WithoutReplaceToggle_AndKeepsItCurrent()
    {
        File.Delete(Path.Combine(_root, @"Engine\Plugins\Runtime\Nvidia\DLSS\Binaries\ThirdParty\Win64\nvngx_dlss.dll"));
        File.Delete(Path.Combine(_target, "nvngx_dlssg.dll"));
        var installer = new Installer(_store);
        var o = new InstallOptions { Opti = true, AddMissingDlss = true, Proxy = "dxgi.dll" };
        await installer.InstallAsync(Game(), _target, o, null, default);
        Assert.Equal("NEW-nvngx_dlss.dll", T("nvngx_dlss.dll"));
        Assert.False(InstallManifest.Load(_target)!.Dlss);

        SeedDlss("v310.10.0", "NEWER");
        await installer.InstallAsync(Game(), _target, o, null, default);
        Assert.Equal("NEWER-nvngx_dlss.dll", T("nvngx_dlss.dll"));

        await Installer.UninstallAsync(Game(), _target, default);
        Assert.False(File.Exists(Path.Combine(_target, "nvngx_dlss.dll")));
    }

    [Fact]
    public async Task ReplaceOff_LeavesGameDlssAlone()
    {
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, new InstallOptions { Opti = true, AddMissingDlss = true, Proxy = "dxgi.dll" }, null, default);
        Assert.Equal("OLD-FG", T("nvngx_dlssg.dll"));
        Assert.False(File.Exists(Path.Combine(_target, "nvngx_dlss.dll")));  // game ships SR elsewhere
    }

    [Fact]
    public async Task ReShade_DownloadedBuildUsed_WhenNothingImported()
    {
        File.Delete(Path.Combine(AppPaths.Components, ComponentStore.ReShadeFile));
        var r = new ReleaseInfo { Tag = "6.8.0" };
        Write(Path.Combine(ComponentStore.TagDir(Component.ReShade, r.Tag), ComponentStore.ReShadeFile), "RESHADE-AUTO");
        ComponentStore.MarkComplete(Component.ReShade, r);
        _store.ReShade = r;

        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, new InstallOptions { ReShade = true }, null, default);
        Assert.Equal("RESHADE-AUTO", T("ReShade64.dll"));

        // Auto download off and nothing imported: a clear error instead of a silent skip.
        _store.AutoReShade = () => false;
        await Assert.ThrowsAsync<FileNotFoundException>(() => installer.InstallAsync(Game(), _target, new InstallOptions { ReShade = true }, null, default));
    }

    [Fact]
    public void ReShade_ExtractsDllFromSetupWithPrependedExe()
    {
        var zip = new MemoryStream();
        using (var a = new System.IO.Compression.ZipArchive(zip, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, body) in new[] { ("ReShade32.dll", "R32"), ("ReShade64.dll", "R64"), ("ReShade64.json", "{}") })
            {
                using var w = new StreamWriter(a.CreateEntry(name).Open());
                w.Write(body);
            }
        }
        var setup = Path.Combine(_tmp, "ReShade_Setup_6.8.0_Addon.exe");
        using (var f = File.Create(setup))
        {
            f.Write(System.Text.Encoding.ASCII.GetBytes("MZ" + new string('\0', 4094)));
            zip.Position = 0;
            zip.CopyTo(f);
        }
        var dest = Path.Combine(_tmp, "out", "ReShade64.dll");
        ComponentStore.ExtractReShade(setup, dest);
        Assert.Equal("R64", File.ReadAllText(dest));
    }

    [Theory]
    [InlineData("<a href=\"/downloads/ReShade_Setup_6.8.0.exe\">x</a><a href=\"/downloads/ReShade_Setup_6.8.0_Addon.exe\">y</a>", "6.8.0")]
    [InlineData("downloads/ReShade_Setup_6.7.3_Addon.exe downloads/ReShade_Setup_6.10.1_Addon.exe", "6.10.1")]
    [InlineData("<html>no links</html>", null)]
    public void ReShade_ParsesDownloadPage(string html, string? expected) => Assert.Equal(expected, ComponentStore.ParseReShadePage(html));

    private static InstallOptions ReShadeOnly(string proxy = "dxgi.dll") => new()
    {
        Mode = InstallMode.ReShadeOnly,
        ReShade = true,
        Mfg = true,
        Proxy = proxy,
        ReShadeOverrides = [new("OVERLAY", "TutorialProgress", "4")],
    };

    [Fact]
    public async Task ReShadeOnly_InstallsReShadeAsProxy_WithoutOptiScaler()
    {
        var before = Snapshot();
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, ReShadeOnly(), null, default);

        Assert.Equal("RESHADE", T("dxgi.dll"));                     // other mod's dxgi.dll went to the backup
        Assert.Equal("MFG-1", T(ComponentStore.MfgFile));
        Assert.Equal("4", IniFile.Load(Path.Combine(_target, "ReShade.ini")).Get("OVERLAY", "TutorialProgress"));
        Assert.False(File.Exists(Path.Combine(_target, "ReShade64.dll")));
        Assert.False(Directory.Exists(Path.Combine(_target, "OptiScaler")));
        Assert.Equal("[Hotfix]\nManualInputPolling=true\n", T("OptiScaler.ini")); // untouched
        var m = InstallManifest.Load(_target)!;
        Assert.Equal(InstallMode.ReShadeOnly, m.Mode);
        Assert.False(m.Opti);

        await Installer.UninstallAsync(Game(), _target, default);
        Assert.Equal(before.OrderBy(k => k.Key), Snapshot().OrderBy(k => k.Key));
    }

    [Theory]
    [InlineData("dxgi.dll")]
    [InlineData("winmm.dll")]
    public async Task ReShadeOnly_ToOptiScalerModeWithoutOpti_DropsReShadeProxyAndMode(string proxy)
    {
        var before = Snapshot();
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, ReShadeOnly(), null, default);
        Assert.Equal("RESHADE", T("dxgi.dll"));

        // OptiScaler mode with OptiScaler unticked: nothing may keep loading ReShade as the proxy.
        await installer.InstallAsync(Game(), _target, new InstallOptions { ReShade = true, Proxy = proxy }, null, default);
        Assert.Equal("OTHER-MOD", T("dxgi.dll"));
        Assert.False(File.Exists(Path.Combine(_target, "winmm.dll")));
        Assert.Equal("RESHADE", T("ReShade64.dll"));
        var m = InstallManifest.Load(_target)!;
        Assert.Equal(InstallMode.OptiScaler, m.Mode);
        Assert.False(m.Opti);
        Assert.True(m.ReShade);
        Assert.Null(m.Proxy);

        // OptiScaler on afterwards takes the proxy name and loads the ReShade64.dll already there.
        await installer.InstallAsync(Game(), _target, new InstallOptions { Opti = true, ReShade = true, Proxy = proxy }, null, default);
        Assert.Equal("OPTI-1", T(proxy));
        Assert.Equal("RESHADE", T("ReShade64.dll"));
        Assert.Equal(proxy, InstallManifest.Load(_target)!.Proxy);

        // And back to ReShade-only: ReShade is the proxy again, ReShade64.dll goes.
        await installer.InstallAsync(Game(), _target, ReShadeOnly(), null, default);
        Assert.Equal("RESHADE", T("dxgi.dll"));
        Assert.False(File.Exists(Path.Combine(_target, "ReShade64.dll")));
        Assert.Equal(InstallMode.ReShadeOnly, InstallManifest.Load(_target)!.Mode);

        await Installer.UninstallAsync(Game(), _target, default);
        Assert.Equal(before.OrderBy(k => k.Key), Snapshot().OrderBy(k => k.Key));
    }

    [Fact]
    public async Task SwitchingModes_LeavesNoStrayFiles()
    {
        var before = Snapshot();
        var installer = new Installer(_store);
        var opti = new InstallOptions
        {
            Opti = true,
            ReShade = true,
            Mfg = true,
            DlssNr = true,
            Proxy = "winmm.dll",
            Overrides = ConfigProfile.Defaults(),
        };

        await installer.InstallAsync(Game(), _target, opti, null, default);
        Assert.Equal("OPTI-1", T("winmm.dll"));
        Assert.Equal("RESHADE", T("ReShade64.dll"));

        // OptiScaler -> ReShade-only on dxgi.dll: OptiScaler, its ini and DLSSNR go, the hand-made ini comes back.
        await installer.InstallAsync(Game(), _target, ReShadeOnly(), null, default);
        Assert.False(File.Exists(Path.Combine(_target, "winmm.dll")));
        Assert.False(File.Exists(Path.Combine(_target, "ReShade64.dll")));
        Assert.False(File.Exists(Path.Combine(_target, ComponentStore.DlssNrFile)));
        Assert.False(Directory.Exists(Path.Combine(_target, "OptiScaler")));
        Assert.False(Directory.Exists(Path.Combine(_target, "Licenses")));
        Assert.Equal("[Hotfix]\nManualInputPolling=true\n", T("OptiScaler.ini"));
        Assert.Equal("RESHADE", T("dxgi.dll"));
        var m = InstallManifest.Load(_target)!;
        Assert.False(m.Opti);
        Assert.False(m.DlssNr);
        Assert.Empty(m.OptiIni);

        // Back to OptiScaler on winmm.dll: the ReShade proxy on dxgi.dll is removed and the other mod's dxgi.dll restored.
        await installer.InstallAsync(Game(), _target, opti, null, default);
        Assert.Equal("OTHER-MOD", T("dxgi.dll"));
        Assert.Equal("OPTI-1", T("winmm.dll"));
        Assert.Equal("RESHADE", T("ReShade64.dll"));
        Assert.Equal(InstallMode.OptiScaler, InstallManifest.Load(_target)!.Mode);

        await Installer.UninstallAsync(Game(), _target, default);
        Assert.Equal(before.OrderBy(k => k.Key), Snapshot().OrderBy(k => k.Key));
    }

    [Fact]
    public async Task ReShadeOnly_WithoutReShade_Throws()
    {
        var o = new InstallOptions { Mode = InstallMode.ReShadeOnly, Mfg = true };
        await Assert.ThrowsAsync<InvalidOperationException>(() => new Installer(_store).InstallAsync(Game(), _target, o, null, default));
    }

    [Fact]
    public void ProxyChecks_FalseForPlainAndMissingFiles()
    {
        var plain = Path.Combine(_tmp, "dxgi.dll");
        File.WriteAllText(plain, "not a PE file");
        var missing = Path.Combine(_tmp, "winmm.dll");

        Assert.False(Installer.IsOptiScaler(plain));
        Assert.False(Installer.IsReShade(plain));
        Assert.False(Installer.IsOptiScaler(missing));
        Assert.False(Installer.IsReShade(missing));
    }

    // ---------- review 2026-10: crafted, moved or broken install records ----------

    private string Engine(string file) => Path.Combine(_root, @"Engine\Plugins\Runtime\Nvidia\DLSS\Binaries\ThirdParty\Win64", file);

    /// <summary>A folder next to the game that no install record may reach.</summary>
    private string Victim()
    {
        var v = Path.Combine(_tmp, "Victim");
        Write(Path.Combine(v, "keep.txt"), "precious");
        return v;
    }

    private void EditManifest(Action<InstallManifest> edit)
    {
        var m = InstallManifest.Read(_target)!;
        edit(m);
        m.Save(_target);
    }

    private IEnumerable<string> BackupContents() =>
        Directory.EnumerateFiles(InstallManifest.BackupDirFor(_target), "*", SearchOption.AllDirectories).Select(File.ReadAllText);

    private static void Junction(string link, string target)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        };
        using var p = System.Diagnostics.Process.Start(psi)!;
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
    }

    [Theory]
    [InlineData("dir-up")]
    [InlineData("dir-absolute")]
    [InlineData("dir-outside-install-folder")]
    [InlineData("root-up")]
    [InlineData("file-up")]
    [InlineData("backup-original-up")]
    [InlineData("backup-escapes-backup-folder")]
    [InlineData("backup-absolute")]
    [InlineData("file-absolute")]
    [InlineData("file-install-tag-up")]
    [InlineData("root-absolute")]
    [InlineData("file-unc-outside")]
    public async Task CraftedManifest_UninstallRefuses_AndTouchesNothingOutside(string attack)
    {
        var victim = Victim();
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, new InstallOptions { Dlss = true }, null, default);
        Write(Path.Combine(InstallManifest.BackupDirFor(_target), "evil.dll"), "EVIL");
        EditManifest(m =>
        {
            switch (attack)
            {
                case "dir-up": m.Dirs.Add(@"..\Victim"); break;
                case "dir-absolute": m.Dirs.Add(victim); break;
                case "dir-outside-install-folder": m.Dirs.Add("Engine"); break;
                case "root-up": m.RootRel = @"..\..\..\.."; m.Dirs.Add("Victim"); break;
                case "file-up": m.Files.Add(@"..\Victim\keep.txt"); break;
                case "backup-original-up": m.Backups.Add(new BackupEntry { Original = @"..\Victim\evil.dll", Backup = "evil.dll" }); break;
                case "backup-escapes-backup-folder": m.Backups.Add(new BackupEntry { Original = "Game.exe", Backup = @"..\..\..\..\..\..\Victim\keep.txt" }); break;
                case "backup-absolute": m.Backups.Add(new BackupEntry { Original = "Game.exe", Backup = Path.Combine(victim, "keep.txt") }); break;
                case "file-absolute": m.Files.Add(Path.Combine(victim, "keep.txt")); break;
                case "file-install-tag-up": m.Files.Add(InstallManifest.InstallTag + @"\..\..\..\..\Victim\keep.txt"); break;
                case "root-absolute": m.RootRel = _tmp; m.Dirs.Add("Victim"); break;
                case "file-unc-outside": m.Files.Add(Unc(Path.Combine(victim, "keep.txt")) ?? Path.Combine(victim, "keep.txt")); break;
            }
        });
        var before = Snapshot();

        await Assert.ThrowsAsync<UnsafeManifestException>(() => Installer.UninstallAsync(Game(), _target, default));
        await Assert.ThrowsAsync<UnsafeManifestException>(() => Installer.RestoreDlssAsync(Game(), _target, default));

        Assert.Equal(["keep.txt"], Directory.EnumerateFiles(victim).Select(Path.GetFileName));
        Assert.Equal("precious", File.ReadAllText(Path.Combine(victim, "keep.txt")));
        Assert.Equal(before.OrderBy(k => k.Key), Snapshot().OrderBy(k => k.Key));
    }

    [Fact]
    public async Task CraftedManifest_LaunchStyleReinstall_RefusesProxyOutsideTheGame()
    {
        // A launcher-style reinstall works from the record: its proxy and files must not reach outside either.
        var victim = Victim();
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, Full, null, default);
        EditManifest(m =>
        {
            m.Proxy = @"..\..\..\..\Victim\keep.txt";
            m.Files.Add(@"..\Victim\keep.txt");
        });

        await Assert.ThrowsAsync<UnsafeManifestException>(() => installer.InstallAsync(Game(), _target, ReShadeOnly(), null, default));
        Assert.Equal("precious", File.ReadAllText(Path.Combine(victim, "keep.txt")));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            installer.InstallAsync(Game(), _target, new InstallOptions { Opti = true, Proxy = @"..\..\evil.dll" }, null, default));
    }

    [Fact]
    public async Task ManifestPathThroughJunction_IsRefused()
    {
        var victim = Victim();
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, new InstallOptions { Dlss = true }, null, default);
        var link = Path.Combine(_target, "Link");
        Junction(link, victim);
        try
        {
            EditManifest(m => m.Files.Add(@"Game\Binaries\Win64\Link\keep.txt"));

            await Assert.ThrowsAsync<UnsafeManifestException>(() => Installer.UninstallAsync(Game(), _target, default));
            Assert.Equal("precious", File.ReadAllText(Path.Combine(victim, "keep.txt")));
        }
        finally
        {
            Directory.Delete(link); // removes the junction only; a recursive delete of the temp folder can't
        }
    }

    [Fact]
    public async Task SameFolderFromNarrowerRoot_IsRefused_OriginalsStayRestorable()
    {
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, new InstallOptions { Dlss = true }, null, default);

        // "Add game folder" picked Game\Game: the SR backup at Game\Engine is out of its reach.
        var inner = GameScanner.Inspect(new GameEntry("Game", Path.Combine(_root, "Game"), "Manual"));
        await Assert.ThrowsAsync<UnsafeManifestException>(() => installer.InstallAsync(inner, _target, new InstallOptions { Dlss = true }, null, default));

        await Installer.RestoreDlssAsync(Game(), _target, default);
        Assert.Equal("OLD-FG", T("nvngx_dlssg.dll"));
        Assert.Equal("OLD-SR", File.ReadAllText(Engine("nvngx_dlss.dll")));
    }

    [Fact]
    public async Task SameFolderFromWiderRoot_RebasesRecord_RestoreReturnsOriginals()
    {
        var before = Snapshot();
        var installer = new Installer(_store);
        var inner = GameScanner.Inspect(new GameEntry("Game", Path.Combine(_root, "Game"), "Manual"));
        await installer.InstallAsync(inner, _target, new InstallOptions { Dlss = true }, null, default);
        await installer.InstallAsync(Game(), _target, new InstallOptions { Dlss = true }, null, default);

        await Installer.RestoreDlssAsync(Game(), _target, default);
        Assert.Equal(before.OrderBy(k => k.Key), Snapshot().OrderBy(k => k.Key));
    }

    [Fact]
    public async Task UnreadableManifest_InstallRefuses_BackupsSurvive()
    {
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, new InstallOptions { Dlss = true }, null, default);
        File.WriteAllText(InstallManifest.PathFor(_target), "{ truncated");

        await Assert.ThrowsAsync<InvalidDataException>(() => installer.InstallAsync(Game(), _target, new InstallOptions { Dlss = true }, null, default));
        Assert.Contains("OLD-FG", BackupContents());
        Assert.Equal("NEW-nvngx_dlssg.dll", T("nvngx_dlssg.dll"));
        Assert.Null(InstallManifest.Load(_target)); // display code still just sees "not installed"
    }

    [Fact]
    public async Task LostManifest_NewInstallNeverOverwritesSavedOriginals()
    {
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, new InstallOptions { Dlss = true }, null, default);
        File.Delete(InstallManifest.PathFor(_target));

        await installer.InstallAsync(Game(), _target, new InstallOptions { Dlss = true }, null, default);
        Assert.Contains("OLD-FG", BackupContents());
        Assert.Contains("OLD-SR", BackupContents());
    }

    [Fact]
    public async Task LaunchReinstall_KeepsInstalledOptiAndMfgVersions()
    {
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, Full, null, default);
        SeedOpti("v0.1.31-f5", "OPTI-2");
        SeedMfg("2.0", "MFG-2");

        var m = InstallManifest.Read(_target)!;
        await installer.InstallAsync(Game(), _target, Full.KeepingInstalledVersions(m), null, default);
        Assert.Equal("OPTI-1", T("dxgi.dll"));
        Assert.Equal("MFG-1", T(ComponentStore.MfgFile));
        Assert.Equal("v0.1.30-f5", InstallManifest.Read(_target)!.OptiTag);
        Assert.Equal("1.0", InstallManifest.Read(_target)!.MfgTag);

        // The installed release left the cache: OptiScaler is left alone rather than upgraded.
        Directory.Delete(ComponentStore.TagDir(Component.OptiScaler, "v0.1.30-f5"), true);
        var o = Full.KeepingInstalledVersions(InstallManifest.Read(_target)!);
        Assert.False(o.Opti);
        Assert.True(o.Mfg);
        await installer.InstallAsync(Game(), _target, o, null, default);
        Assert.Equal("OPTI-1", T("dxgi.dll"));

        // A click in DLSS5 Updater (no pin) moves to the newest release.
        await installer.InstallAsync(Game(), _target, Full, null, default);
        Assert.Equal("OPTI-2", T("dxgi.dll"));
        Assert.Equal("MFG-2", T(ComponentStore.MfgFile));
    }

    [Fact]
    public async Task RestoreDlss_KeepsAFileTheGameUpdatedSince()
    {
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, new InstallOptions { Dlss = true }, null, default);
        File.WriteAllText(Path.Combine(_target, "nvngx_dlssg.dll"), "GAME-PATCH-3.8");

        await Installer.RestoreDlssAsync(Game(), _target, default);
        Assert.Equal("GAME-PATCH-3.8", T("nvngx_dlssg.dll"));
        Assert.Equal("OLD-SR", File.ReadAllText(Engine("nvngx_dlss.dll")));
    }

    /// <summary>An install folder the user picked outside the game (the folder dialog allows any folder).</summary>
    private string Elsewhere()
    {
        var dir = Path.Combine(_tmp, "Elsewhere");
        Write(Path.Combine(dir, "dxgi.dll"), "ELSEWHERE-MOD");
        return dir;
    }

    [Fact]
    public async Task InstallFolderOutsideGame_InstallUpdateUninstall_RoundTrip()
    {
        var elsewhere = Elsewhere();
        var before = Snapshot();
        var beforeElsewhere = Snapshot(elsewhere);
        var installer = new Installer(_store);

        await installer.InstallAsync(Game(), elsewhere, Full, null, default);
        Assert.Equal("OPTI-1", File.ReadAllText(Path.Combine(elsewhere, "dxgi.dll")));
        Assert.Equal("MFG-1", File.ReadAllText(Path.Combine(elsewhere, ComponentStore.MfgFile)));
        Assert.Equal("NEW-nvngx_dlssg.dll", T("nvngx_dlssg.dll"));

        SeedOpti("v0.1.31-f5", "OPTI-2");
        await installer.InstallAsync(Game(), elsewhere, Full, null, default);
        Assert.Equal("OPTI-2", File.ReadAllText(Path.Combine(elsewhere, "dxgi.dll")));

        await Installer.UninstallAsync(Game(), elsewhere, default);
        Assert.Equal(before.OrderBy(k => k.Key), Snapshot().OrderBy(k => k.Key));
        Assert.Equal(beforeElsewhere.OrderBy(k => k.Key), Snapshot(elsewhere).OrderBy(k => k.Key));
        Assert.False(Directory.Exists(InstallManifest.DirFor(elsewhere)));
    }

    [Fact]
    public async Task InstallFolderOutsideGame_RecordWrittenByEarlierVersion_StillUninstalls()
    {
        // The record 1.5.1 writes for such a folder: game root and our files reached through "..".
        var elsewhere = Elsewhere();
        var savedMod = Path.Combine(InstallManifest.BackupDirFor(elsewhere), @"_up\Elsewhere\dxgi.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(savedMod)!);
        File.Move(Path.Combine(elsewhere, "dxgi.dll"), savedMod);
        Write(Path.Combine(elsewhere, "dxgi.dll"), "OPTI-1");
        Write(Path.Combine(elsewhere, @"OptiScaler\libxess.dll"), "XESS");
        Write(Path.Combine(InstallManifest.BackupDirFor(elsewhere), @"Game\Binaries\Win64\nvngx_dlssg.dll"), "OLD-FG");
        File.WriteAllText(Path.Combine(_target, "nvngx_dlssg.dll"), "NEW-nvngx_dlssg.dll");
        File.WriteAllText(InstallManifest.PathFor(elsewhere), """
            {
              "Schema": 1,
              "RootRel": "..\\Game",
              "Proxy": "dxgi.dll",
              "Mode": "OptiScaler",
              "Opti": true,
              "Dlss": true,
              "Files": [ "..\\Elsewhere\\dxgi.dll" ],
              "Dirs": [ "..\\Elsewhere\\OptiScaler" ],
              "Backups": [
                { "Original": "..\\Elsewhere\\dxgi.dll", "Backup": "_up\\Elsewhere\\dxgi.dll", "Kind": "file" },
                { "Original": "Game\\Binaries\\Win64\\nvngx_dlssg.dll", "Backup": "Game\\Binaries\\Win64\\nvngx_dlssg.dll", "Kind": "dlss" }
              ]
            }
            """);

        var m = InstallManifest.Read(elsewhere)!;
        m.Contain(elsewhere, _root);
        Assert.Equal([@"|install|\dxgi.dll"], m.Files);
        Assert.Equal([@"|install|\OptiScaler"], m.Dirs);
        Assert.NotNull(m.BackupOf(@"|install|\dxgi.dll"));

        await Installer.UninstallAsync(Game(), elsewhere, default);
        Assert.Equal("ELSEWHERE-MOD", File.ReadAllText(Path.Combine(elsewhere, "dxgi.dll")));
        Assert.False(Directory.Exists(Path.Combine(elsewhere, "OptiScaler")));
        Assert.Equal("OLD-FG", T("nvngx_dlssg.dll"));
        Assert.False(Directory.Exists(InstallManifest.DirFor(elsewhere)));
    }

    /// <summary>The same path through the admin share (\\localhost\C$\…), or null where that share isn't reachable.</summary>
    private static string? Unc(string local)
    {
        var share = $@"\\localhost\{local[0]}$";
        return Directory.Exists(share + @"\") ? share + local[2..] : null;
    }

    /// <summary>A drive letter mapped onto a folder with subst: to path handling, another volume.</summary>
    private sealed class Subst : IDisposable
    {
        public string? Drive { get; }

        public Subst(string dir)
        {
            var used = DriveInfo.GetDrives().Select(d => char.ToUpperInvariant(d.Name[0])).ToHashSet();
            foreach (var letter in "RSTUVWXYZ".Where(l => !used.Contains(l)))
                if (Run($"{letter}: \"{dir}\"") == 0) { Drive = $@"{letter}:\"; return; }
        }

        private static int Run(string args)
        {
            var psi = new System.Diagnostics.ProcessStartInfo("subst.exe", args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
            };
            using var p = System.Diagnostics.Process.Start(psi)!;
            p.WaitForExit();
            return p.ExitCode;
        }

        public void Dispose()
        {
            if (Drive is not null) Run($"{Drive[..2]} /d");
        }
    }

    /// <summary>The install folder <paramref name="local"/> as reached on another volume than the game, or null where this machine can't.</summary>
    private string? OnOtherVolume(string how, string local, Subst? subst) => how switch
    {
        "subst" => subst?.Drive is { } d ? Path.Combine(d, Path.GetRelativePath(_tmp, local)) : null,
        _ => Unc(local),
    };

    [Theory]
    [InlineData("subst")]
    [InlineData("unc")]
    public async Task InstallFolderOnAnotherVolume_InstallUpdateRestoreUninstall_RoundTrip(string how)
    {
        var elsewhere = Elsewhere();
        using var subst = how == "subst" ? new Subst(_tmp) : null;
        var via = OnOtherVolume(how, elsewhere, subst);
        if (via is null) return; // no free drive letter or admin share here
        var before = Snapshot();
        var beforeElsewhere = Snapshot(elsewhere);
        var installer = new Installer(_store);

        await installer.InstallAsync(Game(), via, Full, null, default);
        Assert.Equal("OPTI-1", File.ReadAllText(Path.Combine(elsewhere, "dxgi.dll")));
        Assert.Equal("NEW-nvngx_dlssg.dll", T("nvngx_dlssg.dll"));
        Assert.False(File.Exists(Path.Combine(elsewhere, "dxgi.dll.1")));
        var m = InstallManifest.Read(via)!;
        Assert.Contains(@"|install|\dxgi.dll", m.Files);
        Assert.All(m.Files.Concat(m.Dirs).Concat(m.Backups.SelectMany(b => new[] { b.Original, b.Backup })),
            e => Assert.False(Path.IsPathRooted(e), e));

        SeedOpti("v0.1.31-f5", "OPTI-2");
        await installer.InstallAsync(Game(), via, Full, null, default);
        Assert.Equal("OPTI-2", File.ReadAllText(Path.Combine(elsewhere, "dxgi.dll")));

        await Installer.RestoreDlssAsync(Game(), via, default);
        Assert.Equal("OLD-FG", T("nvngx_dlssg.dll"));
        Assert.Equal("OLD-SR", File.ReadAllText(Engine("nvngx_dlss.dll")));

        await Installer.UninstallAsync(Game(), via, default);
        Assert.Equal(before.OrderBy(k => k.Key), Snapshot().OrderBy(k => k.Key));
        Assert.Equal(beforeElsewhere.OrderBy(k => k.Key), Snapshot(elsewhere).OrderBy(k => k.Key));
        Assert.False(Directory.Exists(InstallManifest.DirFor(elsewhere)));
    }

    [Theory]
    [InlineData("subst")]
    [InlineData("unc")]
    public async Task InstallFolderOnAnotherVolume_RecordWrittenBy0ed78f7_RestoresDisplacedOriginal(string how)
    {
        // 0ed78f7 recorded full paths for such a folder and left the displaced dxgi.dll beside itself as dxgi.dll.1.
        var elsewhere = Elsewhere();
        using var subst = how == "subst" ? new Subst(_tmp) : null;
        var via = OnOtherVolume(how, elsewhere, subst);
        if (via is null) return;
        var proxy = Path.Combine(via, "dxgi.dll");
        File.Move(Path.Combine(elsewhere, "dxgi.dll"), Path.Combine(elsewhere, "dxgi.dll.1"));
        Write(Path.Combine(elsewhere, "dxgi.dll"), "OPTI-1");
        Write(Path.Combine(elsewhere, @"OptiScaler\libxess.dll"), "XESS");
        Write(Path.Combine(InstallManifest.BackupDirFor(elsewhere), @"Game\Binaries\Win64\nvngx_dlssg.dll"), "OLD-FG");
        File.WriteAllText(Path.Combine(_target, "nvngx_dlssg.dll"), "NEW-nvngx_dlssg.dll");
        new InstallManifest
        {
            RootRel = _root,
            Proxy = "dxgi.dll",
            Mode = InstallMode.OptiScaler,
            Opti = true,
            Dlss = true,
            Files = [proxy],
            Dirs = [Path.Combine(via, "OptiScaler")],
            Backups =
            [
                new BackupEntry { Original = proxy, Backup = proxy + ".1", Kind = "file" },
                new BackupEntry { Original = @"Game\Binaries\Win64\nvngx_dlssg.dll", Backup = @"Game\Binaries\Win64\nvngx_dlssg.dll", Kind = "dlss" },
            ],
        }.Save(via);
        var installer = new Installer(_store);

        await Installer.RestoreDlssAsync(Game(), via, default);
        Assert.Equal("OLD-FG", T("nvngx_dlssg.dll"));
        Assert.Equal([@"|install|\dxgi.dll"], InstallManifest.Read(via)!.Files);

        await Installer.UninstallAsync(Game(), via, default);
        Assert.Equal("ELSEWHERE-MOD", File.ReadAllText(Path.Combine(elsewhere, "dxgi.dll")));
        Assert.Equal(["dxgi.dll"], Directory.EnumerateFileSystemEntries(elsewhere).Select(Path.GetFileName));
    }

    [Fact]
    public void ManifestEntries_RoundTripForEveryKindOfInstallFolder()
    {
        var inGame = Path.Combine(_target, "dxgi.dll");
        Assert.Equal(@"Game\Binaries\Win64\dxgi.dll", InstallManifest.Entry(inGame, _target, _root));
        foreach (var target in new[] { @"D:\Mods", @"\\nas\games\Mods", Path.Combine(_tmp, "Elsewhere") })
        {
            var file = Path.Combine(target, @"OptiScaler\libxess.dll");
            var entry = InstallManifest.Entry(file, target, _root);
            Assert.Equal(@"|install|\OptiScaler\libxess.dll", entry);
            Assert.Equal(file, InstallManifest.Resolve(entry, target, _root));
        }
        Assert.Throws<UnsafeManifestException>(() => InstallManifest.Entry(@"E:\Other\x.dll", @"D:\Mods", _root));
        foreach (var bad in new[] { @"|install|", @"|install|\", @"|install|\C:\x.dll", @"\\?\C:\x.dll", @"C:\x.dll:stream", "x.dll:stream", @"\x.dll" })
            Assert.Throws<UnsafeManifestException>(() => InstallManifest.Resolve(bad, @"D:\Mods", _root));
    }

    [Fact]
    public async Task Uninstall_FailsPartWay_RetryKeepsOriginalsAlreadyRestored()
    {
        var before = Snapshot();
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, Full, null, default);

        // The game's SR dll is held open: its restore fails after dxgi.dll's original is already back.
        using (new FileStream(Engine("nvngx_dlss.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
            await Assert.ThrowsAnyAsync<Exception>(() => Installer.UninstallAsync(Game(), _target, default));
        Assert.Equal("OTHER-MOD", T("dxgi.dll"));

        await Installer.UninstallAsync(Game(), _target, default);
        Assert.Equal(before.OrderBy(k => k.Key), Snapshot().OrderBy(k => k.Key));
        Assert.False(Directory.Exists(InstallManifest.DirFor(_target)));
    }

    [Fact]
    public async Task Uninstall_FileHeldOpen_ReportsGameFileInUse()
    {
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, Full, null, default);

        using (new FileStream(Engine("nvngx_dlss.dll"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            await Assert.ThrowsAsync<GameFileInUseException>(() => Installer.UninstallAsync(Game(), _target, default));

        await Installer.UninstallAsync(Game(), _target, default);
    }

    [Fact]
    public async Task RestoreDlss_FileHeldOpen_ReportsGameFileInUse()
    {
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, Full, null, default);

        using (new FileStream(Engine("nvngx_dlss.dll"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            await Assert.ThrowsAsync<GameFileInUseException>(() => Installer.RestoreDlssAsync(Game(), _target, default));
    }

    [Fact]
    public async Task Uninstall_ReadOnlyFileInsideOurFolder_StillCompletes()
    {
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, new InstallOptions { Dlss = true }, null, default);
        var held = Path.Combine(_target, "OptiScaler", "sub", "locked.txt");
        Write(held, "X");
        File.SetAttributes(held, FileAttributes.ReadOnly);
        EditManifest(m => m.Dirs.Add(InstallManifest.Entry(Path.Combine(_target, "OptiScaler"), _target, _root)));

        await Installer.UninstallAsync(Game(), _target, default);

        Assert.False(Directory.Exists(Path.Combine(_target, "OptiScaler")));
        Assert.False(Directory.Exists(InstallManifest.DirFor(_target)));
    }

    [Fact]
    public void GitHubToken_IsSavedEncrypted_AndPlainTextIsMigrated()
    {
        const string token = "github_pat_TEST_ONLY_not_a_real_token";
        new AppSettings { GitHubToken = token }.Save();
        Assert.DoesNotContain(token, File.ReadAllText(AppPaths.SettingsFile));
        Assert.Equal(token, AppSettings.Load().GitHubToken);

        // settings.json from 1.5.1: the plain token is read, then rewritten encrypted.
        File.WriteAllText(AppPaths.SettingsFile, $"{{ \"GitHubToken\": \"{token}\" }}");
        Assert.Equal(token, AppSettings.Load().GitHubToken);
        Assert.DoesNotContain(token, File.ReadAllText(AppPaths.SettingsFile));
        Assert.Equal(token, AppSettings.Load().GitHubToken);
    }

    [Fact]
    public void ModLabel_names_loader_then_addons()
    {
        Assert.Null(new InstallManifest { Dlss = true }.ModLabel());
        Assert.Equal("OptiScaler", new InstallManifest { Opti = true, ReShade = true, DlssNr = true }.ModLabel());
        Assert.Equal("OptiScaler + MFG", new InstallManifest { Opti = true, Mfg = true }.ModLabel());
        Assert.Equal("ReShade + ShortFuse + Lecram",
            new InstallManifest { Mode = InstallMode.ReShadeOnly, ReShade = true, RenoDx = true, Lecram = true }.ModLabel());
        Assert.Equal("ReShade + Uplift", new InstallManifest { Mode = InstallMode.ReShadeOnly, ReShade = true, Uplift = true }.ModLabel());
        Assert.Equal("OptiScaler + DFC + Streamline", new InstallManifest { Opti = true, Dfc = true, Streamline = true }.ModLabel());
    }

    // ---------- proxy changes, MFG removal, swap safety, read-only files ----------

    private string Rel(string full) => Path.GetRelativePath(_root, full);

    [Fact]
    public async Task ReShadeOnly_ProxyChange_RemovesOldProxyAndRestoresItsOriginal()
    {
        var before = Snapshot();
        var installer = new Installer(_store);
        var o = new InstallOptions { Mode = InstallMode.ReShadeOnly, ReShade = true, Proxy = "dxgi.dll" };
        await installer.InstallAsync(Game(), _target, o, null, default);
        Assert.Equal("RESHADE", T("dxgi.dll"));

        await installer.InstallAsync(Game(), _target, o with { Proxy = "d3d11.dll" }, null, default);
        Assert.Equal("RESHADE", T("d3d11.dll"));
        Assert.Equal("OTHER-MOD", T("dxgi.dll"));
        var m = InstallManifest.Read(_target)!;
        Assert.Equal("d3d11.dll", m.Proxy);
        Assert.False(m.Owns(Rel(Path.Combine(_target, "dxgi.dll"))));
        Assert.Null(m.BackupOf(Rel(Path.Combine(_target, "dxgi.dll"))));

        await Installer.UninstallAsync(Game(), _target, default);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public async Task OptiScalerMode_ProxyChange_RestoresTheOldProxysOriginal()
    {
        var before = Snapshot();
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, Full, null, default);
        Assert.Equal("OPTI-1", T("dxgi.dll"));

        await installer.InstallAsync(Game(), _target, Full with { Proxy = "winmm.dll" }, null, default);
        Assert.Equal("OPTI-1", T("winmm.dll"));
        Assert.Equal("OTHER-MOD", T("dxgi.dll"));
        Assert.Equal("winmm.dll", InstallManifest.Read(_target)!.Proxy);

        await Installer.UninstallAsync(Game(), _target, default);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public async Task MfgUnticked_RemovesTheAddon_SoTheBuiltInUnlockCanTakeOver()
    {
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, Full, null, default);
        Assert.Equal("MFG-1", T(ComponentStore.MfgFile));

        var builtIn = Full with { Mfg = false, Overrides = [.. TestProfiles.Recommended(), new("DLSSG", "AdaMfgUnlock", "true")] };
        await installer.InstallAsync(Game(), _target, builtIn, null, default);
        Assert.False(File.Exists(Path.Combine(_target, ComponentStore.MfgFile)));
        Assert.Equal("true", IniFile.Load(Path.Combine(_target, "OptiScaler.ini")).Get("DLSSG", "AdaMfgUnlock"));
        var m = InstallManifest.Read(_target)!;
        Assert.False(m.Mfg);
        Assert.Null(m.MfgTag);
        Assert.False(m.Owns(Rel(Path.Combine(_target, ComponentStore.MfgFile))));

        // "Update all" reproduces the record: no add-on, so nothing clashes with the built-in unlock.
        await installer.InstallAsync(Game(), _target, builtIn with { Mfg = m.Mfg }, null, default);
        Assert.False(File.Exists(Path.Combine(_target, ComponentStore.MfgFile)));
    }

    [Fact]
    public async Task MfgReleaseLeftTheCache_ReinstallKeepsTheAddon_AndStillGuardsTheBuiltInUnlock()
    {
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, Full, null, default);
        Directory.Delete(ComponentStore.TagDir(Component.MfgUnlock, "1.0"), true);

        var o = Full.KeepingInstalledVersions(InstallManifest.Read(_target)!);
        Assert.False(o.Mfg);
        Assert.True(o.KeepMfg);
        await installer.InstallAsync(Game(), _target, o, null, default);
        Assert.Equal("MFG-1", T(ComponentStore.MfgFile));
        Assert.True(InstallManifest.Read(_target)!.Mfg);

        var withBuiltIn = o with { Overrides = [.. TestProfiles.Recommended(), new("DLSSG", "AdaMfgUnlock", "true")] };
        await Assert.ThrowsAsync<InvalidOperationException>(() => installer.InstallAsync(Game(), _target, withBuiltIn, null, default));
    }

    [Fact]
    public async Task MfgAddonWithOpti_WritesOptiScalersOwnMfgOff_ByDefault()
    {
        await new Installer(_store).InstallAsync(Game(), _target, Full, null, default);

        var ini = IniFile.Load(Path.Combine(_target, "OptiScaler.ini"));
        Assert.Equal("false", ini.Get("DLSSG", "AdaMfgUnlock"));
        Assert.Equal("false", ini.Get("DLSSG", "AmpereMfgUnlock"));
        Assert.Equal("MFG-1", T(ComponentStore.MfgFile));
        Assert.Empty(Installer.Conflicts(_target, Full));
        Assert.Null(InstallManifest.Read(_target)!.ConfirmedConflict);
    }

    [Fact]
    public async Task MfgAddonWithOpti_UserValueWins_RuleFires_AndNothingChangesUntilConfirmed()
    {
        File.WriteAllText(Path.Combine(_target, "OptiScaler.ini"), "[DLSSG]\nAdaMfgUnlock=true\n");
        var before = Snapshot();

        var conflicts = Installer.Conflicts(_target, Full);
        Assert.Contains("AdaMfgUnlock", Assert.Single(conflicts));
        Assert.DoesNotContain("AmpereMfgUnlock", conflicts[0]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => new Installer(_store).InstallAsync(Game(), _target, Full, null, default));
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public async Task MfgAddonWithOpti_AConfirmationStoredBy300_StillMatches()
    {
        File.WriteAllText(Path.Combine(_target, "OptiScaler.ini"), "[DLSSG]\nAdaMfgUnlock=true\nAmpereMfgUnlock=1\n");
        const string stored = "OptiScaler's built-in MFG unlock ([DLSSG] AdaMfgUnlock, AmpereMfgUnlock) is on next to the MFG Unlock add-on: both unlock MFG, and OptiScaler says never to combine them.";

        Assert.Equal(stored, Installer.ConflictKey(Installer.Conflicts(_target, Full)));
        await new Installer(_store).InstallAsync(Game(), _target, Full with { ConfirmedConflict = stored }, null, default);
        Assert.Equal(stored, InstallManifest.Read(_target)!.ConfirmedConflict);
    }

    [Fact]
    public async Task MfgAddonWithOpti_ConfirmedOverride_KeepsBoth_AndTheWarningStays()
    {
        var keepBoth = Full with { Overrides = [.. TestProfiles.Recommended(), new("DLSSG", "AdaMfgUnlock", "true")] };
        var key = Installer.ConflictKey(Installer.Conflicts(_target, keepBoth));
        Assert.NotEmpty(key);
        var installer = new Installer(_store);

        await installer.InstallAsync(Game(), _target, keepBoth with { ConfirmedConflict = key }, null, default);

        Assert.Equal("true", IniFile.Load(Path.Combine(_target, "OptiScaler.ini")).Get("DLSSG", "AdaMfgUnlock"));
        Assert.Equal("MFG-1", T(ComponentStore.MfgFile));
        var m = InstallManifest.Read(_target)!;
        Assert.Equal(key, m.ConfirmedConflict);

        // "Update all" reproduces the record and stays confirmed; a changed selection is asked again.
        var again = keepBoth with { ConfirmedConflict = m.ConfirmedConflict };
        await installer.InstallAsync(Game(), _target, again, null, default);
        Assert.Equal(key, InstallManifest.Read(_target)!.ConfirmedConflict);
        await Assert.ThrowsAsync<InvalidOperationException>(() => installer.InstallAsync(Game(), _target,
            again with { Overrides = [.. again.Overrides, new("DLSSG", "AmpereMfgUnlock", "true")] }, null, default));

        // Dropping the clash clears the stored confirmation.
        await installer.InstallAsync(Game(), _target, Full with { Mfg = false, Overrides = [.. TestProfiles.Recommended(), new("DLSSG", "AdaMfgUnlock", "true")] }, null, default);
        Assert.Null(InstallManifest.Read(_target)!.ConfirmedConflict);
    }

    private const string F5OldIni = ReleaseIni + "[HDR]\nForceHDR=auto\nUseHDR10=auto\nSkipColorSpace=auto\n[DLSSG]\nAdaMfgUnlock=false\nAmpereMfgUnlock=false\n";
    private const string F5NewIni = ReleaseIni + "[MFGUnlock]\nXeFG=auto\nRTX40=auto\nRTX2030=auto\n[HDR]\nEnabled=auto\nUseHDR10=auto\nPeakNits=auto\n";

    /// <summary>An F5 package; from 0.1.33 it carries NVIDIA's DLSS-G and Streamline set in OptiScaler\streamline.</summary>
    private void SeedF5(string tag, string ini, bool bundledStreamline)
    {
        SeedOpti(tag, "OPTI-F5");
        var pkg = Path.Combine(ComponentStore.TagDir(Component.OptiScaler, tag), "pkg");
        Write(Path.Combine(pkg, "OptiScaler.ini"), ini);
        Write(Path.Combine(pkg, "nvngx.dll_dlssnr.dll"), "FORWARDER");
        if (!bundledStreamline) return;
        Write(Path.Combine(pkg, @"OptiScaler\streamline\nvngx_dlssg.dll"), "F5-DLSSG");
        Write(Path.Combine(pkg, @"OptiScaler\streamline\sl.interposer.dll"), "F5-SL-INTERPOSER");
        Write(Path.Combine(pkg, @"OptiScaler\streamline\sl.dlss_g.dll"), "F5-SL-DLSSG");
    }

    [Fact]
    public async Task F5BundledStreamline_IsInstalledAndRecorded_ButNeverSwappedOrCountedAsTheGames()
    {
        var slCache = Path.Combine(ComponentStore.TagDir(Component.Streamline, "v2.14.16"), "x64");
        foreach (var f in new[] { "sl.interposer.dll", "sl.common.dll", "sl.dlss_g.dll" }) Write(Path.Combine(slCache, f), "SL-SDK-" + f);
        var sl = new ReleaseInfo { Tag = "v2.14.16" };
        ComponentStore.MarkComplete(Component.Streamline, sl);
        _store.Streamline = sl;
        var before = Snapshot();
        SeedF5("v0.1.34-f5", F5NewIni, bundledStreamline: true);
        var installer = new Installer(_store);
        var o = Full with { Streamline = true };

        await installer.InstallAsync(Game(), _target, o, null, default);
        await installer.InstallAsync(Game(), _target, o, null, default);

        Assert.Equal("F5-DLSSG", T(@"OptiScaler\streamline\nvngx_dlssg.dll"));
        Assert.Equal("F5-SL-INTERPOSER", T(@"OptiScaler\streamline\sl.interposer.dll"));
        Assert.Equal("F5-SL-DLSSG", T(@"OptiScaler\streamline\sl.dlss_g.dll"));
        // The game's own frame generation and Streamline dlls are still updated.
        Assert.Equal("NEW-nvngx_dlssg.dll", T("nvngx_dlssg.dll"));
        Assert.Equal("SL-SDK-sl.dlss_g.dll", T("sl.dlss_g.dll"));
        var m = InstallManifest.Load(_target)!;
        Assert.Contains(Rel(Path.Combine(_target, "OptiScaler")), m.Dirs);
        var game = Game();
        Assert.DoesNotContain(game.Dlss.Concat(game.Streamline), d => d.Path.Contains(@"\OptiScaler\streamline\", StringComparison.OrdinalIgnoreCase));

        await Installer.UninstallAsync(Game(), _target, default);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public async Task F5BundledStreamline_InAnOptiScalerFolderThatPredatesUs_IsRecordedFileByFile()
    {
        Write(Path.Combine(_target, @"OptiScaler\user-notes.txt"), "MINE");
        SeedF5("v0.1.34-f5", F5NewIni, bundledStreamline: true);

        await new Installer(_store).InstallAsync(Game(), _target, new InstallOptions { Opti = true, Proxy = "dxgi.dll", Overrides = TestProfiles.Recommended() }, null, default);

        var m = InstallManifest.Load(_target)!;
        foreach (var f in new[] { "nvngx_dlssg.dll", "sl.interposer.dll", "sl.dlss_g.dll" })
            Assert.True(m.Owns(Rel(Path.Combine(_target, "OptiScaler", "streamline", f))), f);
        Assert.False(m.Owns(Rel(Path.Combine(_target, @"OptiScaler\user-notes.txt"))));
    }

    [Fact]
    public async Task F5Keys_FollowTheInstalledVersion_AndUpdatingDropsTheOnesTheNewBuildRemoved()
    {
        var installer = new Installer(_store);
        var o = Full with { Overrides = [.. TestProfiles.Recommended(), new("HDR", "ForceHDR", "true"), new("HDR", "UseHDR10", "true"), new("HDR", "Enabled", "true")] };

        SeedF5("v0.1.32-f5", F5OldIni, bundledStreamline: false);
        await installer.InstallAsync(Game(), _target, o, null, default);
        var ini = IniFile.Load(Path.Combine(_target, "OptiScaler.ini"));
        Assert.Equal("true", ini.Get("HDR", "ForceHDR"));
        Assert.Equal("true", ini.Get("HDR", "UseHDR10"));
        Assert.Null(ini.Get("HDR", "Enabled"));
        Assert.Equal("false", ini.Get("DLSSG", "AdaMfgUnlock"));
        Assert.Equal("false", ini.Get("DLSSG", "AmpereMfgUnlock"));
        Assert.Null(ini.Get("MFGUnlock", "RTX40"));

        // 0.1.34 reads a ForceHDR=true left behind as HDR output on, so the one we wrote goes with the other removed keys, and the log says so.
        SeedF5("v0.1.34-f5", F5NewIni, bundledStreamline: true);
        var lines = new List<string>();
        void Capture(string line) { lock (lines) lines.Add(line); }
        Log.Line += Capture;
        try { await installer.InstallAsync(Game(), _target, o, null, default); }
        finally { Log.Line -= Capture; }
        Assert.Contains(lines, l => l.Contains("[HDR] ForceHDR=true") && l.Contains("HDR output is off"));
        ini = IniFile.Load(Path.Combine(_target, "OptiScaler.ini"));
        Assert.Null(ini.Get("HDR", "ForceHDR"));
        Assert.Null(ini.Get("HDR", "SkipColorSpace"));
        Assert.Equal("true", ini.Get("HDR", "Enabled"));
        Assert.Equal("true", ini.Get("HDR", "UseHDR10"));
        Assert.Null(ini.Get("DLSSG", "AdaMfgUnlock"));
        Assert.Null(ini.Get("DLSSG", "AmpereMfgUnlock"));
        foreach (var k in new[] { "XeFG", "RTX40", "RTX2030" }) Assert.Equal("false", ini.Get("MFGUnlock", k));
        Assert.DoesNotContain(InstallManifest.Load(_target)!.OptiIni.Keys, k => k.StartsWith("DLSSG/", StringComparison.OrdinalIgnoreCase) || k.Equals("HDR/ForceHDR", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task F5Keys_AValueTheUserSetInAKeyTheNewBuildRemoved_Stays()
    {
        var installer = new Installer(_store);
        SeedF5("v0.1.32-f5", F5OldIni, bundledStreamline: false);
        await installer.InstallAsync(Game(), _target, Full, null, default);
        var path = Path.Combine(_target, "OptiScaler.ini");
        var ini = IniFile.Load(path);
        ini.Set("DLSSG", "AmpereMfgUnlock", "maybe");
        ini.Save(path);

        SeedF5("v0.1.34-f5", F5NewIni, bundledStreamline: false);
        await installer.InstallAsync(Game(), _target, Full, null, default);
        ini = IniFile.Load(path);
        Assert.Equal("maybe", ini.Get("DLSSG", "AmpereMfgUnlock"));
        Assert.Null(ini.Get("DLSSG", "AdaMfgUnlock"));
    }

    private const string F5Ini039 = ReleaseIni + "[F5Low]\nVulkanTearing=auto\nVulkanPacer=auto\n[DLSSG]\nPreset=auto\n[Memory]\nProtectMemory=auto\n[XeSS]\nUnrealDepth=auto\n";

    private static readonly IniOverride[] F5Keys039 =
    [
        new("F5Low", "VulkanTearing", "false"), new("F5Low", "VulkanPacer", "false"), new("DLSSG", "Preset", "C"),
        new("Memory", "ProtectMemory", "all"), new("XeSS", "UnrealDepth", "false"),
    ];

    [Fact]
    public async Task F5Keys039_AreWrittenFromThatBuild_AndGoWhenAnOlderBuildIsInstalled()
    {
        var installer = new Installer(_store);
        var o = Full with { Overrides = [.. TestProfiles.Recommended(), .. F5Keys039] };

        SeedF5("v0.1.38-f5", ReleaseIni, bundledStreamline: false);
        await installer.InstallAsync(Game(), _target, o, null, default);
        var ini = IniFile.Load(Path.Combine(_target, "OptiScaler.ini"));
        foreach (var k in F5Keys039) Assert.Null(ini.Get(k.Section, k.Key));

        SeedF5("v0.1.39-f5", F5Ini039, bundledStreamline: false);
        await installer.InstallAsync(Game(), _target, o, null, default);
        ini = IniFile.Load(Path.Combine(_target, "OptiScaler.ini"));
        foreach (var k in F5Keys039) Assert.Equal(k.Value, ini.Get(k.Section, k.Key));
        Assert.Equal("v0.1.39-f5", InstallManifest.Load(_target)!.OptiTag);
        Assert.All(F5Keys039, k => Assert.Contains(k.Id, InstallManifest.Load(_target)!.OptiIni.Keys, StringComparer.OrdinalIgnoreCase));

        await installer.InstallAsync(Game(), _target, o with { OptiTag = "v0.1.38-f5" }, null, default);
        ini = IniFile.Load(Path.Combine(_target, "OptiScaler.ini"));
        foreach (var k in F5Keys039) Assert.Null(ini.Get(k.Section, k.Key));
        Assert.DoesNotContain(InstallManifest.Load(_target)!.OptiIni.Keys, k => F5Keys039.Any(f => f.Id.Equals(k, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public async Task F5Build039_MirrorsTheRenamedVulkanFfxDlls_AndUninstallRemovesThem()
    {
        var before = Snapshot();
        var installer = new Installer(_store);
        SeedF5Low("v0.1.39-f5");
        var pkg = Path.Combine(ComponentStore.TagDir(Component.OptiScaler, "v0.1.39-f5"), "pkg", "OptiScaler");
        foreach (var f in new[] { "amd_fidelityfx_upscaler_vk.dll", "amd_fidelityfx_loader_vk.dll", "amd_fidelityfx_framegeneration_vk.dll" })
            Write(Path.Combine(pkg, f), f);

        await installer.InstallAsync(Game(), _target, new InstallOptions { Opti = true, Proxy = "dxgi.dll" }, null, default);

        var m = InstallManifest.Load(_target)!;
        Assert.Equal("v0.1.39-f5", m.OptiTag);
        foreach (var f in new[] { "amd_fidelityfx_upscaler_vk.dll", "amd_fidelityfx_loader_vk.dll", "amd_fidelityfx_framegeneration_vk.dll" })
        {
            Assert.Equal(f, T(Path.Combine("OptiScaler", f)));
            Assert.Contains(m.Dirs, d => d.EndsWith("OptiScaler", StringComparison.OrdinalIgnoreCase));
        }
        Assert.Equal("F5LOW", T(@"OptiScaler\plugins\f5low.dll"));

        await Installer.UninstallAsync(Game(), _target, default);
        Assert.Equal(before, Snapshot());
    }

    [Theory]
    [InlineData("detect", true)]
    [InlineData("true", true)]
    [InlineData("on", true)]
    [InlineData("ON", true)]
    [InlineData("auto", false)]
    [InlineData("false", false)]
    [InlineData("off", false)]
    [InlineData("1", false)]
    public async Task F5MfgUnlock_DetectOrOnNextToTheAddon_IsAConflict(string value, bool conflict)
    {
        SeedF5("v0.1.34-f5", F5NewIni, bundledStreamline: false);
        var o = Full with { Overrides = [.. TestProfiles.Recommended(), new("MFGUnlock", "RTX40", value)] };

        var conflicts = Installer.Conflicts(_target, o, _store.Opti?.Tag);
        if (!conflict) { Assert.Empty(conflicts); return; }
        Assert.Contains("[MFGUnlock] RTX40", Assert.Single(conflicts));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new Installer(_store).InstallAsync(Game(), _target, o, null, default));
    }

    [Fact]
    public async Task F5MfgUnlock_KeysTheBuildLacks_AreNeitherWrittenNorAConflict()
    {
        SeedF5("v0.1.33-f5", ReleaseIni, bundledStreamline: true);
        var o = Full with { Overrides = [.. TestProfiles.Recommended(), new("MFGUnlock", "RTX40", "true"), new("DLSSG", "AdaMfgUnlock", "true")] };

        Assert.Empty(Installer.Conflicts(_target, o, _store.Opti?.Tag));
        await new Installer(_store).InstallAsync(Game(), _target, o, null, default);
        var ini = IniFile.Load(Path.Combine(_target, "OptiScaler.ini"));
        Assert.Null(ini.Get("MFGUnlock", "RTX40"));
        Assert.Null(ini.Get("DLSSG", "AdaMfgUnlock"));
    }

    [Fact]
    public void WritableStoreFolder_IsAConfirmableWarning_NotARefusal()
    {
        var store = @"C:\Program Files\WindowsApps\Studio.Game_1.0\Game";

        Assert.Contains("Microsoft Store", Assert.Single(Installer.Conflicts(store, Full with { Mfg = false })));
        Assert.Empty(Installer.Conflicts(store, new InstallOptions { Dlss = true }));
        Assert.Empty(Installer.Conflicts(_target, Full));
    }

    [Fact]
    public async Task StoreFolderThatIsWritable_InstallsOnlyAfterConfirmation_AndTheWarningStays()
    {
        var game = Path.Combine(_tmp, "WindowsApps", "Studio.Game_1.0", "Game");
        Write(Path.Combine(game, "Game.exe"), "BOOT");
        var info = GameScanner.Inspect(new GameEntry("Store game", game, "Manual"));
        var o = Full with { Mfg = false, Dlss = false, AddMissingDlss = false };
        var installer = new Installer(_store);

        await Assert.ThrowsAsync<InvalidOperationException>(() => installer.InstallAsync(info, game, o, null, default));
        Assert.False(File.Exists(Path.Combine(game, "dxgi.dll")));

        var key = Installer.ConflictKey(Installer.Conflicts(game, o));
        await installer.InstallAsync(info, game, o with { ConfirmedConflict = key }, null, default);
        Assert.Equal("OPTI-1", File.ReadAllText(Path.Combine(game, "dxgi.dll")));
        Assert.Equal(key, InstallManifest.Read(game)!.ConfirmedConflict);
        Assert.NotEmpty(Installer.Conflicts(game, o));
    }

    [Fact]
    public async Task ReShadeOnly_ToOptiScalerWithoutReShade_ClearsTheReShadeRecord()
    {
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, new InstallOptions { Mode = InstallMode.ReShadeOnly, ReShade = true, Proxy = "dxgi.dll" }, null, default);
        Assert.True(InstallManifest.Read(_target)!.ReShade);

        await installer.InstallAsync(Game(), _target, new InstallOptions { Opti = true, Proxy = "dxgi.dll", Overrides = TestProfiles.Recommended() }, null, default);
        var m = InstallManifest.Read(_target)!;
        Assert.Equal(InstallMode.OptiScaler, m.Mode);
        Assert.Equal("OPTI-1", T("dxgi.dll"));
        Assert.False(m.ReShade);
        Assert.Null(m.ReShadeSha);
    }

    [Fact]
    public async Task ReShadeOnlyMode_WithReShadeOff_InstallsNoInjector()
    {
        await new Installer(_store).InstallAsync(Game(), _target, new InstallOptions { Mode = InstallMode.ReShadeOnly, Proxy = "dxgi.dll" }, null, default);

        Assert.Equal("OTHER-MOD", T("dxgi.dll")); // the game's own dxgi.dll is back
        Assert.False(InstallManifest.Read(_target)?.ReShade ?? false);
    }

    [Fact]
    public async Task UntickingReShade_TakesTheReShadeProxyOut_ButTheDlssOnlyButtonKeepsIt()
    {
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, new InstallOptions { Mode = InstallMode.ReShadeOnly, ReShade = true, Proxy = "dxgi.dll" }, null, default);
        Assert.Equal("RESHADE", T("dxgi.dll"));

        // The DLSS only button: OptiScaler mode, nothing on.
        await installer.InstallAsync(Game(), _target, new InstallOptions { Mode = InstallMode.OptiScaler, Proxy = "dxgi.dll" }, null, default);
        Assert.Equal("RESHADE", T("dxgi.dll"));
        Assert.True(InstallManifest.Read(_target)!.ReShade);

        await installer.InstallAsync(Game(), _target, new InstallOptions { Mode = InstallMode.ReShadeOnly, Proxy = "dxgi.dll" }, null, default);
        var m = InstallManifest.Read(_target);
        Assert.Equal("OTHER-MOD", T("dxgi.dll")); // the game's own dxgi.dll is back
        Assert.False(m?.ReShade ?? false);
        Assert.Null(m?.Proxy);
    }

    [Fact]
    public async Task UntickingOptiScalerAndReShade_TakesOptiScalerOut()
    {
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, new InstallOptions { Opti = true, Proxy = "dxgi.dll", Overrides = TestProfiles.Recommended() }, null, default);
        Assert.Equal("OPTI-1", T("dxgi.dll"));

        await installer.InstallAsync(Game(), _target, new InstallOptions { Mode = InstallMode.ReShadeOnly, Proxy = "dxgi.dll" }, null, default);

        Assert.Equal("OTHER-MOD", T("dxgi.dll")); // the game's own dxgi.dll is back
        Assert.False(InstallManifest.Read(_target)?.Opti ?? false);
    }

    [Fact]
    public async Task ReShadeOnlyMode_WithReShadeOff_RefusesTheAddonsThatNeedIt() =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => new Installer(_store).InstallAsync(Game(), _target,
            new InstallOptions { Mode = InstallMode.ReShadeOnly, Mfg = true, Proxy = "dxgi.dll" }, null, default));

    [Fact]
    public async Task OptiScalerMode_MfgUnlockWithoutReShade_InstallsTheReShadeThatLoadsIt()
    {
        // MFG Unlock is a ReShade add-on: next to OptiScaler nothing loads it unless OptiScaler loads ReShade64.dll.
        await new Installer(_store).InstallAsync(Game(), _target, Full with { ReShade = false }, null, default);

        var m = InstallManifest.Read(_target)!;
        Assert.Equal("MFG-1", T(ComponentStore.MfgFile));
        Assert.Equal("RESHADE", T(ComponentStore.ReShadeFile));
        Assert.Equal("true", IniFile.Load(Path.Combine(_target, "OptiScaler.ini")).Get("Plugins", "LoadReshade"));
        Assert.True(m.Mfg);
        Assert.True(m.ReShade);
        Assert.Equal(InstallMode.OptiScaler, m.Mode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OptiScalerMode_ReShadeUnticked_RemovesItAndKeepsItOff(bool gameHadReShade)
    {
        if (gameHadReShade) Write(Path.Combine(_target, ComponentStore.ReShadeFile), "USERS-RESHADE");
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, Full, null, default);
        Assert.Equal("RESHADE", T(ComponentStore.ReShadeFile));
        Assert.Equal("true", IniFile.Load(Path.Combine(_target, "OptiScaler.ini")).Get("Plugins", "LoadReshade"));

        await installer.InstallAsync(Game(), _target, Full with { ReShade = false, Mfg = false }, null, default);
        var m = InstallManifest.Read(_target)!;
        Assert.False(m.ReShade);
        Assert.Null(m.ReShadeSha);
        Assert.False(m.Owns(Rel(Path.Combine(_target, ComponentStore.ReShadeFile))));
        // The game's own ReShade comes back and stays loaded; without one, LoadReshade returns to the release value.
        if (gameHadReShade) Assert.Equal("USERS-RESHADE", T(ComponentStore.ReShadeFile));
        else Assert.False(File.Exists(Path.Combine(_target, ComponentStore.ReShadeFile)));
        Assert.Equal(gameHadReShade ? "true" : "auto", IniFile.Load(Path.Combine(_target, "OptiScaler.ini")).Get("Plugins", "LoadReshade"));

        // "Update all" reproduces the record and doesn't bring ReShade back.
        await installer.InstallAsync(Game(), _target, Full with { ReShade = m.ReShade, Mfg = m.Mfg }, null, default);
        Assert.False(InstallManifest.Read(_target)!.ReShade);
        if (!gameHadReShade) Assert.False(File.Exists(Path.Combine(_target, ComponentStore.ReShadeFile)));
    }

    [Fact]
    public async Task DlssSwap_CopyFails_GameKeepsItsDll_AndRetryWorks()
    {
        var dll = Engine("nvngx_dlss.dll");
        // A folder where the staged copy goes makes the copy fail, as a full disk would.
        Directory.CreateDirectory(dll + ".dlssu-tmp");
        var installer = new Installer(_store);

        await Assert.ThrowsAnyAsync<Exception>(() => installer.InstallAsync(Game(), _target, new InstallOptions { Dlss = true }, null, default));
        Assert.Equal("OLD-SR", File.ReadAllText(dll));
        Assert.Null(InstallManifest.Read(_target)?.BackupOf(Rel(dll)));

        Directory.Delete(dll + ".dlssu-tmp");
        await installer.InstallAsync(Game(), _target, new InstallOptions { Dlss = true }, null, default);
        Assert.Equal("NEW-nvngx_dlss.dll", File.ReadAllText(dll));
        await Installer.UninstallAsync(Game(), _target, default);
        Assert.Equal("OLD-SR", File.ReadAllText(dll));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Swap_FileInUse_LeavesOriginalAndRecordAsTheyWere(bool proxy)
    {
        var path = proxy ? Path.Combine(_target, "dxgi.dll") : Engine("nvngx_dlss.dll");
        var original = File.ReadAllText(path);
        var o = proxy ? new InstallOptions { Opti = true, Proxy = "dxgi.dll", Overrides = TestProfiles.Recommended() } : new InstallOptions { Dlss = true };
        var installer = new Installer(_store);

        // Readable but not replaceable, like a file an antivirus scanner holds open.
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            await Assert.ThrowsAnyAsync<Exception>(() => installer.InstallAsync(Game(), _target, o, null, default));
        Assert.Equal(original, File.ReadAllText(path));
        Assert.False(File.Exists(path + ".dlssu-tmp"));
        var m = InstallManifest.Read(_target);
        Assert.False(m?.Owns(Rel(path)) ?? false);
        Assert.Null(m?.BackupOf(Rel(path)));

        await installer.InstallAsync(Game(), _target, o, null, default);
        Assert.NotEqual(original, File.ReadAllText(path));
        await Installer.UninstallAsync(Game(), _target, default);
        Assert.Equal(original, File.ReadAllText(path));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TwoInstallFolders_DlssOriginalsSurviveEitherUninstallOrder(bool firstInstallGoesFirst)
    {
        var other = Path.Combine(_root, "Other");
        Write(Path.Combine(other, "Other.exe"), "EXE2");
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, new InstallOptions { Dlss = true }, null, default);
        SeedDlss("v310.10.0", "NEWER");

        // The second install folder leaves the files the first one swapped to that install.
        await installer.InstallAsync(Game(), other, new InstallOptions { Dlss = true }, null, default);
        Assert.Equal("NEW-nvngx_dlss.dll", File.ReadAllText(Engine("nvngx_dlss.dll")));
        Assert.Null(InstallManifest.Read(other)?.BackupOf(Rel(Engine("nvngx_dlss.dll"))));
        await installer.InstallAsync(Game(), _target, new InstallOptions { Dlss = true }, null, default);
        Assert.Equal("NEWER-nvngx_dlss.dll", File.ReadAllText(Engine("nvngx_dlss.dll")));

        foreach (var dir in firstInstallGoesFirst ? new[] { _target, other } : [other, _target])
            if (InstallManifest.Read(dir) is not null) await Installer.UninstallAsync(Game(), dir, default);
        Assert.Equal("OLD-SR", File.ReadAllText(Engine("nvngx_dlss.dll")));
        Assert.Equal("OLD-FG", T("nvngx_dlssg.dll"));
    }

    [Fact]
    public async Task ReadOnlyFiles_AreReplacedAndRestored()
    {
        var ini = Path.Combine(_target, "ReShade.ini");
        Write(ini, "[GENERAL]\nX=1\n");
        var dll = Engine("nvngx_dlss.dll");
        File.SetAttributes(ini, FileAttributes.ReadOnly);
        File.SetAttributes(dll, FileAttributes.ReadOnly);
        var before = Snapshot();
        var installer = new Installer(_store);

        await installer.InstallAsync(Game(), _target, ReShadeOnly() with { Mfg = false, Dlss = true }, null, default);
        Assert.Equal("4", IniFile.Load(ini).Get("OVERLAY", "TutorialProgress"));
        Assert.Equal("NEW-nvngx_dlss.dll", File.ReadAllText(dll));
        Assert.True(new FileInfo(ini).IsReadOnly);
        Assert.False(File.Exists(ini + ".dlssu-tmp"));
        // A file we placed and the user locked afterwards still goes on uninstall.
        File.SetAttributes(Path.Combine(_target, "dxgi.dll"), FileAttributes.ReadOnly);

        await Installer.UninstallAsync(Game(), _target, default);
        Assert.Equal(before, Snapshot());
        Assert.True(new FileInfo(dll).IsReadOnly);
    }

    [Fact]
    public async Task FreshConfig_KeepsOneCopyOfTheConfigItRebuilds()
    {
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, Full, null, default);
        var ini = Path.Combine(_target, "OptiScaler.ini");
        var previous = Path.Combine(InstallManifest.DirFor(_target), "previous", "OptiScaler.ini");
        File.AppendAllText(ini, "[Mine]\nEdit=1\n");

        await installer.InstallAsync(Game(), _target, Full with { CarryOverIni = false }, null, default);
        Assert.Null(IniFile.Load(ini).Get("Mine", "Edit"));
        Assert.Equal("1", IniFile.Load(previous).Get("Mine", "Edit"));

        File.AppendAllText(ini, "[Mine]\nEdit=2\n");
        await installer.InstallAsync(Game(), _target, Full with { CarryOverIni = false }, null, default);
        Assert.Equal("2", IniFile.Load(previous).Get("Mine", "Edit"));
        Assert.Single(Directory.EnumerateFiles(Path.GetDirectoryName(previous)!));

        await Installer.UninstallAsync(Game(), _target, default);
        Assert.Equal("[Hotfix]\nManualInputPolling=true\n", T("OptiScaler.ini"));
        Assert.False(Directory.Exists(InstallManifest.DirFor(_target)));
    }

    [Fact]
    public async Task Uninstall_ReadOnlyLeftoverInRecordFolder_StillCompletes()
    {
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, Full, null, default);
        var stray = Path.Combine(InstallManifest.BackupDirFor(_target), "stray.dll");
        Write(stray, "LEFTOVER");
        File.SetAttributes(stray, FileAttributes.ReadOnly);

        await Installer.UninstallAsync(Game(), _target, default);
        Assert.False(Directory.Exists(InstallManifest.DirFor(_target)));
        Assert.Equal("OTHER-MOD", T("dxgi.dll"));
    }

    [Fact]
    public async Task Backups_CarryTheSuffix_AndNoDllLivesInTheBackupFolder()
    {
        var installer = new Installer(_store);
        var before = Snapshot();
        await installer.InstallAsync(Game(), _target, Full, null, default);
        SeedDlss("v310.10.0", "NEWER");
        await installer.InstallAsync(Game(), _target, new InstallOptions { Dlss = true }, null, default);

        var backups = InstallManifest.Read(_target)!.Backups;
        Assert.NotEmpty(backups);
        Assert.All(backups, b => Assert.EndsWith(Installer.BackupSuffix, b.Backup));
        var files = Directory.EnumerateFiles(InstallManifest.BackupDirFor(_target), "*", SearchOption.AllDirectories).ToList();
        Assert.NotEmpty(files);
        Assert.All(files, f => Assert.EndsWith(Installer.BackupSuffix, f));
        Assert.DoesNotContain(files, f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));

        await Installer.UninstallAsync(Game(), _target, default);
        Assert.Equal(before.OrderBy(k => k.Key), Snapshot().OrderBy(k => k.Key));
    }

    [Fact]
    public async Task BackupNameTaken_GetsANumberBeforeTheSuffix()
    {
        var taken = Path.Combine(InstallManifest.BackupDirFor(_target), @"Game\Binaries\Win64\dxgi.dll" + Installer.BackupSuffix);
        Write(taken, "STRAY");
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, Full, null, default);

        var entry = InstallManifest.Read(_target)!.BackupOf(Rel(Path.Combine(_target, "dxgi.dll")))!;
        Assert.EndsWith(".1" + Installer.BackupSuffix, entry.Backup);
        Assert.Equal("OTHER-MOD", File.ReadAllText(Path.Combine(InstallManifest.BackupDirFor(_target), entry.Backup)));
        Assert.Equal("STRAY", File.ReadAllText(taken));

        await Installer.UninstallAsync(Game(), _target, default);
        Assert.Equal("OTHER-MOD", T("dxgi.dll"));
    }

    /// <summary>Puts an installed record back the way versions before the suffix wrote it.</summary>
    private void MakeBackupsLegacy()
    {
        var m = InstallManifest.Read(_target)!;
        var dir = InstallManifest.BackupDirFor(_target);
        foreach (var b in m.Backups)
        {
            var legacy = b.Backup[..^Installer.BackupSuffix.Length];
            File.Move(Path.Combine(dir, b.Backup), Path.Combine(dir, legacy));
            foreach (var c in m.Components)
                foreach (var k in c.Backups.Where(kv => kv.Value == b.Backup).Select(kv => kv.Key).ToList()) c.Backups[k] = legacy;
            b.Backup = legacy;
        }
        m.Save(_target);
    }

    [Fact]
    public async Task RecordFromBeforeTheSuffix_IsMigratedOnTheNextInstall_AndStillUninstalls()
    {
        var installer = new Installer(_store);
        var before = Snapshot();
        await installer.InstallAsync(Game(), _target, Full, null, default);
        MakeBackupsLegacy();
        var dir = InstallManifest.BackupDirFor(_target);
        Assert.Contains(Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories), f => f.EndsWith(".dll"));

        SeedDlss("v310.10.0", "NEWER");
        await installer.InstallAsync(Game(), _target, new InstallOptions { Dlss = true }, null, default);

        var m = InstallManifest.Read(_target)!;
        Assert.All(m.Backups, b => Assert.EndsWith(Installer.BackupSuffix, b.Backup));
        Assert.All(m.Components.SelectMany(c => c.Backups.Values), v => Assert.EndsWith(Installer.BackupSuffix, v));
        Assert.All(Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories), f => Assert.EndsWith(Installer.BackupSuffix, f));

        await Installer.UninstallAsync(Game(), _target, default);
        Assert.Equal(before.OrderBy(k => k.Key), Snapshot().OrderBy(k => k.Key));
    }

    [Fact]
    public async Task RecordFromBeforeTheSuffix_MissingBackupFile_DoesNotStopTheMigration()
    {
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, Full, null, default);
        MakeBackupsLegacy();
        var dir = InstallManifest.BackupDirFor(_target);
        File.Delete(Path.Combine(dir, InstallManifest.Read(_target)!.Backups[0].Backup));

        await installer.InstallAsync(Game(), _target, Full, null, default);

        Assert.All(InstallManifest.Read(_target)!.Backups, b => Assert.EndsWith(Installer.BackupSuffix, b.Backup));
        Assert.All(Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories), f => Assert.EndsWith(Installer.BackupSuffix, f));
    }

    [Fact]
    public async Task RecordFromBeforeTheSuffix_UninstallsWithoutAnInstallFirst()
    {
        var installer = new Installer(_store);
        var before = Snapshot();
        await installer.InstallAsync(Game(), _target, Full, null, default);
        MakeBackupsLegacy();

        await Installer.UninstallAsync(Game(), _target, default);
        Assert.Equal(before.OrderBy(k => k.Key), Snapshot().OrderBy(k => k.Key));
    }

    [Fact]
    public async Task OtherInstallRecordUnreadable_DlssSwapSkipped()
    {
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, new InstallOptions { Dlss = true }, null, default);
        File.WriteAllText(InstallManifest.PathFor(_target), "{ not json");
        SeedDlss("v310.10.0", "NEWER");
        var other = Path.Combine(_root, "Other");
        Write(Path.Combine(other, "Other.exe"), "EXE2");

        await installer.InstallAsync(Game(), other, new InstallOptions { Dlss = true }, null, default);
        Assert.Equal("NEW-nvngx_dlss.dll", File.ReadAllText(Engine("nvngx_dlss.dll")));
        Assert.Equal("NEW-nvngx_dlssg.dll", T("nvngx_dlssg.dll"));
        Assert.Null(InstallManifest.Read(other)?.BackupOf(Rel(Engine("nvngx_dlss.dll"))));
    }

    [Fact]
    public async Task RecordIsOnDiskBeforeTheRunEnds()
    {
        // What a run killed just before its final save would leave: the record must already know every swap.
        InstallManifest? onDisk = null;
        var done = $"done ({_target})";
        void Capture(string line) { if (line.EndsWith(done, StringComparison.Ordinal)) onDisk = InstallManifest.Read(_target); }
        Log.Line += Capture;
        try { await new Installer(_store).InstallAsync(Game(), _target, Full, null, default); }
        finally { Log.Line -= Capture; }

        Assert.NotNull(onDisk);
        var proxy = Rel(Path.Combine(_target, "dxgi.dll"));
        Assert.True(onDisk.Owns(proxy));
        Assert.NotNull(onDisk.BackupOf(proxy));
        Assert.True(onDisk.Owns(Rel(Path.Combine(_target, "OptiScaler.ini"))));
        Assert.NotNull(onDisk.BackupOf(Rel(Path.Combine(_target, "OptiScaler.ini"))));
        var sr = onDisk.BackupOf(Rel(Engine("nvngx_dlss.dll")));
        Assert.NotNull(sr);
        Assert.Equal(HashCache.Get(Engine("nvngx_dlss.dll")), sr.InstalledSha);
    }

    [Fact]
    public async Task FailedBackupOfAGamePatch_RestoreDlssStillKeepsThePatch()
    {
        var installer = new Installer(_store);
        await installer.InstallAsync(Game(), _target, new InstallOptions { Dlss = true }, null, default);
        var dll = Engine("nvngx_dlss.dll");
        File.WriteAllText(dll, "GAME-PATCH");
        var backup = Path.Combine(InstallManifest.BackupDirFor(_target), InstallManifest.Read(_target)!.BackupOf(Rel(dll))!.Backup);

        // The game patch can't be saved over the old original: the update fails and the record must still tell the two apart.
        using (new FileStream(backup, FileMode.Open, FileAccess.Read, FileShare.None))
            await Assert.ThrowsAnyAsync<Exception>(() => installer.InstallAsync(Game(), _target, new InstallOptions { Dlss = true }, null, default));
        Assert.Equal("GAME-PATCH", File.ReadAllText(dll));

        await Installer.RestoreDlssAsync(Game(), _target, default);
        Assert.Equal("GAME-PATCH", File.ReadAllText(dll));
    }

    [Fact]
    public void DeleteDirectory_OnAJunction_RemovesOnlyTheLink()
    {
        var outside = Path.Combine(_tmp, "outside");
        Write(Path.Combine(outside, "keep.txt"), "KEEP");
        File.SetAttributes(Path.Combine(outside, "keep.txt"), FileAttributes.ReadOnly);
        var link = Path.Combine(_tmp, "link");
        Junction(link, outside);

        FileUtil.DeleteDirectory(link);
        Assert.False(Directory.Exists(link));
        Assert.Equal("KEEP", File.ReadAllText(Path.Combine(outside, "keep.txt")));
        Assert.True(new FileInfo(Path.Combine(outside, "keep.txt")).IsReadOnly);
    }

    // ---------- mainline OptiScaler (next to F5) ----------

    private const string MainTag = "v0.9.5-main";
    private const string MainIni = "[Menu]\nShortcutKey=auto\n[Plugins]\nLoadReshade=auto\n[Hotfix]\nManualInputPolling=auto\n";

    /// <summary>A mainline package as optiscaler/OptiScaler 0.9.5 ships it: loose files, D3D12_Optiscaler, Licenses and the setup scripts.</summary>
    private void SeedMainline(string tag = MainTag, string content = "OPTI-MAIN", bool extraLoose = false)
    {
        var pkg = Path.Combine(ComponentStore.TagDir(Component.OptiScaler, tag), "pkg");
        Write(Path.Combine(pkg, "OptiScaler.dll"), content);
        Write(Path.Combine(pkg, "OptiScaler.ini"), MainIni);
        Write(Path.Combine(pkg, "fakenvapi.dll"), "FAKENVAPI");
        Write(Path.Combine(pkg, "fakenvapi.ini"), "FAKEINI");
        Write(Path.Combine(pkg, "libxess.dll"), "MAIN-XESS");
        Write(Path.Combine(pkg, "amd_fidelityfx_upscaler_dx12.dll"), "FFX");
        if (extraLoose) Write(Path.Combine(pkg, "newlib.dll"), "NEWLIB");
        Write(Path.Combine(pkg, @"D3D12_Optiscaler\D3D12Core.dll"), "D3D12CORE");
        Write(Path.Combine(pkg, @"Licenses\FidelityFX_v1_LICENSE.md"), "lic");
        Write(Path.Combine(pkg, "setup_windows.bat"), "bat");
        Write(Path.Combine(pkg, "setup_linux.sh"), "sh");
        Write(Path.Combine(pkg, "!! README_EXTRACT ALL FILES TO GAME FOLDER !!.txt"), "readme");
        var r = new ReleaseInfo { Tag = tag };
        ComponentStore.MarkComplete(Component.OptiScaler, r);
        _store.OptiMain = r;
    }

    [Fact]
    public async Task Mainline_InstallsLooseFilesNextToTheExe_WithoutNeuralRenderingKeys_AndUninstallLeavesTheGameAsItWas()
    {
        Write(Path.Combine(_target, "libxess.dll"), "GAME-XESS");
        SeedMainline();
        var before = Snapshot();
        var installer = new Installer(_store);

        await installer.InstallAsync(Game(), _target, Full with { OptiTag = MainTag, Mfg = false, Dlss = false, AddMissingDlss = false }, null, default);

        Assert.Equal("OPTI-MAIN", T("dxgi.dll"));
        Assert.Equal("FAKENVAPI", T("fakenvapi.dll"));
        Assert.Equal("MAIN-XESS", T("libxess.dll"));
        Assert.Equal("D3D12CORE", T(@"D3D12_Optiscaler\D3D12Core.dll"));
        Assert.Equal("lic", T(@"Licenses\FidelityFX_v1_LICENSE.md"));
        Assert.False(File.Exists(Path.Combine(_target, "setup_windows.bat")));
        Assert.False(File.Exists(Path.Combine(_target, "setup_linux.sh")));
        Assert.False(File.Exists(Path.Combine(_target, "!! README_EXTRACT ALL FILES TO GAME FOLDER !!.txt")));
        Assert.False(Directory.Exists(Path.Combine(_target, "OptiScaler")));
        Assert.False(File.Exists(Path.Combine(_target, "nvngx.dll_dlssnr.dll")));

        var ini = IniFile.Load(Path.Combine(_target, "OptiScaler.ini"));
        Assert.Equal("true", ini.Get("Plugins", "LoadReshade"));
        Assert.Null(ini.Get("DlssNr", "Enabled"));
        var m = InstallManifest.Load(_target)!;
        Assert.Equal(MainTag, m.OptiTag);
        Assert.Contains(m.OptiLoose, f => f.EndsWith("fakenvapi.dll", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(m.OptiLoose, f => f.EndsWith("OptiScaler.ini", StringComparison.OrdinalIgnoreCase) || f.EndsWith("setup_windows.bat", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(m.OptiIni.Keys, k => k.StartsWith("DlssNr/", StringComparison.OrdinalIgnoreCase));

        await Installer.UninstallAsync(Game(), _target, default);
        Assert.Equal(before.OrderBy(k => k.Key), Snapshot().OrderBy(k => k.Key));
        Assert.Equal("GAME-XESS", T("libxess.dll"));
    }

    [Fact]
    public async Task SwitchingBetweenF5AndMainline_TakesTheOtherBuildsFilesOut_BothWays()
    {
        SeedF5("v0.1.39-f5", F5Ini039, bundledStreamline: false);
        SeedMainline();
        var before = Snapshot();
        var installer = new Installer(_store);
        var o = new InstallOptions { Opti = true, Proxy = "dxgi.dll", DlssNr = true, Overrides = TestProfiles.Recommended() };

        await installer.InstallAsync(Game(), _target, o with { OptiTag = "v0.1.39-f5" }, null, default);
        Assert.True(Directory.Exists(Path.Combine(_target, "OptiScaler")));
        Assert.Equal("FORWARDER", T("nvngx.dll_dlssnr.dll"));
        Assert.Equal("true", IniFile.Load(Path.Combine(_target, "OptiScaler.ini")).Get("DlssNr", "Enabled"));

        await installer.InstallAsync(Game(), _target, o with { OptiTag = MainTag }, null, default);
        Assert.False(Directory.Exists(Path.Combine(_target, "OptiScaler")));
        Assert.False(File.Exists(Path.Combine(_target, "nvngx.dll_dlssnr.dll")));
        Assert.Equal("OPTI-MAIN", T("dxgi.dll"));
        Assert.Equal("FAKENVAPI", T("fakenvapi.dll"));
        var mainIni = IniFile.Load(Path.Combine(_target, "OptiScaler.ini"));
        Assert.Null(mainIni.Get("DlssNr", "Enabled"));
        Assert.Equal(MainTag, InstallManifest.Load(_target)!.OptiTag);

        await installer.InstallAsync(Game(), _target, o with { OptiTag = "v0.1.39-f5" }, null, default);
        Assert.True(Directory.Exists(Path.Combine(_target, "OptiScaler")));
        Assert.Equal("FORWARDER", T("nvngx.dll_dlssnr.dll"));
        foreach (var gone in new[] { "fakenvapi.dll", "fakenvapi.ini", "libxess.dll", "amd_fidelityfx_upscaler_dx12.dll", @"D3D12_Optiscaler\D3D12Core.dll" })
            Assert.False(File.Exists(Path.Combine(_target, gone)), gone + " is still there after switching back to F5");
        Assert.Empty(InstallManifest.Load(_target)!.OptiLoose);

        await Installer.UninstallAsync(Game(), _target, default);
        Assert.Equal(before.OrderBy(k => k.Key), Snapshot().OrderBy(k => k.Key));
    }

    [Fact]
    public async Task UpdatingMainline_RemovesALooseFileTheNewBuildNoLongerHas_AndAddsNewOnes()
    {
        SeedMainline(MainTag);
        var installer = new Installer(_store);
        var o = new InstallOptions { Opti = true, Proxy = "dxgi.dll", OptiTag = MainTag };
        await installer.InstallAsync(Game(), _target, o, null, default);
        Assert.Equal("MAIN-XESS", T("libxess.dll"));

        var pkg = Path.Combine(ComponentStore.TagDir(Component.OptiScaler, "v0.9.6-main"), "pkg");
        Write(Path.Combine(pkg, "OptiScaler.dll"), "OPTI-MAIN-2");
        Write(Path.Combine(pkg, "OptiScaler.ini"), MainIni);
        Write(Path.Combine(pkg, "newlib.dll"), "NEWLIB");
        Write(Path.Combine(pkg, "fakenvapi.dll"), "FAKENVAPI-2");
        ComponentStore.MarkComplete(Component.OptiScaler, new ReleaseInfo { Tag = "v0.9.6-main" });
        _store.OptiMain = new ReleaseInfo { Tag = "v0.9.6-main" };

        await installer.InstallAsync(Game(), _target, o with { OptiTag = "v0.9.6-main" }, null, default);

        Assert.Equal("OPTI-MAIN-2", T("dxgi.dll"));
        Assert.Equal("NEWLIB", T("newlib.dll"));
        Assert.Equal("FAKENVAPI-2", T("fakenvapi.dll"));
        Assert.False(File.Exists(Path.Combine(_target, "libxess.dll")));
        Assert.False(File.Exists(Path.Combine(_target, "fakenvapi.ini")));
    }

    [Fact]
    public void Mainline_NextToAnNrAddon_IsWarnedAboutLikeF5_BecauseOptiScalerTakesOverTheNgxCalls()
    {
        var withAddon = new InstallOptions { Opti = true, ReShade = true, DlssNr = true, Uplift = true, OptiTag = MainTag };
        Assert.Contains(NrAddon.OptiScaler, Installer.RoutesOf(withAddon, _target));
        Assert.NotEmpty(Installer.Conflicts(_target, withAddon));
    }
}
