using System.Net;
using DLSSUpdater.Core;

namespace DLSSUpdater.Tests;

/// <summary>Download checks against a fake GitHub: no request leaves the machine.</summary>
public class ComponentStoreTests
{
    private sealed class FakeGitHub(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            // A real handler stops on a cancelled token; HttpClient itself no longer does since .NET 10.
            ct.ThrowIfCancellationRequested();
            lock (Requests) Requests.Add($"{request.Method} {request.RequestUri}");
            return Task.FromResult(respond(request));
        }
    }

    public ComponentStoreTests()
    {
        AppPaths.Root = Path.Combine(Path.GetTempPath(), "dlssu-store-" + Guid.NewGuid().ToString("N")[..8]);
        AppPaths.Ensure();
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    /// <summary>MFG Unlock's repo answers with <paramref name="mfgReleases"/>, every other API call with an empty list.</summary>
    private static FakeGitHub Releases(string mfgReleases, string dlssReleases = "[]", HttpStatusCode head = HttpStatusCode.OK) => new(r =>
    {
        var url = r.RequestUri!.ToString();
        if (r.Method == HttpMethod.Head) return new HttpResponseMessage(head);
        if (url.Contains(ComponentStore.MfgRepo + "/releases")) return Json(mfgReleases);
        if (url.Contains(ComponentStore.DlssRepo + "/releases")) return Json(dlssReleases);
        if (url.StartsWith("https://api.github.com/")) return Json("[]");
        if (url.EndsWith(".addon64")) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) };
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    });

    [Fact]
    public async Task Mfg_AnyOtherAddonInTheRelease_IsNotAccepted()
    {
        var gh = Releases("""[{"tag_name":"2.0","assets":[{"name":"something-else.addon64","browser_download_url":"https://example.invalid/something-else.addon64","digest":null}]}]""");
        var store = new ComponentStore(new GitHubClient(gh), () => true);
        await store.RefreshAsync(default);
        Assert.Null(store.Mfg);
    }

    [Fact]
    public async Task Mfg_AssetWithoutDigest_IsRefused()
    {
        var gh = Releases($$"""[{"tag_name":"2.0","assets":[{"name":"{{ComponentStore.MfgFile}}","browser_download_url":"https://example.invalid/{{ComponentStore.MfgFile}}"}]}]""");
        var store = new ComponentStore(new GitHubClient(gh), () => true);
        await store.RefreshAsync(default);
        Assert.Equal("2.0", store.Mfg?.Tag);

        await Assert.ThrowsAsync<InvalidDataException>(() => store.EnsureMfgAsync(null, null, default));
        Assert.False(ComponentStore.IsCached(Component.MfgUnlock, "2.0"));
        Assert.False(File.Exists(Path.Combine(ComponentStore.TagDir(Component.MfgUnlock, "2.0"), ComponentStore.MfgFile)));
    }

    [Fact]
    public async Task Dlss_PinnedVersion_RateLimitedCheckFails_InsteadOfSkippingFiles()
    {
        var store = new ComponentStore(new GitHubClient(Releases("[]", head: HttpStatusCode.TooManyRequests)), () => true);
        await Assert.ThrowsAsync<HttpRequestException>(() => store.EnsureDlssAsync("v310.1.0", null, default));
        Assert.False(ComponentStore.IsCached(Component.Dlss, "v310.1.0"));
    }

    [Fact]
    public async Task Dlss_Latest_RateLimitedCheck_NeverFallsBackToMain()
    {
        var gh = Releases("[]", dlssReleases: """[{"tag_name":"v310.2.0","assets":[]}]""", head: HttpStatusCode.ServiceUnavailable);
        var store = new ComponentStore(new GitHubClient(gh), () => true);
        await store.RefreshAsync(default);
        Assert.Equal("v310.2.0", store.Dlss?.Tag);

        await Assert.ThrowsAsync<HttpRequestException>(() => store.EnsureDlssAsync(null, null, default));
        Assert.DoesNotContain(gh.Requests, r => r.Contains("/main/"));
        Assert.False(ComponentStore.IsCached(Component.Dlss, "v310.2.0"));
    }

    [Fact]
    public async Task F5Source_UsesApiCache_AndFallsBackToCacheOffline()
    {
        var offline = false;
        var handler = new FakeGitHub(r =>
        {
            var url = r.RequestUri!.ToString();
            if (offline) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            if (url.Contains(OptiSources.F5.Repo + "/releases"))
            {
                var result = Json("""[{"tag_name":"v0.1.32","assets":[{"name":"OptiScaler-DLSSNR-F5-0.1.32.zip","browser_download_url":"https://example.invalid/package.zip"}]}]""");
                result.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"opti\"");
                return result;
            }
            if (url.StartsWith("https://api.github.com/")) return Json("[]");
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var store = new ComponentStore(new GitHubClient(handler), () => true);
        await store.RefreshAsync(default);
        Assert.Equal("v0.1.32-f5", store.Opti?.Tag);
        offline = true;
        await store.RefreshAsync(default);
        Assert.Equal("v0.1.32-f5", store.Opti?.Tag);
        Assert.DoesNotContain(handler.Requests, r => r.Contains("nvngx_dlssnr.dll"));
    }

    private const string F5Release =
        """[{"tag_name":"v0.1.32","prerelease":false,"assets":[""" +
        """{"name":"Optional-Vendor-Neutral-DLSS5-Forwarder.zip","browser_download_url":"https://example.invalid/fwd.zip"},""" +
        """{"name":"OptiScaler-DLSSNR-F5-0.1.32.zip","browser_download_url":"https://example.invalid/f5.zip"}]}]""";

    private static FakeGitHub F5Github(Func<bool> offline) => new(r =>
    {
        var url = r.RequestUri!.ToString();
        if (offline()) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        if (url.Contains(OptiSources.F5.Repo + "/releases")) return Json(F5Release);
        if (url.StartsWith("https://api.github.com/")) return Json("[]");
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    });

    [Fact]
    public async Task F5Source_PicksTheF5Zip_AndSuffixesTheTag()
    {
        var store = new ComponentStore(new GitHubClient(F5Github(() => false)), () => true);
        await store.RefreshAsync(default);
        Assert.Equal("v0.1.32-f5", store.Opti?.Tag);
        Assert.Equal("OptiScaler-DLSSNR-F5-0.1.32.zip", store.Opti!.Files[0].Name);
        Assert.Equal(new Version(0, 1, 32), store.Opti.Version);
    }

    private const string MainlineReleases =
        """[{"tag_name":"v0.9.5","prerelease":false,"assets":[""" +
        """{"name":"Optiscaler_0.9.5-final.20261116.7z","browser_download_url":"https://example.invalid/main.7z","digest":"sha256:77e3ed76bed04e1fb32bacb5a72799ff172f3da22ed5231c0cf3e84fe6761662"}]},""" +
        """{"tag_name":"nightly","prerelease":true,"assets":[{"name":"Optiscaler_nightly.7z","browser_download_url":"https://example.invalid/nightly.7z"}]}]""";

    [Fact]
    public async Task MainlineSource_PicksTheFinal7z_SuffixesTheTag_AndStaysApartFromF5()
    {
        var gh = new FakeGitHub(r =>
        {
            var url = r.RequestUri!.ToString();
            if (url.Contains(OptiSources.Mainline.Repo + "/releases")) return Json(MainlineReleases);
            if (url.Contains(OptiSources.F5.Repo + "/releases")) return Json(F5Release);
            if (url.StartsWith("https://api.github.com/")) return Json("[]");
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var store = new ComponentStore(new GitHubClient(gh), () => true);
        await store.RefreshAsync(default);

        Assert.Equal("v0.1.32-f5", store.Opti?.Tag);
        Assert.Equal("v0.9.5-main", store.OptiMain?.Tag);
        Assert.Equal("Optiscaler_0.9.5-final.20261116.7z", store.OptiMain!.Files[0].Name);
        Assert.Equal("77e3ed76bed04e1fb32bacb5a72799ff172f3da22ed5231c0cf3e84fe6761662", store.OptiMain.Files[0].Sha256);
        var offer = Assert.Single(store.OptiOffers());
        Assert.Equal("v0.9.5-main", offer.Tag);
        Assert.Equal("OptiScaler (mainline) v0.9.5 · download", offer.Label);
    }

    [Fact]
    public async Task MainlineSource_UnreachableGitHub_NeverFailsTheRefresh_AndOffersNothingUnknown()
    {
        var store = new ComponentStore(new GitHubClient(new FakeGitHub(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))), () => true);
        await store.RefreshAsync(default);
        Assert.Null(store.OptiMain);
        Assert.Empty(store.OptiOffers());
    }

    [Theory]
    [InlineData("Optiscaler_0.9.5-final.20261116.7z", true)]
    [InlineData("Optiscaler_0.9.2a-final.20260517._Reup.7z", true)]
    [InlineData("Optiscaler_0.9.4-final.20260718._MM.7z", true)]
    [InlineData("Optiscaler_0.9.5-final.20261116.7z.sha256", false)]
    [InlineData("Optiscaler_nightly.7z", false)]
    [InlineData("OptiScaler-DLSSNR-F5-0.1.32.zip", false)]
    public void MainlineAsset_MatchesTheFinal7z_NotNightliesOrChecksums(string name, bool match) =>
        Assert.Equal(match, OptiSources.Mainline.Asset.IsMatch(name));

    [Theory]
    [InlineData("v0.9.5-main", "OptiScaler (mainline)", "v0.9.5", true, false)]
    [InlineData("v0.1.40-f5", "OptiScaler F5", "v0.1.40", false, true)]
    [InlineData("v0.9.51", "OptiScaler-NR", "v0.9.51", false, false)]
    public void OptiTags_TellTheirSource(string tag, string name, string raw, bool main, bool f5)
    {
        Assert.Equal(name, OptiSources.NameOf(tag));
        Assert.Equal(raw, OptiSources.RawTag(tag));
        Assert.Equal(main, OptiSources.IsMainTag(tag));
        Assert.Equal(f5, OptiSources.IsF5Tag(tag));
        Assert.Equal(main || f5, OptiSources.IsInstallable(tag));
    }

    [Fact]
    public void Mainline_LacksTheNeuralRenderingKeys_ButKeepsTheMenuAndPluginKeys()
    {
        var main = OptiSources.Mainline;
        foreach (var (section, key) in new[] { ("DlssNr", "Enabled"), ("F5Low", "FrameGenerator"), ("MFGUnlock", "RTX40"), ("DLSSG", "Preset"), ("HDR", "PeakNits"), ("Memory", "ProtectMemory") })
            Assert.True(main.Lacks(section, key, "v0.9.5-main"), $"[{section}] {key}");
        foreach (var (section, key) in new[] { ("Menu", "ShortcutKey"), ("Plugins", "LoadReshade"), ("Hotfix", "ManualInputPolling") })
            Assert.False(main.Lacks(section, key, "v0.9.5-main"), $"[{section}] {key}");
        Assert.False(OptiSources.F5.Lacks("DlssNr", "Enabled", "v0.1.40-f5"));
    }

    [Fact]
    public void Library_ListsF5AndMainlineBuilds_EachNewestFirstInItsOwnGroup()
    {
        foreach (var tag in new[] { "v0.1.39-f5", "v0.1.40-f5", "v0.9.4-main", "v0.9.5-main" })
            ComponentStore.MarkComplete(Component.OptiScaler, new ReleaseInfo { Tag = tag });

        var builds = new ComponentStore(new GitHubClient(), () => true).Library(LibraryKind.OptiScaler);

        Assert.Equal(["v0.1.40-f5", "v0.1.39-f5", "v0.9.5-main", "v0.9.4-main"], builds.Select(b => b.Id));
        Assert.Equal("OptiScaler (mainline) v0.9.5", builds[2].Label);
        Assert.Equal(2, BuildCleanup.BeyondKeep(builds, 1).Count);
        Assert.DoesNotContain(BuildCleanup.BeyondKeep(builds, 1), b => b.Id is "v0.1.40-f5" or "v0.9.5-main");
    }

    [Theory]
    [InlineData("OptiScaler-DLSSNR-F5-0.1.32.zip", true)]
    [InlineData("OptiScaler-DLSSNR-F5-0.1.33-with-dlss-fg.zip", true)]
    [InlineData("OptiScaler-DLSSNR-F5-v0.1.34-with-dlss-fg.zip", true)]
    [InlineData("OptiScaler-DLSSNR-F5-v0.1.36-with-dlss-fg.zip", true)]
    [InlineData("v0.1.37-Optiscaler-F5.zip", true)]
    [InlineData("v0.1.37.2-Optiscaler-F5.zip", true)]
    [InlineData("v0.1.38-Optiscaler-F5.zip", true)]
    [InlineData("v0.1.38-optiscaler-f5.zip", true)]
    [InlineData("Optional-F5Low-Update-1.1.0.184.zip", false)]
    [InlineData("v0.1.38-Optiscaler-F5.zip.sha256", false)]
    [InlineData("Optional-Vendor-Neutral-DLSS5-Forwarder.zip", false)]
    [InlineData("OptiScaler-DLSSNR-Troubleshooting.md", false)]
    [InlineData("OptiScaler-DLSSNR-F5-v0.1.34-with-dlss-fg.zip.sha256", false)]
    public void F5Asset_MatchesOldAndRenamedZips_NotTheForwarderOrDocs(string name, bool match) =>
        Assert.Equal(match, OptiSources.F5.Asset.IsMatch(name));

    [Fact]
    public async Task F5Source_PicksTheRenamedZip_WithTheForwarderAndGuideBesideIt()
    {
        const string release =
            """[{"tag_name":"v0.1.34","prerelease":false,"assets":[""" +
            """{"name":"Optional-Vendor-Neutral-DLSS5-Forwarder.zip","browser_download_url":"https://example.invalid/fwd.zip"},""" +
            """{"name":"OptiScaler-DLSSNR-Troubleshooting.md","browser_download_url":"https://example.invalid/guide.md"},""" +
            """{"name":"OptiScaler-DLSSNR-F5-v0.1.34-with-dlss-fg.zip","browser_download_url":"https://example.invalid/f5.zip"}]},""" +
            """{"tag_name":"v0.1.33","prerelease":false,"assets":[{"name":"OptiScaler-DLSSNR-F5-0.1.33-with-dlss-fg.zip","browser_download_url":"https://example.invalid/f533.zip"}]}]""";
        var gh = new FakeGitHub(r =>
        {
            var url = r.RequestUri!.ToString();
            if (url.Contains(OptiSources.F5.Repo + "/releases")) return Json(release);
            if (url.StartsWith("https://api.github.com/")) return Json("[]");
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var store = new ComponentStore(new GitHubClient(gh), () => true);
        await store.RefreshAsync(default);
        Assert.Equal("v0.1.34-f5", store.Opti?.Tag);
        Assert.Equal("OptiScaler-DLSSNR-F5-v0.1.34-with-dlss-fg.zip", Assert.Single(store.Opti!.Files).Name);
    }

    [Theory]
    [InlineData("v0.1.32-f5", true, false, true, false)]
    [InlineData("v0.1.33-f5", false, true, false, false)]
    [InlineData("v0.1.34-f5", false, true, false, true)]
    [InlineData(null, false, true, false, true)]
    public void F5Keys_FollowTheBuildVersion(string? tag, bool forceHdr, bool hdrOutput, bool adaUnlock, bool mfgUnlock)
    {
        var f5 = OptiSources.F5;
        Assert.Equal(!forceHdr, f5.Lacks("HDR", "ForceHDR", tag));
        Assert.Equal(!forceHdr, f5.Lacks("HDR", "SkipColorSpace", tag));
        Assert.Equal(!hdrOutput, f5.Lacks("HDR", "Enabled", tag));
        Assert.Equal(!hdrOutput, f5.Lacks("hdr", "peaknits", tag));
        Assert.Equal(!adaUnlock, f5.Lacks("DLSSG", "AdaMfgUnlock", tag));
        Assert.Equal(!mfgUnlock, f5.Lacks("MFGUnlock", "RTX40", tag));
        Assert.False(f5.Lacks("HDR", "UseHDR10", tag));
        Assert.True(f5.Lacks("DlssNr", "DenoiseFirst", tag));
    }

    [Fact]
    public async Task F5Source_PicksTheNewlyNamedZip_AndTheFourPartTag()
    {
        const string release =
            """[{"tag_name":"v0.1.37.2","prerelease":false,"assets":[""" +
            """{"name":"Optional-Vendor-Neutral-DLSS5-Forwarder.zip","browser_download_url":"https://example.invalid/fwd.zip"},""" +
            """{"name":"Optional-F5Low-Update-1.1.0.184.zip","browser_download_url":"https://example.invalid/f5low.zip"},""" +
            """{"name":"OptiScaler-DLSSNR-Troubleshooting.md","browser_download_url":"https://example.invalid/guide.md"},""" +
            """{"name":"v0.1.37.2-Optiscaler-F5.zip","browser_download_url":"https://example.invalid/f5.zip"}]}]""";
        var gh = new FakeGitHub(r =>
        {
            var url = r.RequestUri!.ToString();
            if (url.Contains(OptiSources.F5.Repo + "/releases")) return Json(release);
            if (url.StartsWith("https://api.github.com/")) return Json("[]");
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var store = new ComponentStore(new GitHubClient(gh), () => true);
        await store.RefreshAsync(default);
        Assert.Equal("v0.1.37.2-f5", store.Opti?.Tag);
        Assert.Equal(new Version(0, 1, 37, 2), store.Opti!.Version);
        Assert.Equal("v0.1.37.2-Optiscaler-F5.zip", Assert.Single(store.Opti.Files).Name);
    }

    [Theory]
    [InlineData("v0.1.34-f5", false, false, false, false)]
    [InlineData("v0.1.35.1-f5", true, false, false, false)]
    [InlineData("v0.1.36-f5", true, true, false, false)]
    [InlineData("v0.1.37-f5", true, true, true, false)]
    [InlineData("v0.1.37.2-f5", true, true, true, false)]
    [InlineData("v0.1.38-f5", true, true, true, false)]
    [InlineData("v0.1.39-f5", true, true, true, true)]
    [InlineData(null, true, true, true, true)]
    public void F5NewKeys_AppearWithTheBuildThatAddedThem(string? tag, bool multiView, bool f5Low, bool depthFade, bool v039)
    {
        var f5 = OptiSources.F5;
        Assert.Equal(!multiView, f5.Lacks("DlssNr", "MultiViewScreens", tag));
        Assert.Equal(!f5Low, f5.Lacks("F5Low", "FrameGenerator", tag));
        Assert.Equal(!f5Low, f5.Lacks("f5low", "keepgamedlssg", tag));
        Assert.Equal(!f5Low, f5.Lacks("DlssNr", "SecondaryFeatures", tag));
        foreach (var key in new[] { "DepthFade", "DepthFadeFarStart", "DepthFadeFarEnd", "DepthFadeFarStrength", "DepthFadeNearStart", "DepthFadeNearEnd", "DepthFadeNearStrength", "DepthFadeSkyStrength" })
            Assert.Equal(!depthFade, f5.Lacks("DlssNr", key, tag));
        foreach (var (section, key) in new[] { ("F5Low", "VulkanLatencyGate"), ("F5Low", "VulkanTearing"), ("F5Low", "VulkanFlipMetering"), ("F5Low", "VulkanPacer"), ("DLSSG", "Preset"), ("Memory", "ProtectMemory"), ("XeSS", "UnrealDepth") })
            Assert.Equal(!v039, f5.Lacks(section, key, tag));
    }

    [Fact]
    public void F5Options_ShowFromTheirBuild_AndNeverWriteFrameGenerationOutputKeys()
    {
        var options = DLSSUpdater.ViewModels.SettingsOptions.Nr([]);
        DLSSUpdater.ViewModels.IniOptionViewModel Opt(string key, string? section = null) => options.Single(o => o.Key == key && (section is null || o.Section == section));

        foreach (var o in options) o.ApplySource(OptiSources.F5, "v0.1.36-f5");
        Assert.True(Opt("FrameGenerator").IsAvailable);
        Assert.True(Opt("MultiViewScreens").IsAvailable);
        Assert.False(Opt("DepthFade").IsAvailable);

        foreach (var o in options) o.ApplySource(OptiSources.F5, "v0.1.38-f5");
        Assert.True(Opt("DepthFadeSkyStrength").IsAvailable);
        Assert.False(Opt("ProtectMemory").IsAvailable);
        Assert.False(Opt("Preset", "DLSSG").IsAvailable);
        Assert.False(Opt("UnrealDepth").IsAvailable);
        Assert.False(Opt("VulkanTearing").IsAvailable);

        foreach (var o in options) o.ApplySource(OptiSources.F5, "v0.1.39-f5");
        Assert.True(Opt("ProtectMemory").IsAvailable);
        Assert.True(Opt("Preset", "DLSSG").IsAvailable);
        Assert.True(Opt("UnrealDepth").IsAvailable);
        Assert.True(Opt("VulkanTearing").IsAvailable);
        // The Preset key also exists under [DlssNr] (a different option): only the [DLSSG] one is new.
        Assert.True(Opt("Preset", "DlssNr").IsAvailable);
        Assert.Equal(["A", "B", "C"], Opt("Preset", "DLSSG").Choices.Select(c => c.Value).Where(v => v is not null));
        Assert.Equal(["off", "fg", "all"], Opt("ProtectMemory").Choices.Select(c => c.Value).Where(v => v is not null));
        Assert.Equal(["true", "false"], Opt("VulkanPacer").Choices.Select(c => c.Value).Where(v => v is not null).OrderByDescending(v => v));

        Assert.Equal(["xefg_tensor", "dlssg", "intel"], Opt("FrameGenerator").Choices.Select(c => c.Value).Where(v => v is not null));
        Assert.Equal(["0", "1", "2"], Opt("SecondaryFeatures").Choices.Select(c => c.Value).Where(v => v is not null));
        Assert.DoesNotContain(options, o => o.Key.Equals("FGOutput", StringComparison.OrdinalIgnoreCase) || o.Key.StartsWith("NativeBlend") || o.Key.StartsWith("NativeDepth"));
    }

    [Fact]
    public void HdrOptions_ShowTheKeysOfTheDefaultBuildsVersion()
    {
        var options = DLSSUpdater.ViewModels.SettingsOptions.HdrOutput([]);
        bool Shown(string key) => options.Single(o => o.Key == key).IsAvailable;

        foreach (var o in options) o.ApplySource(OptiSources.F5, "v0.1.32-f5");
        Assert.True(Shown("ForceHDR"));
        Assert.True(Shown("SkipColorSpace"));
        Assert.False(Shown("Enabled"));
        Assert.False(Shown("GameNits"));
        Assert.True(Shown("UseHDR10"));

        foreach (var o in options) o.ApplySource(OptiSources.F5, "v0.1.34-f5");
        Assert.False(Shown("ForceHDR"));
        Assert.False(Shown("SkipColorSpace"));
        Assert.True(Shown("Enabled"));
        Assert.True(Shown("PeakNits"));
        Assert.True(Shown("Decode"));
        Assert.True(Shown("UseHDR10"));
    }

    [Fact]
    public void CompatFlagsManagedKeysWhoseDocumentationChanged()
    {
        const string tested = "[DlssNr]\n; 0 manual, 1 game exposure. Default 0.\nWhitePointSource=auto\n\n; Strength\nIntensity=auto\n; Unmanaged\nOther=auto\n";
        const string release = "[DlssNr]\r\n; 0 manual, 1 game exposure,\r\n;   2 scanned. Default 1.\r\nWhitePointSource=auto\r\n\r\n;   Strength  \r\nIntensity=auto\r\n; Unmanaged, reworded\r\nOther=auto\r\n";
        var then = OptiCompat.KeyDocs(tested);
        Assert.Equal("0 manual, 1 game exposure. Default 0.", then[("dlssnr", "whitepointsource")]);
        var changed = OptiCompat.ChangedDocs(then, OptiCompat.KeyDocs(release), [("DlssNr", "WhitePointSource"), ("DlssNr", "Intensity"), ("DlssNr", "Gone")]);
        Assert.Equal(["[DlssNr] WhitePointSource"], changed);
        var report = new CompatReport("v0.9.60", [], false, "v0.9.51") { ChangedKeys = changed };
        Assert.False(report.HasIssues);
        Assert.Contains("WhitePointSource", report.Summary);
    }

    [Fact]
    public void EveryOption_HasHelpAndAdvice_AndStaysInsideTheModsValidRange()
    {
        var all = DLSSUpdater.ViewModels.SettingsOptions.ReShade([]).Concat(DLSSUpdater.ViewModels.SettingsOptions.Mfg([]))
            .Concat(DLSSUpdater.ViewModels.SettingsOptions.RenoDx([])).Concat(DLSSUpdater.ViewModels.SettingsOptions.Lecram([])).Concat(DLSSUpdater.ViewModels.SettingsOptions.Nr([]))
            .Concat(DLSSUpdater.ViewModels.SettingsOptions.Tonemap([])).Concat(DLSSUpdater.ViewModels.SettingsOptions.HdrOutput([]));
        foreach (var o in all)
        {
            Assert.True(DLSSUpdater.ViewModels.HelpTopics.Get(o.Topic) is not null, $"{o.Key} has no help topic");
            Assert.True(DLSSUpdater.ViewModels.HelpTopics.AdviceFor(o.Topic!) is not null, $"{o.Key} has no advice");
        }
        int[] Values(string key) => DLSSUpdater.ViewModels.SettingsOptions.Mfg([]).Single(o => o.Key == key).Choices
            .Where(c => c.Value is not null).Select(c => int.Parse(c.Value!)).ToArray();
        // Ranges from mavismmg/MFGAdaUnlock-RenoDx addon.cpp: MaxCount 2..5, VRR headroom 50..300 bp, boundary mode 0..2.
        Assert.All(Values("MaxCount"), v => Assert.InRange(v, 2, 5));
        Assert.All(Values("ReflexVrrHeadroomBasisPoints"), v => Assert.InRange(v, 50, 300));
        Assert.All(Values("BoundaryArtifactMitigationMode"), v => Assert.InRange(v, 0, 2));
        Assert.All(Values("ForceMultiplier"), v => Assert.InRange(v, 2, 6));
    }

    [Fact]
    public void RunBeforeSr_ShowsF5sUpstreamDefault_AndOffIsWritten()
    {
        var overrides = new System.Collections.ObjectModel.ObservableCollection<IniOverride>();
        var before = DLSSUpdater.ViewModels.SettingsOptions.Nr(overrides).Single(o => o.Key == "RunBeforeSR");
        Assert.False(before.IsToggle);
        Assert.Null(before.Selected.Value);
        Assert.Contains("(off)", before.Selected.Description);

        before.Selected = before.Choices.Single(c => c.Label == "Off");
        Assert.Equal("false", Assert.Single(overrides).Value);
        before.Selected = before.Choices[0];
        Assert.Empty(overrides);
    }

    [Fact]
    public void OptionBases_AreF5s_AndTheNrOnlyOptionsAreGone()
    {
        var overrides = new System.Collections.ObjectModel.ObservableCollection<IniOverride> { new("DlssNr", "ReversibleMode", "6") };
        var mode = DLSSUpdater.ViewModels.SettingsOptions.Tonemap(overrides).Single(o => o.Key == "ReversibleMode");
        var nr = DLSSUpdater.ViewModels.SettingsOptions.Nr([]);

        Assert.Equal("PQ composed", mode.Selected.Label);
        Assert.Contains("Ray Reconstruction", nr.Single(o => o.Key == "RunBeforeSR").Hint);
        Assert.DoesNotContain(nr, o => o.Key is "DenoiseFirst" or "ResidualAcrossRR" or "PrivateUpscaler");
        Assert.DoesNotContain(DLSSUpdater.ViewModels.SettingsOptions.Tonemap([]), o => o.Key == "AutoExposureHighlightProtection");
        Assert.DoesNotContain(DLSSUpdater.ViewModels.SettingsOptions.HdrOutput([]), o => o.Key == "HdrTransfer");
    }

    [Fact]
    public void OptiSources_TellF5TagsFromLegacyNrTags_AndRawTagStripsOnlyTheSuffix()
    {
        Assert.True(OptiSources.IsF5Tag("v0.1.32-f5"));
        Assert.False(OptiSources.IsF5Tag("v0.9.51"));
        Assert.False(OptiSources.IsF5Tag(null));
        Assert.Equal("OptiScaler F5", OptiSources.NameOf("v0.1.32-f5"));
        Assert.Equal("OptiScaler F5", OptiSources.NameOf(null));
        Assert.Equal(OptiSources.LegacyNrName, OptiSources.NameOf("v0.9.51"));
        Assert.Equal("v0.1.32", OptiSources.RawTag("v0.1.32-f5"));
        Assert.Equal("v0.9.51", OptiSources.RawTag("v0.9.51"));
    }

    [Fact]
    public async Task Offline_OnlyReturnsACachedF5Release_NeverALegacyNrOne()
    {
        ComponentStore.MarkComplete(Component.OptiScaler, new ReleaseInfo { Tag = "v0.9.51" });
        var offline = true;
        var store = new ComponentStore(new GitHubClient(F5Github(() => offline)), () => true);
        await store.RefreshAsync(default);
        Assert.Null(store.Opti);

        ComponentStore.MarkComplete(Component.OptiScaler, new ReleaseInfo { Tag = "v0.1.32-f5" });
        await store.RefreshAsync(default);
        Assert.Equal("v0.1.32-f5", store.Opti?.Tag);
    }

    [Fact]
    public void SavedLegacyNrSourceAndPick_MoveToTheNewestF5()
    {
        FileUtil.AtomicWriteText(AppPaths.SettingsFile, """{"OptiSource":"someone/else","OptiTag":"v0.9.51","Games":{"g":{"OptiTag":"v0.9.40"}}}""");

        var s = AppSettings.Load();

        Assert.Null(s.OptiTag);
        Assert.Null(s.For("g").OptiTag);
        Assert.DoesNotContain("OptiSource", File.ReadAllText(AppPaths.SettingsFile));
    }

    [Fact]
    public async Task Refresh_CancelledByTheUser_StopsInsteadOfFallingBackToTheCache()
    {
        var handler = new FakeGitHub(_ => Json("[]"));
        var store = new ComponentStore(new GitHubClient(handler), () => true);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.RefreshAsync(cts.Token));
    }

    [Fact]
    public async Task ReShade_SiteTimeout_FallsBackToGitHubTags()
    {
        var handler = new FakeGitHub(r =>
        {
            var url = r.RequestUri!.ToString();
            if (url.StartsWith(ComponentStore.ReShadeSite)) throw new TaskCanceledException("timed out");
            if (url.Contains(ComponentStore.ReShadeRepo + "/tags")) return Json("""[{"name":"v6.4.1"},{"name":"v6.3.3"}]""");
            if (url.StartsWith("https://api.github.com/")) return Json("[]");
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var store = new ComponentStore(new GitHubClient(handler), () => true);
        await store.RefreshAsync(default);
        Assert.Equal("6.4.1", store.ReShade?.Tag);
    }
}
