using System.Globalization;
using DLSSUpdater.Core;
using DLSSUpdater.ViewModels;

namespace DLSSUpdater.Tests;

/// <summary>The options F5 0.1.40, 0.1.41 and 0.1.42 and GITC Uplift 2.1.0 added: which build shows them, what they write, and that each has help.</summary>
public sealed class OptiOptionsTests
{
    private static readonly (string Section, string Key)[] F5Keys040 =
    [
        ("FrameGen", "MotionSource"), ("DlssNr", "MotionSource"), ("DlssNr", "FinishedGpuWait"),
        .. new[] { "Exposure", "Brightness", "Gamma", "Blacks", "Whites", "Contrast", "Temperature", "Saturation" }.Select(k => ("DlssNr", "PostLut" + k)),
        .. new[] { "GpuTemp", "CpuTemp", "GpuHotspot", "GpuPower", "GpuUsage", "CpuHotspot", "CpuUsage" }.Select(k => ("Menu", "FpsOverlayShow" + k)),
    ];

    /// <summary>What 0.1.41's ini has and 0.1.40's lacks, and the options the app offers for them (diffed against the tags' OptiScaler.ini).</summary>
    private static readonly (string Section, string Key)[] F5Keys041Offered =
    [
        ("DlssNr", "ModelSkinMask"), ("DlssNr", "SkinMaskSource"), ("DlssNr", "RegionLookMode"), ("DlssNr", "SkinScatter"), ("DlssNr", "NativeMotionFill"),
        ("DlssNr", "SpatialSmoothCurve"), ("DlssNr", "SpatialAreaPacking"), ("Sharpness", "AfterNeuralRendering"), ("Menu", "FpsOverlayClock"),
        ("V-Sync", "VulkanPresentMode"),
    ];

    /// <summary>All 28 keys 0.1.41 added: the offered ones above and the ones left to the in-game menu.</summary>
    private static readonly (string Section, string Key)[] F5Keys041 =
    [
        .. F5Keys041Offered,
        .. new[] { "ModelSkinMaskAnyModel", "SkinMaskStability", "RegionLookMaxGap", "RegionToneSkin", "RegionToneRest", "RegionStructureSkin", "RegionStructureRest",
            "SkinScatterStrength", "SkinScatterRadius", "SkinScatterDetail", "SkinScatterRed", "SpatialAutoAdjustCenter", "VitReuseCopyFp8" }.Select(k => ("DlssNr", k)),
        .. new[] { "BabaModel", "BabaEdgeResponse", "BabaDebugView" }.Select(k => ("CAS", k)),
        ("OptiFG", "HudlessFlip"), ("FlipMeter", "InterpolationCount"),
    ];

    private static readonly (string Section, string Key)[] F5Keys042Offered = [("FakeHDR", "Enabled"), ("Menu", "FpsOverlayShowGpuClock"), ("Menu", "FpsOverlayShowCpuClock")];

    /// <summary>All 10 keys 0.1.42 added.</summary>
    private static readonly (string Section, string Key)[] F5Keys042 =
    [
        .. F5Keys042Offered,
        ("DlssNr", "KernelSet"), ("DlssNr", "RegionLookPass"), ("FakeHDR", "Power"), ("FakeHDR", "Radius1"), ("FakeHDR", "Radius2"),
        ("CAS", "OptiSharpenModel"), ("CAS", "OptiSharpenDebugView"),
    ];

    private static IniOptionViewModel[] F5Options() =>
        [.. SettingsOptions.Nr([]), .. SettingsOptions.Picture([]), .. SettingsOptions.Overlay([]), .. SettingsOptions.Present([])];

    private static IniOptionViewModel Option(IniOptionViewModel[] list, string section, string key) => list.Single(o => o.Section == section && o.Key == key);

    [Theory]
    [InlineData("v0.1.38-f5", false)]
    [InlineData("v0.1.39-f5", false)]
    [InlineData("v0.1.40-f5", true)]
    [InlineData("v0.1.41-f5", true)]
    [InlineData(null, true)]
    public void F5_0_1_40_Keys_AppearWithTheBuildThatAddedThem(string? tag, bool shown)
    {
        foreach (var (section, key) in F5Keys040) Assert.Equal(!shown, OptiSources.F5.Lacks(section, key, tag));

        var options = F5Options();
        foreach (var o in options) o.ApplySource(OptiSources.F5, tag);
        foreach (var (section, key) in F5Keys040)
            Assert.Equal(shown, options.Single(o => o.Section == section && o.Key == key).IsAvailable);
        // The older neighbours of the new keys stay.
        Assert.True(options.Single(o => o.Key == "FinishedPicture").IsAvailable);
    }

    [Theory]
    [InlineData("v0.1.39-f5", false, false)]
    [InlineData("v0.1.40-f5", false, false)]
    [InlineData("v0.1.41-f5", true, false)]
    [InlineData("v0.1.42-f5", true, true)]
    [InlineData(null, true, true)]
    public void F5_0_1_41_And_42_Keys_AppearWithTheBuildThatAddedThem(string? tag, bool shown041, bool shown042)
    {
        foreach (var (section, key) in F5Keys041) Assert.Equal(!shown041, OptiSources.F5.Lacks(section, key, tag));
        foreach (var (section, key) in F5Keys042) Assert.Equal(!shown042, OptiSources.F5.Lacks(section, key, tag));

        var options = F5Options();
        foreach (var o in options) o.ApplySource(OptiSources.F5, tag);
        foreach (var (section, key) in F5Keys041Offered) Assert.Equal(shown041, Option(options, section, key).IsAvailable);
        foreach (var (section, key) in F5Keys042Offered) Assert.Equal(shown042, Option(options, section, key).IsAvailable);
        // Their older neighbours stay.
        Assert.True(Option(options, "Menu", "FpsOverlayShowGpuTemp").IsAvailable == (tag is not "v0.1.39-f5"));
        Assert.True(Option(options, "DlssNr", "FinishedPicture").IsAvailable);
    }

    [Fact]
    public void F5_0_1_41_Dropped_NvngxFG_DisableHudless()
    {
        Assert.False(OptiSources.F5.Lacks("NvngxFG", "DisableHudless", "v0.1.40-f5"));
        Assert.True(OptiSources.F5.Lacks("NvngxFG", "DisableHudless", "v0.1.41-f5"));
        Assert.True(OptiSources.F5.Lacks("NvngxFG", "DisableHudless", "v0.1.42-f5"));
    }

    [Fact]
    public void TestedTag_IsTheNewestBuildTheOptionsWereCheckedAgainst()
    {
        Assert.Equal("v0.1.42", OptiSources.F5.TestedTag);
        Assert.False(OptiCompat.IsNewerThanTested(FileUtil.ParseTag("v0.1.42")!, FileUtil.ParseTag(OptiSources.F5.TestedTag)!));
        Assert.True(OptiCompat.IsNewerThanTested(FileUtil.ParseTag("v0.1.43")!, FileUtil.ParseTag(OptiSources.F5.TestedTag)!));
    }

    [Fact]
    public void Mainline_HasNoneOfTheF5_0_1_41_And_42_Keys()
    {
        // The [DlssNr] keys go with the section; every other new key, and the whole [FakeHDR] section, are unsupported by name.
        foreach (var (section, key) in F5Keys041.Concat(F5Keys042)) Assert.True(OptiSources.Mainline.Lacks(section, key, "v0.9.5-main"), $"[{section}] {key}");
        Assert.True(OptiSources.Mainline.IsUnsupported("FakeHDR", "Enabled"));
        var options = F5Options();
        foreach (var o in options) o.ApplySource(OptiSources.Mainline, "v0.9.5-main");
        foreach (var (section, key) in F5Keys041Offered.Concat(F5Keys042Offered)) Assert.False(Option(options, section, key).IsAvailable, $"[{section}] {key}");
        // Keys mainline 0.9.5 does have in the sections the new ones sit in.
        Assert.False(OptiSources.Mainline.Lacks("Sharpness", "Sharpness", "v0.9.5-main"));
        Assert.False(OptiSources.Mainline.Lacks("V-Sync", "ForceVsync", "v0.9.5-main"));
        Assert.False(OptiSources.Mainline.Lacks("Menu", "FpsOverlayType", "v0.9.5-main"));
    }

    [Fact]
    public void Mainline_HasNoneOfTheF5_0_1_40_Keys()
    {
        foreach (var (section, key) in F5Keys040) Assert.True(OptiSources.Mainline.Lacks(section, key, "v0.9.5-main"), $"[{section}] {key}");
        var options = F5Options();
        foreach (var o in options) o.ApplySource(OptiSources.Mainline, "v0.9.5-main");
        foreach (var (section, key) in F5Keys040)
            Assert.False(options.Single(o => o.Section == section && o.Key == key).IsAvailable, $"[{section}] {key}");
    }

    [Fact]
    public void NewOptions_WriteTheirDocumentedValues()
    {
        IEnumerable<string> Values(IniOptionViewModel[] list, string section, string key) =>
            list.Single(o => o.Section == section && o.Key == key).Choices.Select(c => c.Value).Where(v => v is not null)!;

        var nr = SettingsOptions.Nr([]);
        Assert.Equal(["game", "optical"], Values(nr, "DlssNr", "MotionSource"));
        Assert.Equal(["game", "optical"], Values(nr, "FrameGen", "MotionSource"));
        Assert.Equal(["0", "1", "2", "3"], Values(nr, "DlssNr", "FinishedGpuWait"));
        Assert.Equal(["true"], Values(nr, "DlssNr", "ModelSkinMask"));
        Assert.Equal(["1", "2"], Values(nr, "DlssNr", "SkinMaskSource"));
        Assert.Equal(["1"], Values(nr, "DlssNr", "RegionLookMode"));
        Assert.Equal(["true"], Values(nr, "DlssNr", "SkinScatter"));
        Assert.Equal(["true", "false"], Values(nr, "DlssNr", "NativeMotionFill"));
        Assert.Equal(["true"], Values(nr, "DlssNr", "SpatialSmoothCurve"));
        Assert.Equal(["true"], Values(nr, "DlssNr", "SpatialAreaPacking"));
        // NativeMotionFill is on in OptiScaler's own ini, so "Default" must not write anything and the off choice must write false.
        Assert.Null(nr.Single(o => o.Key == "NativeMotionFill").Choices[0].Value);

        var picture = SettingsOptions.Picture([]);
        var grades = picture.Where(o => o.Key.StartsWith("PostLut", StringComparison.Ordinal)).ToList();
        Assert.Equal(8, grades.Count);
        Assert.Equal(["true"], Values(picture, "FakeHDR", "Enabled"));
        Assert.Equal(["true"], Values(picture, "Sharpness", "AfterNeuralRendering"));
        Assert.Equal(10, picture.Length);
        foreach (var o in grades)
        {
            var limit = o.Key == "PostLutExposure" ? 3 : 1;
            var values = o.Choices.Where(c => c.Value is not null).Select(c => double.Parse(c.Value!, CultureInfo.InvariantCulture)).ToList();
            Assert.NotEmpty(values);
            Assert.All(values, v => Assert.InRange(v, -limit, limit));
            Assert.DoesNotContain(0d, values);
            Assert.Contains(values, v => v < 0);
            Assert.Contains(values, v => v > 0);
            Assert.Null(o.Choices[0].Value);
        }
        Assert.Equal("-0.500000", picture.Single(o => o.Key == "PostLutGamma").Choices.First(c => c.Label == "-0.5").Value);

        var overlay = SettingsOptions.Overlay([]);
        Assert.Equal(10, overlay.Length);
        Assert.All(overlay, o => Assert.Equal("Menu", o.Section));
        Assert.All(overlay.Where(o => o.Key != "FpsOverlayClock"), o => Assert.Equal(["true"], o.Choices.Select(c => c.Value).Where(v => v is not null)));
        // 0 off, 1 12-hour, 2 24-hour (ini comment); default off, so the list writes nothing for off.
        Assert.Equal(["1", "2"], Values(overlay, "Menu", "FpsOverlayClock"));
        Assert.Null(overlay.Single(o => o.Key == "FpsOverlayClock").Choices[0].Value);

        var present = SettingsOptions.Present([]);
        // VkPresentModeKHR: 0 immediate, 1 mailbox, 2 FIFO, 3 FIFO relaxed, 1000361000 FIFO latest ready (ini comment).
        Assert.Equal(["0", "1", "2", "3", "1000361000"], Values(present, "V-Sync", "VulkanPresentMode"));
        Assert.Null(present[0].Choices[0].Value);
    }

    [Fact]
    public void NewOptions_HaveTextHelpAndAdvice_NotMissingKeys()
    {
        var all = F5Options().Concat(SettingsOptions.Uplift([]));
        foreach (var o in all)
        {
            Assert.DoesNotContain("Opt_", o.Label);
            Assert.DoesNotContain("Opt_", o.Hint);
            Assert.All(o.Choices, c => { Assert.DoesNotContain("Opt_", c.Label); Assert.DoesNotContain("Opt_", c.Description ?? ""); });
            Assert.True(HelpTopics.Get(o.Topic) is not null, $"{o.Section}/{o.Key} has no help topic");
            Assert.True(HelpTopics.AdviceFor(o.Topic!) is not null, $"{o.Section}/{o.Key} has no advice");
        }
        foreach (var id in new[] { "f5-motion", "f5-gpu-wait", "f5-postlut", "f5-overlay", "f5-skin", "f5-motion-fill", "f5-edges", "f5-fakehdr", "f5-sharpen-nr", "f5-vk-present", "opti-mainline" })
        {
            var topic = HelpTopics.Get(id);
            Assert.NotNull(topic);
            Assert.DoesNotContain("Opt_", topic.Body);
            Assert.NotNull(HelpTopics.AdviceFor(id));
        }
        Assert.Contains("mainline", HelpTopics.Get("opti-build")!.Body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Uplift_2_1_0_HideHudless_IsAnOptionThatDefaultsOn()
    {
        Assert.Equal("1", UpliftConfig.Defaults["HideHudless"]);
        var option = SettingsOptions.Uplift([]).Single(o => o.Key == "HideHudless");
        Assert.Equal(UpliftConfig.Section, option.Section);
        Assert.Equal(["0", "1"], option.Choices.Select(c => c.Value).Where(v => v is not null).Distinct().Order());
        Assert.StartsWith("Default", option.Choices[0].Label);
        Assert.Equal("1", option.Choices[0].Value);
        Assert.Equal("2.1.0", UpliftConfig.TestedVersion);
        Assert.Contains("2.1.0", HelpTopics.Get("uplift")!.Body);
        Assert.DoesNotContain("Tested with 2.0.0", HelpTopics.Get("uplift")!.Body);
    }

    [Fact]
    public void DxvkHelp_SaysLatencySleepIsNotWrittenFromDxvk3_2()
    {
        var body = HelpTopics.Get("dxvk")!.Body;
        Assert.Contains("dxvk.latencySleep = Auto for the Lilium fork", body);
        Assert.Contains("3.2", body);
        Assert.DoesNotContain("dxvk.allowFse = False, dxvk.latencySleep = Auto and", body);
    }
}
