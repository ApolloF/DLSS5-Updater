using System.Globalization;
using DLSSUpdater.Core;
using DLSSUpdater.ViewModels;

namespace DLSSUpdater.Tests;

/// <summary>The options F5 0.1.40 and GITC Uplift 2.1.0 added: which build shows them, what they write, and that each has help.</summary>
public sealed class OptiOptionsTests
{
    private static readonly (string Section, string Key)[] F5Keys040 =
    [
        ("FrameGen", "MotionSource"), ("DlssNr", "MotionSource"), ("DlssNr", "FinishedGpuWait"),
        .. new[] { "Exposure", "Brightness", "Gamma", "Blacks", "Whites", "Contrast", "Temperature", "Saturation" }.Select(k => ("DlssNr", "PostLut" + k)),
        .. new[] { "GpuTemp", "CpuTemp", "GpuHotspot", "GpuPower", "GpuUsage", "CpuHotspot", "CpuUsage" }.Select(k => ("Menu", "FpsOverlayShow" + k)),
    ];

    private static IniOptionViewModel[] F5Options() =>
        [.. SettingsOptions.Nr([]), .. SettingsOptions.Picture([]), .. SettingsOptions.Overlay([])];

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

        var picture = SettingsOptions.Picture([]);
        Assert.Equal(8, picture.Length);
        foreach (var o in picture)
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
        Assert.Equal(7, overlay.Length);
        Assert.All(overlay, o => Assert.Equal(["true"], o.Choices.Select(c => c.Value).Where(v => v is not null)));
        Assert.All(overlay, o => Assert.Equal("Menu", o.Section));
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
        foreach (var id in new[] { "f5-motion", "f5-gpu-wait", "f5-postlut", "f5-overlay", "opti-mainline" })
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
