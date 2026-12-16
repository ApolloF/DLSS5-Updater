using System.Text.RegularExpressions;

namespace DLSSUpdater.Core;

/// <summary>
/// The OptiScaler build the app installs (<see cref="OptiSources.F5"/>). <paramref name="TagSuffix"/> is appended to the GitHub tag
/// inside this app, so its cache folders and install records stay apart from the OptiScaler-NR tags older versions recorded.
/// <paramref name="Name"/> is the product name every label in the app uses; <paramref name="Label"/> adds the maintainer.
/// <paramref name="UnsupportedKeys"/> are keys no build of the source has (OptiScaler-NR's own, so an update from an NR install
/// drops what the app wrote for them); <paramref name="VersionedKeys"/> are keys only some of its builds have, so whether a build
/// has one depends on its tag.
/// </summary>
public sealed record OptiSource(
    string Repo, string Name, string Label, Regex Asset, string TagSuffix, string TestedTag,
    string[] ExtraFiles, (string Section, string Key)[] UnsupportedKeys, OptiKeyRange[]? VersionedKeys = null)
{
    /// <summary>
    /// Mainline OptiScaler: the package is a flat folder that goes next to the game's exe (what its setup_windows.bat copies), not one
    /// <c>OptiScaler\</c> folder, and it ships as a .7z.
    /// </summary>
    public bool Flat { get; init; }

    /// <summary>Whole ini sections the build doesn't have (mainline has no neural rendering: no [DlssNr], [F5Low] or [MFGUnlock]).</summary>
    public string[] UnsupportedSections { get; init; } = [];

    /// <summary>The package folders the install mirrors into the game (the first one holds the build's own files).</summary>
    public string[] PackageDirs { get; init; } = ["OptiScaler", "Licenses"];

    /// <summary>True when the build can run DLSS neural rendering itself (the F5 fork); mainline OptiScaler can't.</summary>
    public bool HasNr => !Flat;

    public bool IsUnsupported(string section, string key) =>
        UnsupportedSections.Contains(section, StringComparer.OrdinalIgnoreCase) ||
        UnsupportedKeys.Any(u => u.Section.Equals(section, StringComparison.OrdinalIgnoreCase) && u.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// True when the build behind <paramref name="tag"/> (app-internal or raw) has no such key. A null or unreadable tag means
    /// the tested build.
    /// </summary>
    public bool Lacks(string section, string key, string? tag)
    {
        if (IsUnsupported(section, key)) return true;
        var range = VersionedKeys?.FirstOrDefault(r => r.Section.Equals(section, StringComparison.OrdinalIgnoreCase) && r.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (range is null) return false;
        var v = FileUtil.ParseTag(tag is null ? null : OptiSources.RawTag(tag)) ?? FileUtil.ParseTag(TestedTag)!;
        return (range.Since is { } since && v < FileUtil.ParseTag(since)) || (range.Until is { } until && v >= FileUtil.ParseTag(until));
    }

    /// <summary>What a ComboBox shows; records otherwise print every member.</summary>
    public override string ToString() => Label;
}

/// <summary>A key that exists from <paramref name="Since"/> (inclusive) up to <paramref name="Until"/> (exclusive); null is open-ended.</summary>
public sealed record OptiKeyRange(string Section, string Key, string? Since = null, string? Until = null);

public static class OptiSources
{
    /// <summary>F5 0.1.33 replaced [HDR] ForceHDR / SkipColorSpace with its HDR output for SDR games.</summary>
    private static readonly string[] HdrOutputKeys = ["Enabled", "Convert", "PeakNits", "GameNits", "Decode", "CompareKey"];

    /// <summary>F5 0.1.37's depth fade, all in [DlssNr].</summary>
    private static readonly string[] DepthFadeKeys =
    [
        "DepthFade", "DepthFadeFarStart", "DepthFadeFarEnd", "DepthFadeFarStrength", "DepthFadeNearStart", "DepthFadeNearEnd",
        "DepthFadeNearStrength", "DepthFadeSkyStrength",
    ];

    /// <summary>F5 0.1.39's F5Low settings for a native Vulkan swapchain.</summary>
    private static readonly string[] VulkanF5LowKeys = ["VulkanLatencyGate", "VulkanTearing", "VulkanFlipMetering", "VulkanPacer"];

    /// <summary>F5 0.1.40's picture adjustments, all in [DlssNr].</summary>
    private static readonly string[] PostLutKeys =
        ["PostLutExposure", "PostLutBrightness", "PostLutGamma", "PostLutBlacks", "PostLutWhites", "PostLutContrast", "PostLutTemperature", "PostLutSaturation"];

    /// <summary>F5 0.1.40's temperature, power and load rows of the FPS overlay, all in [Menu].</summary>
    private static readonly string[] OverlaySensorKeys =
    [
        "FpsOverlayShowGpuTemp", "FpsOverlayShowCpuTemp", "FpsOverlayShowGpuHotspot", "FpsOverlayShowGpuPower", "FpsOverlayShowGpuUsage",
        "FpsOverlayShowCpuHotspot", "FpsOverlayShowCpuUsage",
    ];

    /// <summary>F5 0.1.41's neural rendering keys (skin mask, per-region look, skin softening, Compress screen edges, fill unmatched motion), all in [DlssNr].</summary>
    private static readonly string[] Nr041Keys =
    [
        "ModelSkinMask", "ModelSkinMaskAnyModel", "SkinMaskSource", "SkinMaskStability", "RegionLookMode", "RegionLookMaxGap", "RegionToneSkin", "RegionToneRest",
        "RegionStructureSkin", "RegionStructureRest", "SkinScatter", "SkinScatterStrength", "SkinScatterRadius", "SkinScatterDetail", "SkinScatterRed",
        "SpatialSmoothCurve", "SpatialAreaPacking", "SpatialAutoAdjustCenter", "NativeMotionFill", "VitReuseCopyFp8",
    ];

    /// <summary>F5 0.1.42's Fake HDR keys, all in [FakeHDR] (a section mainline 0.9.5 lacks).</summary>
    private static readonly string[] FakeHdrKeys = ["Enabled", "Power", "Radius1", "Radius2"];

    /// <summary>The neural sharpening keys F5 ported from upstream's nightly: Baba in 0.1.41, OptiSharpen in 0.1.42, all in [CAS].</summary>
    private static readonly string[] BabaKeys = ["BabaModel", "BabaEdgeResponse", "BabaDebugView"];
    private static readonly string[] OptiSharpenKeys = ["OptiSharpenModel", "OptiSharpenDebugView"];

    /// <summary>F5 0.1.34's built-in MFG unlock, one key per GPU family; 0.1.33 had none, older builds the [DLSSG] Ada/Ampere keys.</summary>
    internal static readonly string[] MfgUnlockKeys = ["XeFG", "RTX40", "RTX2030"];

    /// <summary>
    /// Asset names: "-0.1.32.zip" up to 0.1.32, "-0.1.33-with-dlss-fg.zip", "-v0.1.34-with-dlss-fg.zip" (up to 0.1.36), then
    /// "v0.1.37-Optiscaler-F5.zip" (the tag can have four parts, v0.1.37.2). The forwarder, the F5Low update and the guide
    /// beside the zip don't match.
    /// </summary>
    public static readonly OptiSource F5 = new(
        "janblade/OptiScaler-F5-DLSSNR-Multipass", "OptiScaler F5", "OptiScaler F5 (janblade)",
        new Regex(@"^(OptiScaler-DLSSNR-F5-v?[\d.]+(-with-dlss-fg)?|v[\d.]+-Optiscaler-F5)\.zip$", RegexOptions.IgnoreCase), "-f5", "v0.1.42",
        ["nvngx.dll_dlssnr.dll"],
        [("DlssNr", "DenoiseFirst"), ("DlssNr", "PrivateUpscaler"), ("DlssNr", "ResidualAcrossRR"), ("DlssNr", "HdrTransfer"), ("DlssNr", "AutoExposureHighlightProtection")],
        [
            new("HDR", "ForceHDR", Until: "v0.1.33"), new("HDR", "SkipColorSpace", Until: "v0.1.33"),
            .. HdrOutputKeys.Select(k => new OptiKeyRange("HDR", k, Since: "v0.1.33")),
            new("DLSSG", "AdaMfgUnlock", Until: "v0.1.33"), new("DLSSG", "AmpereMfgUnlock", Until: "v0.1.33"),
            .. MfgUnlockKeys.Select(k => new OptiKeyRange("MFGUnlock", k, Since: "v0.1.34")),
            new("DlssNr", "MultiViewScreens", Since: "v0.1.35.1"),
            new("F5Low", "FrameGenerator", Since: "v0.1.36"), new("F5Low", "KeepGameDlssg", Since: "v0.1.36"), new("DlssNr", "SecondaryFeatures", Since: "v0.1.36"),
            .. DepthFadeKeys.Select(k => new OptiKeyRange("DlssNr", k, Since: "v0.1.37")),
            .. VulkanF5LowKeys.Select(k => new OptiKeyRange("F5Low", k, Since: "v0.1.39")),
            new("DLSSG", "Preset", Since: "v0.1.39"), new("Memory", "ProtectMemory", Since: "v0.1.39"), new("XeSS", "UnrealDepth", Since: "v0.1.39"),
            new("FrameGen", "MotionSource", Since: "v0.1.40"), new("DlssNr", "MotionSource", Since: "v0.1.40"), new("DlssNr", "FinishedGpuWait", Since: "v0.1.40"),
            .. PostLutKeys.Select(k => new OptiKeyRange("DlssNr", k, Since: "v0.1.40")),
            .. OverlaySensorKeys.Select(k => new OptiKeyRange("Menu", k, Since: "v0.1.40")),
            new("NvngxFG", "DisableHudless", Until: "v0.1.41"),
            .. Nr041Keys.Select(k => new OptiKeyRange("DlssNr", k, Since: "v0.1.41")),
            .. BabaKeys.Select(k => new OptiKeyRange("CAS", k, Since: "v0.1.41")),
            new("Sharpness", "AfterNeuralRendering", Since: "v0.1.41"), new("V-Sync", "VulkanPresentMode", Since: "v0.1.41"),
            new("Menu", "FpsOverlayClock", Since: "v0.1.41"), new("OptiFG", "HudlessFlip", Since: "v0.1.41"), new("FlipMeter", "InterpolationCount", Since: "v0.1.41"),
            new("DlssNr", "KernelSet", Since: "v0.1.42"), new("DlssNr", "RegionLookPass", Since: "v0.1.42"),
            .. FakeHdrKeys.Select(k => new OptiKeyRange("FakeHDR", k, Since: "v0.1.42")),
            .. OptiSharpenKeys.Select(k => new OptiKeyRange("CAS", k, Since: "v0.1.42")),
            new("Menu", "FpsOverlayShowGpuClock", Since: "v0.1.42"), new("Menu", "FpsOverlayShowCpuClock", Since: "v0.1.42"),
        ]);

    /// <summary>
    /// Upstream OptiScaler (optiscaler/OptiScaler), the build without neural rendering. Tags keep a "-main" suffix inside this app so its cache
    /// folders, records and picks stay apart from F5's. Assets: <c>Optiscaler_0.9.5-final.20261116.7z</c>, also with a letter after the version
    /// (0.9.2a) and a trailing label (<c>._Reup</c>, <c>._MM</c>). The tested tag is the newest release (0.9.5, the last of the 0.9 line; its
    /// v10 successor only exists as the "nightly" pre-release).
    /// </summary>
    public static readonly OptiSource Mainline = new(
        "optiscaler/OptiScaler", Loc.T("OptiScaler_mainline"), Loc.T("OptiScaler_mainline"),
        new Regex(@"^Optiscaler_[\d.]+[a-z]?-final\.\d+(\.[^.]*)?\.7z$", RegexOptions.IgnoreCase), "-main", "v0.9.5",
        [],
        [("DLSSG", "AdaMfgUnlock"), ("DLSSG", "AmpereMfgUnlock"), ("DLSSG", "Preset"), ("XeSS", "UnrealDepth"), ("FrameGen", "MotionSource"),
            .. OverlaySensorKeys.Select(k => ("Menu", k)), .. HdrOutputKeys.Select(k => ("HDR", k)),
            .. BabaKeys.Concat(OptiSharpenKeys).Select(k => ("CAS", k)), ("Sharpness", "AfterNeuralRendering"), ("V-Sync", "VulkanPresentMode"),
            ("Menu", "FpsOverlayClock"), ("Menu", "FpsOverlayShowGpuClock"), ("Menu", "FpsOverlayShowCpuClock"), ("OptiFG", "HudlessFlip"),
            ("FlipMeter", "InterpolationCount")])
    {
        Flat = true,
        PackageDirs = ["D3D12_Optiscaler", "Licenses"],
        UnsupportedSections = ["DlssNr", "F5Low", "MFGUnlock", "Memory", "FakeHDR"],
    };

    public static readonly IReadOnlyList<OptiSource> All = [F5, Mainline];

    /// <summary>
    /// What the app called OptiScaler-NR (ShyVortex's fork, earlier wilsjo2's), the second source until F5 became the only one. Its
    /// app tags have no suffix, so a game whose record holds one still shows what it has until its next update installs the chosen build.
    /// </summary>
    public const string LegacyNrName = "OptiScaler-NR";

    /// <summary>True for an app-internal tag of an F5 build; false for a mainline tag or an OptiScaler-NR tag an older version recorded.</summary>
    public static bool IsF5Tag(string? tag) => tag is not null && tag.EndsWith(F5.TagSuffix, StringComparison.OrdinalIgnoreCase);

    /// <summary>True for an app-internal tag of a mainline OptiScaler build.</summary>
    public static bool IsMainTag(string? tag) => tag is not null && tag.EndsWith(Mainline.TagSuffix, StringComparison.OrdinalIgnoreCase);

    /// <summary>True for a tag of a build the app installs (F5 or mainline); false for null and for an old OptiScaler-NR tag.</summary>
    public static bool IsInstallable(string? tag) => IsF5Tag(tag) || IsMainTag(tag);

    /// <summary>The source an app-internal tag belongs to; null (the newest build the app installs) and unknown tags mean F5.</summary>
    public static OptiSource OfTag(string? tag) => IsMainTag(tag) ? Mainline : F5;

    /// <summary>The product name for an app-internal tag; null means the build the app installs by default (F5).</summary>
    public static string NameOf(string? tag) => tag is null || IsInstallable(tag) ? OfTag(tag).Name : LegacyNrName;

    /// <summary>The GitHub tag behind an app-internal tag.</summary>
    public static string RawTag(string tag) => IsInstallable(tag) ? tag[..^OfTag(tag).TagSuffix.Length] : tag;
}
