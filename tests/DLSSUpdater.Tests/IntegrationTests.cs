using DLSSUpdater.Core;
using DLSSUpdater.Scan;
using DLSSUpdater.ViewModels;

namespace DLSSUpdater.Tests;

/// <summary>
/// Downloads the real releases and installs them into a throwaway game folder.
/// Runs only with DLSSU_INTEGRATION=1; DLSSU_COMPONENTS may point at a folder with nvngx_dlssnr.dll (ReShade comes from reshade.me).
/// </summary>
public class IntegrationTests
{
    [Fact]
    public async Task RealReleases_InstallAndUninstall()
    {
        if (Environment.GetEnvironmentVariable("DLSSU_INTEGRATION") != "1") return;

        var tmp = Path.Combine(Path.GetTempPath(), "dlssu-it");
        var game = Path.Combine(tmp, "Game");
        if (Directory.Exists(game)) Directory.Delete(game, true);
        AppPaths.Root = Path.Combine(tmp, "appdata");
        AppPaths.Ensure();

        var store = new ComponentStore(new GitHubClient(), () => true);
        await store.RefreshAsync(default);
        Assert.NotNull(store.Opti);
        Assert.NotNull(store.Dlss);
        Assert.NotNull(store.Mfg);
        Assert.NotNull(store.ReShade);

        var components = Environment.GetEnvironmentVariable("DLSSU_COMPONENTS");
        var haveLocal = components is not null && File.Exists(Path.Combine(components, ComponentStore.DlssNrFile));
        if (haveLocal)
        {
            store.Import(Path.Combine(components!, ComponentStore.DlssNrFile), ComponentStore.DlssNrFile);
        }

        var target = Path.Combine(game, @"G\Binaries\Win64");
        Directory.CreateDirectory(target);
        File.Copy(Environment.ProcessPath!, Path.Combine(target, "G-Win64-Shipping.exe"));
        // MFG Unlock is only installed in a game that ships DLSS-G through Streamline (MfgCompat.Plan), so the game needs a stand-in.
        File.Copy(Environment.ProcessPath!, Path.Combine(target, "sl.dlss_g.dll"));
        var info = GameScanner.Inspect(new GameEntry("G", game, "Manual"));

        var o = new InstallOptions
        {
            Opti = true,
            Mfg = true,
            Dlss = true,
            AddMissingDlss = true,
            ReShade = true,
            DlssNr = haveLocal,
            Proxy = "dxgi.dll",
            Overrides = TestProfiles.Recommended(),
        };
        var installer = new Installer(store);
        await installer.InstallAsync(info, target, o, null, default);

        Assert.True(Installer.IsOptiScaler(Path.Combine(target, "dxgi.dll")));
        // F5 0.1.42's zip adds OptiScaler\nr_kernels (the Kernels page); the package folder is mirrored whole, so it comes along.
        if (FileUtil.ParseTag(OptiSources.RawTag(store.Opti!.Tag)) >= FileUtil.ParseTag("v0.1.42"))
            Assert.True(Directory.Exists(Path.Combine(target, "OptiScaler", "nr_kernels")), "OptiScaler\\nr_kernels missing after the install");
        // Every key the app writes exists in the newest build's real ini, and the build is not newer than the tested one.
        var managed = SettingsOptions.Nr([]).Concat(SettingsOptions.Picture([])).Concat(SettingsOptions.Overlay([])).Concat(SettingsOptions.Present([]))
            .Concat(SettingsOptions.Tonemap([])).Concat(SettingsOptions.HdrOutput([])).Select(o => (o.Section, o.Key));
        var compat = await OptiCompat.CheckAsync(new GitHubClient(), store.Opti.Tag, managed, default);
        Assert.Empty(compat.MissingKeys);
        Assert.False(compat.NewerThanTested, compat.Summary);
        var sr = FileUtil.ReadVersion(Path.Combine(target, "nvngx_dlss.dll"));
        Assert.Equal(store.Dlss!.Version!.Major, sr!.Major);
        var ini = IniFile.Load(Path.Combine(target, "OptiScaler.ini"));
        Assert.Equal("true", ini.Get("Plugins", "LoadReshade"));
        Assert.Equal("0x2e", ini.Get("Menu", "ShortcutKey"));
        Assert.Equal("true", ini.Get("DlssNr", "Enabled"));
        Assert.True(File.Exists(Path.Combine(target, ComponentStore.MfgFile)));
        var reshade = Path.Combine(target, ComponentStore.ReShadeFile);
        Assert.Equal(FileUtil.ParseTag(store.ReShade!.Tag)!.Minor, FileUtil.ReadVersion(reshade)!.Minor);

        // Pin an older SDK: SR must be moved down to exactly that version (310.2.1 has no FG, which is skipped).
        var pinned = store.DlssReleases.First(r => r.Tag.Contains("310.2")).Tag;
        await installer.InstallAsync(GameScanner.Inspect(new GameEntry("G", game, "Manual")), target,
            new InstallOptions { Dlss = true, DlssTag = pinned }, null, default);
        var down = FileUtil.ReadVersion(Path.Combine(target, "nvngx_dlss.dll"))!;
        Assert.Equal(FileUtil.ParseTag(pinned)!.Minor, down.Minor);
        Assert.Equal(FileUtil.ParseTag(pinned)!.Build, down.Build);

        // Streamline: a fake old sl.interposer.dll gets the real signed 2.14.x file.
        File.Copy(Path.Combine(target, "nvngx_dlss.dll"), Path.Combine(target, "sl.interposer.dll"));
        await installer.InstallAsync(GameScanner.Inspect(new GameEntry("G", game, "Manual")), target,
            new InstallOptions { Streamline = true }, null, default);
        var sl = FileUtil.ReadVersion(Path.Combine(target, "sl.interposer.dll"))!;
        Assert.Equal(store.Streamline!.Version!.Minor, sl.Minor);
        await Installer.RestoreDlssAsync(GameScanner.Inspect(new GameEntry("G", game, "Manual")), target, default);
        File.Delete(Path.Combine(target, "sl.interposer.dll"));

        await Installer.UninstallAsync(GameScanner.Inspect(new GameEntry("G", game, "Manual")), target, default);
        Assert.Equal(["G-Win64-Shipping.exe", "sl.dlss_g.dll"], Directory.EnumerateFileSystemEntries(target).Select(f => Path.GetFileName(f)!).ToArray());
    }

    /// <summary>
    /// The sources that aren't on the main path: the catalog's NR runtime and RenoDX DLSS downloads (mirror, size and SHA-256 checks), GITC Uplift
    /// installed beside the NR runtime, and the Stable and Lilium DXVK archives. Same switch as above; the NR runtime is about 270 MB, kept in the temp cache.
    /// </summary>
    [Fact]
    public async Task RealCatalogUpliftAndDxvk_DownloadInstallAndUninstall()
    {
        if (Environment.GetEnvironmentVariable("DLSSU_INTEGRATION") != "1") return;

        var tmp = Path.Combine(Path.GetTempPath(), "dlssu-it2");
        var game = Path.Combine(tmp, "Game");
        if (Directory.Exists(game)) Directory.Delete(game, true);
        AppPaths.Root = Path.Combine(tmp, "appdata");
        AppPaths.Ensure();

        var github = new GitHubClient();
        var store = new ComponentStore(github, () => true);
        await store.RefreshAsync(default);
        Assert.NotNull(store.Uplift);

        var catalog = (await new CatalogClient(github).LoadAsync(default)).Document;
        Assert.NotNull(catalog);
        var fetch = new CatalogDownloader(github);
        var settings = new AppSettings();

        var nr = await ComponentStore.CheckDlssNrCatalogAsync(settings, catalog!.Sections.Neural?.Dlssnr, fetch, null, default);
        Assert.True(nr is not null || ComponentStore.DlssNrVersions.Count > 0, "the catalog's NR runtime was neither downloaded nor already in the library");
        Assert.NotEmpty(ComponentStore.DlssNrVersions);

        var renodx = await store.CheckRenoDxCatalogAsync(settings, catalog.Sections.RenodxDlss, fetch, null, default);
        Assert.True(renodx is not null || store.AddonBuilds(AddonKind.RenoDx).Count > 0, "the catalog's RenoDX DLSS add-on was neither downloaded nor already in the library");

        var target = Path.Combine(game, @"G\Binaries\Win64");
        Directory.CreateDirectory(target);
        File.Copy(Environment.ProcessPath!, Path.Combine(target, "G-Win64-Shipping.exe"));
        var info = GameScanner.Inspect(new GameEntry("G", game, "Manual"));
        var installer = new Installer(store);
        await installer.InstallAsync(info, target,
            new InstallOptions { Mode = InstallMode.ReShadeOnly, ReShade = true, Uplift = true, DlssNr = true, Proxy = "dxgi.dll", Overrides = TestProfiles.Recommended() }, null, default);
        foreach (var f in ComponentStore.UpliftFiles) Assert.True(File.Exists(Path.Combine(target, f)), f + " missing after the install");
        Assert.True(File.Exists(UpliftConfig.NrPath(target)), "nvngx_dlssnr.dll missing after the install");
        await Installer.UninstallAsync(GameScanner.Inspect(new GameEntry("G", game, "Manual")), target, default);
        Assert.Equal(["G-Win64-Shipping.exe"], Directory.EnumerateFileSystemEntries(target).Select(f => Path.GetFileName(f)!).ToArray());

        // Mainline OptiScaler (a 70 MB .7z): picked by its tag, downloaded with the GitHub digest check, placed beside the exe.
        Assert.NotNull(store.OptiMain);
        var mainTag = store.OptiMain!.Tag;
        Assert.EndsWith("-main", mainTag);
        await installer.InstallAsync(GameScanner.Inspect(new GameEntry("G", game, "Manual")), target,
            new InstallOptions { Opti = true, Proxy = "dxgi.dll", OptiTag = mainTag, Overrides = TestProfiles.Recommended() }, null, default);
        Assert.True(Installer.IsOptiScaler(Path.Combine(target, "dxgi.dll")));
        Assert.True(File.Exists(Path.Combine(target, "fakenvapi.dll")), "mainline's loose files are missing");
        Assert.False(File.Exists(Path.Combine(target, "setup_windows.bat")));
        Assert.Null(IniFile.Load(Path.Combine(target, "OptiScaler.ini")).Get("DlssNr", "Enabled"));
        Assert.Equal(mainTag, InstallManifest.Load(target)!.OptiTag);
        await Installer.UninstallAsync(GameScanner.Inspect(new GameEntry("G", game, "Manual")), target, default);
        Assert.Equal(["G-Win64-Shipping.exe"], Directory.EnumerateFileSystemEntries(target).Select(f => Path.GetFileName(f)!).ToArray());

        var dxvk = new DxvkLibrary(github);
        foreach (var channel in new[] { DxvkChannel.Stable, DxvkChannel.Lilium })
        {
            var release = await dxvk.LatestAsync(channel, default);
            Assert.NotNull(release);
            var build = await dxvk.EnsureAsync(release!, null, default);
            foreach (var arch in new[] { "x32", "x64" })
                foreach (var dll in new[] { "d3d8.dll", "d3d9.dll", "d3d10core.dll", "d3d11.dll", "dxgi.dll" })
                    Assert.True(File.Exists(DxvkLibrary.DllPath(build, arch, dll)), $"{release.Label}: {arch}/{dll} missing");
        }
    }
}
