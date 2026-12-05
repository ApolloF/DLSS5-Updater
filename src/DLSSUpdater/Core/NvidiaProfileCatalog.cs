using DLSSUpdater.Scan;

namespace DLSSUpdater.Core;

public enum NvGroup
{
    Dlss,
    FrameGeneration,
    SmoothMotion,
    RtxHdr,
    Sync,
    Other,
}

/// <summary>One value of a driver option: the settings it writes. No writes = "use global" (every id of the option is removed).</summary>
public sealed record NvChoice(string Label, string Description, IReadOnlyList<(uint Id, uint Value)> Writes)
{
    public bool IsInherit => Writes.Count == 0;
}

/// <summary>
/// One option of the per-game NVIDIA driver profile: the DRS setting ids it owns and the values it offers.
/// <see cref="Source"/> says where ids and values were checked.
/// </summary>
public sealed class NvOptionDef(string key, NvGroup group, string label, string hint, string topic, uint[] ids, IReadOnlyList<NvChoice> choices)
{
    public string Key { get; } = key;
    public NvGroup Group { get; } = group;
    public string Label { get; } = label;
    public string Hint { get; } = hint;
    /// <summary>HelpTopics id behind the info button.</summary>
    public string Topic { get; } = topic;
    public uint[] Ids { get; } = ids;
    /// <summary>The values to pick from, without the "use global" entry.</summary>
    public IReadOnlyList<NvChoice> Choices { get; } = choices;
    /// <summary>Game feature the setting acts on; None = applies to every game.</summary>
    public GameFeatures Requires { get; init; }
    /// <summary>Which ids/values were checked against what (file + id), for whoever updates the list next.</summary>
    public string Source { get; init; } = "";
    /// <summary>Writes to this setting have been seen to need administrator rights (research notes); the elevation prompt covers it.</summary>
    public bool MayNeedAdmin { get; init; }

    /// <summary>The choice whose writes all equal the value of each id, or null (custom).</summary>
    public NvChoice? Match(Func<uint, uint?> value) =>
        Choices.FirstOrDefault(c => !c.IsInherit && c.Writes.All(w => value(w.Id) == w.Value));
}

/// <summary>
/// The driver settings the per-game NVIDIA section offers. Every id and value was cross-checked against
/// nvidiaProfileInspector's <c>CustomSettingNames.xml</c> (Orbmu2k/nvidiaProfileInspector master, commit 337087c, 2026-10-13);
/// <c>Reference.xml</c> in the same repo is the source where noted. Ids the file lists without values, or at all unclear
/// ones, are not here (see <see cref="NotOffered"/>).
/// </summary>
public static class NvidiaProfileCatalog
{
    public const uint SrPreset = 0x10E41DF3, RrPreset = 0x10E41DF7, FgPreset = 0x10E41DF1;
    public const uint SrOverride = 0x10E41E01, RrOverride = 0x10E41E02, FgOverride = 0x10E41E03;
    public const uint SrMode = 0x10AFB768, SrRatio = 0x10E41DF5;
    public const uint MfgMode = 0x10308298, MfgFactor = 0x104D6667, MfgDynamicMax = 0x10562D0F, MfgTargetFps = 0x10CF4125;
    public const uint SmoothMotion = 0xB0D384C0, SmoothMotionApis = 0xB0CC0875;
    public const uint RtxHdrAllow = 0x1077A11A, RtxHdrEnable = 0x00DD48FB, RtxHdrDriverFlags = 0x00432F84;
    public const uint VsyncMode = 0x00A879CF, VsyncTear = 0x005A375C;
    public const uint LowLatencyState = 0x0005F543, LowLatencyEnabled = 0x10835000;
    public const uint FrameRateLimit = 0x10835002;
    public const uint Vibrance = 0x00980880, PowerMode = 0x1057EB71;

    /// <summary>
    /// Settings the driver keeps out of its own list (EnumAvailableSettingValues / GetSettingNameFromId report not found), so whether
    /// this driver has them can't be asked. Checked against driver 621.47.
    /// </summary>
    public static readonly IReadOnlySet<uint> Hidden = new HashSet<uint>
    {
        SmoothMotion, SmoothMotionApis, RtxHdrAllow, RtxHdrEnable, RtxHdrDriverFlags, LowLatencyState, LowLatencyEnabled, Vibrance,
    };

    /// <summary>
    /// "Vulkan/OpenGL Present Method" (0 prefer native, 1 prefer layered on DXGI swapchain, 2 auto) and its flags (OGL_DX_PRESENT_DEBUG; 0x000802A5 is
    /// named "Treat DXVK as Native"), CustomSettingNames.xml 0x20D690F8 / 0x20324987. Used for the Lilium HDR build of DXVK, not offered as options.
    /// </summary>
    public const uint PresentMethod = 0x20D690F8, PresentFlags = 0x20324987;
    public const uint PresentLayeredOnDxgi = 1, PresentTreatDxvkAsNative = 0x000802A5;

    public const uint TearStandard = 0x96861077, TearAdaptive = 0x99941284;
    public const uint RecommendedPreset = 0x00FFFFFF, RecommendedFgPreset = 0x00FFFFFE;
    public const uint MaxRefreshRate = 0x01000000;

    /// <summary>Frame Rate Limiter V3 accepts 0 (off) and 20..1000 (CustomSettingNames.xml, 0x10835002).</summary>
    public const int MinFrameRate = 20, MaxFrameRate = 1000;

    /// <summary>Things people ask for that this list leaves out, and why. Shown in the help topic.</summary>
    public static readonly IReadOnlyList<string> NotOffered =
    [
        Loc.T("RTX_HDR_peak_brightness_0x00DD48FC_middle"),
        Loc.T("Smooth_Motion_flip_metering_0xB03A4546_7"),
        Loc.T("Frame_Rate_Limiter_background_NVCPL_variants"),
    ];

    private static NvChoice C(string label, string description, params (uint Id, uint Value)[] writes) => new(label, description, writes);

    /// <summary>A preset choice also turns the override switch on, the way the NVIDIA App stores a preset (a preset without its switch may not take effect).</summary>
    private static NvChoice Preset(uint id, uint overrideId, uint value, string label, string description) => C(label, description, (id, value), (overrideId, 1));

    private static NvChoice Off(uint id, string description) => C(Loc.T("Off"), description, (id, 0));

    /// <summary>"Off" for the DLSS presets: preset 0 together with the override switch off.</summary>
    private static NvChoice Off(uint id, uint overrideId, string description) => C(Loc.T("Off"), description, (id, 0), (overrideId, 0));

    private static NvChoice[] OnOff(uint id, string offDescription, string onDescription) =>
        [C(Loc.T("Off"), offDescription, (id, 0)), C(Loc.T("On"), onDescription, (id, 1))];

    private static NvChoice Fps(uint id, int fps, string description) => C(Loc.F("FPS", fps), description, (id, (uint)fps));

    private static readonly int[] LimiterSteps = [30, 40, 60, 72, 90, 117, 120, 138, 141, 144, 157, 162, 165, 225, 237, 240];
    private static readonly int[] DynamicTargetSteps = [60, 72, 90, 100, 120, 144, 165, 240];
    private static readonly int[] ScaleSteps = [40, 45, 50, 55, 60, 65, 70, 77, 80, 85, 90, 95];

    public static IReadOnlyList<NvOptionDef> Create() =>
    [
        // ---- DLSS overrides. Source: CustomSettingNames.xml 0x10E41DF3 / DF7 / DF1 (preset letters), 0x10E41E01-03 (DLL override), 0x10AFB768 + 0x10E41DF5 (quality level, scaling ratio).
        new("sr-preset", NvGroup.Dlss, Loc.T("DLSS_Super_Resolution_preset"), Loc.T("Force_a_DLSS_SR_model_preset"), "nv-sr-preset", [SrPreset, SrOverride],
        [
            Off(SrPreset, SrOverride, Loc.T("No_SR_preset_forced_for_this")),
            Preset(SrPreset, SrOverride, RecommendedPreset, Loc.T("Recommended"), Loc.T("DLSS_picks_per_quality_mode_K")),
            Preset(SrPreset, SrOverride, 0x0B, "K", Loc.T("Transformer_generation_1_Default_for_DLAA")),
            Preset(SrPreset, SrOverride, 0x0A, "J", Loc.T("Transformer_generation_1_Like_K_with")),
            Preset(SrPreset, SrOverride, 0x0D, "M", Loc.T("Transformer_generation_2_Default_for_Perform")),
            Preset(SrPreset, SrOverride, 0x0C, "L", Loc.T("Transformer_generation_2_Default_for_Ultra")),
        ]) { Requires = GameFeatures.SR, Source = "CustomSettingNames.xml 0x10E41DF3, 0x10E41E01" },
        new("sr-mode", NvGroup.Dlss, Loc.T("DLSS_render_resolution"), Loc.T("Override_the_game_s_DLSS_quality"), "nv-sr-mode", [SrMode, SrRatio],
        [
            C(Loc.T("Game_setting"), Loc.T("Explicitly_let_the_game_choose_value"), (SrMode, 3)),
            C("DLAA", Loc.T("Native_resolution_DLSS_only_as_anti"), (SrMode, 4)),
            C(Loc.T("Quality_67_2"), Loc.T("Renders_at_67_per_axis"), (SrMode, 2)),
            C(Loc.T("Balanced_58_2"), Loc.T("Renders_at_58_per_axis"), (SrMode, 1)),
            C(Loc.T("Performance_50_2"), Loc.T("Renders_at_50_per_axis"), (SrMode, 0)),
            C(Loc.T("Ultra_Performance_33"), Loc.T("Renders_at_33_per_axis"), (SrMode, 5)),
            .. ScaleSteps.Select(p => C(Loc.F("Custom_4", p), p == 77 ? Loc.T("Profile_Inspector_calls_77_Ultra_Quality") : Loc.T("Exact_render_scale_per_axis_driver"), (SrMode, 6), (SrRatio, (uint)p))),
        ]) { Requires = GameFeatures.SR, Source = "CustomSettingNames.xml 0x10AFB768 (Custom = 6), 0x10E41DF5 (ratio = percent, 0x21..0x64)" },
        new("rr-preset", NvGroup.Dlss, Loc.T("DLSS_Ray_Reconstruction_preset"), Loc.T("Force_a_DLSS_RR_model_preset"), "nv-rr-preset", [RrPreset, RrOverride],
        [
            Off(RrPreset, RrOverride, Loc.T("No_RR_preset_forced_for_this")),
            Preset(RrPreset, RrOverride, RecommendedPreset, Loc.T("Recommended"), Loc.T("The_driver_picks_the_preset")),
            Preset(RrPreset, RrOverride, 0x04, "D", Loc.T("Transformer_generation_1")),
            Preset(RrPreset, RrOverride, 0x06, "F", Loc.T("Transformer_generation_2")),
        ]) { Requires = GameFeatures.RR, Source = "CustomSettingNames.xml 0x10E41DF7, 0x10E41E02" },
        new("fg-preset", NvGroup.Dlss, Loc.T("DLSS_Frame_Generation_preset"), Loc.T("Force_a_DLSS_FG_model_for"), "nv-fg-preset", [FgPreset, FgOverride],
        [
            Off(FgPreset, FgOverride, Loc.T("No_FG_preset_forced_for_this")),
            Preset(FgPreset, FgOverride, RecommendedFgPreset, Loc.T("NVIDIA_default"), Loc.T("The_driver_s_recommended_FG_model")),
            Preset(FgPreset, FgOverride, 0x01, "A", Loc.T("Profile_Inspector_Default_Preset")),
            Preset(FgPreset, FgOverride, 0x02, "B", Loc.T("Profile_Inspector_UI_Focus")),
            Preset(FgPreset, FgOverride, 0x03, "C", Loc.T("Performance_mode_a_lighter_FG_model")),
        ]) { Requires = GameFeatures.FG, Source = "CustomSettingNames.xml 0x10E41DF1, 0x10E41E03; C = 0x03, the NVIDIA App's Preset C (Performance Mode, October 2026)" },

        // ---- Multi frame generation. Source: CustomSettingNames.xml 0x10308298, 0x104D6667, 0x10562D0F (driver 595.97+), 0x10CF4125 (driver 595.97+).
        new("mfg-mode", NvGroup.FrameGeneration, Loc.T("Multi_frame_generation_mode"), Loc.T("Force_fixed_or_dynamic_multi_frame"), "nv-mfg-mode", [MfgMode],
        [
            Off(MfgMode, Loc.T("No_mode_forced_stored_as_0")),
            C(Loc.T("Fixed"), Loc.T("Uses_the_fixed_generation_factor_below"), (MfgMode, 2)),
            C(Loc.T("Dynamic"), Loc.T("Uses_the_dynamic_maximum_and_target"), (MfgMode, 4)),
        ]) { Requires = GameFeatures.FG, Source = "CustomSettingNames.xml 0x10308298" },
        new("mfg-factor", NvGroup.FrameGeneration, Loc.T("Fixed_generation_factor"), Loc.T("Frames_shown_per_rendered_frame_in"), "nv-mfg", [MfgFactor],
        [
            C(Loc.T("Game_setting"), Loc.T("Explicitly_use_the_game_s_own"), (MfgFactor, 0)),
            .. Enumerable.Range(2, 5).Select(n => C($"{n}x", Loc.F("generated_frame_per_rendered_frame_x", n - 1, (n == 2 ? "" : "s"), n), (MfgFactor, (uint)(n - 1)))),
        ]) { Requires = GameFeatures.FG, Source = "CustomSettingNames.xml 0x104D6667 (1 = 2x .. 5 = 6x)" },
        new("mfg-dynamic-max", NvGroup.FrameGeneration, Loc.T("Dynamic_maximum"), Loc.T("Highest_multiplier_dynamic_mode_may_use"), "nv-mfg-dynamic", [MfgDynamicMax],
            [.. Enumerable.Range(2, 5).Select(n => C(Loc.F("Up_to_x", n), Loc.T("Needs_driver_595_97_or_newer"), (MfgDynamicMax, (uint)(n - 1))))])
            { Requires = GameFeatures.FG, Source = "CustomSettingNames.xml 0x10562D0F" },
        new("mfg-dynamic-fps", NvGroup.FrameGeneration, Loc.T("Dynamic_target_frame_rate"), Loc.T("Output_frame_rate_dynamic_mode_aims"), "nv-mfg-dynamic-fps", [MfgTargetFps],
        [
            C(Loc.T("Max_refresh_rate"), Loc.T("Aim_for_the_display_s_refresh"), (MfgTargetFps, MaxRefreshRate)),
            .. DynamicTargetSteps.Select(f => Fps(MfgTargetFps, f, Loc.T("Needs_driver_595_97_or_newer"))),
        ]) { Requires = GameFeatures.FG, Source = "CustomSettingNames.xml 0x10CF4125 (0x01000000 = max refresh, otherwise fps from 60)" },

        // ---- Smooth Motion. Source: CustomSettingNames.xml 0xB0D384C0 (driver 571.86+), 0xB0CC0875 (bitfield 1 DX12, 2 DX11, 4 Vulkan).
        new("smooth-motion", NvGroup.SmoothMotion, Loc.T("Smooth_Motion"), Loc.T("Driver_frame_generation_for_games_without"), "nv-smooth-motion", [SmoothMotion],
            OnOff(SmoothMotion, Loc.T("Off_for_this_game"), Loc.T("The_driver_interpolates_frames_RTX_40")))
            { MayNeedAdmin = true, Source = "CustomSettingNames.xml 0xB0D384C0" },
        new("smooth-motion-apis", NvGroup.SmoothMotion, Loc.T("Smooth_Motion_graphics_APIs"), Loc.T("Which_graphics_APIs_Smooth_Motion_may"), "nv-smooth-motion-apis", [SmoothMotionApis],
        [
            C(Loc.T("DX12_DX11"), Loc.T("Not_Vulkan_Use_this_for_Vulkan"), (SmoothMotionApis, 3)),
            C(Loc.T("All_DX12_DX11_Vulkan"), Loc.T("The_driver_default"), (SmoothMotionApis, 7)),
            C(Loc.T("DX12_only"), "", (SmoothMotionApis, 1)),
            C(Loc.T("DX11_only"), "", (SmoothMotionApis, 2)),
            C(Loc.T("Vulkan_only"), "", (SmoothMotionApis, 4)),
            C(Loc.T("None_2"), Loc.T("Smooth_Motion_acts_on_no_API"), (SmoothMotionApis, 0)),
        ]) { MayNeedAdmin = true, Source = "CustomSettingNames.xml 0xB0CC0875" },

        // ---- RTX HDR. Source: Reference.xml 0x1077A11A (RTX HDR Allow); CustomSettingNames.xml 0x00DD48FB (enable), 0x00432F84 (driver flags).
        new("rtx-hdr-allow", NvGroup.RtxHdr, Loc.T("RTX_HDR_allowed"), Loc.T("Whether_the_profile_may_use_RTX"), "nv-rtx-hdr-allow", [RtxHdrAllow],
        [
            C(Loc.T("Disallow"), Loc.T("RTX_HDR_can_t_be_turned"), (RtxHdrAllow, 0)),
            C(Loc.T("Allow"), Loc.T("RTX_HDR_may_be_turned_on"), (RtxHdrAllow, 1)),
        ]) { Source = "Reference.xml 0x1077A11A" },
        new("rtx-hdr", NvGroup.RtxHdr, Loc.T("RTX_HDR"), Loc.T("AI_SDR_to_HDR_conversion_by"), "nv-rtx-hdr", [RtxHdrEnable],
            OnOff(RtxHdrEnable, Loc.T("Off_for_this_game"), Loc.T("Converts_SDR_to_HDR_Needs_Windows")))
            { Source = "CustomSettingNames.xml 0x00DD48FB" },
        new("rtx-hdr-debanding", NvGroup.RtxHdr, Loc.T("RTX_HDR_debanding"), Loc.T("Driver_flags_HDR_applied_by_the"), "nv-rtx-hdr-debanding", [RtxHdrDriverFlags],
        [
            C(Loc.T("Off"), Loc.T("No_driver_flags_0x00_the_NVIDIA"), (RtxHdrDriverFlags, 0x00)),
            C(Loc.T("No_debanding"), Loc.T("HDR_applied_via_the_driver_0x06"), (RtxHdrDriverFlags, 0x06)),
            C(Loc.T("Medium_debanding"), Loc.T("HDR_applied_via_the_driver_0x0A"), (RtxHdrDriverFlags, 0x0A)),
            C(Loc.T("Very_high_debanding"), Loc.T("HDR_applied_via_the_driver_0x02"), (RtxHdrDriverFlags, 0x02)),
        ]) { Source = "CustomSettingNames.xml 0x00432F84 (the 0x03 indicator and 0x23 debug values are left out)" },

        // ---- Sync and latency. Source: CustomSettingNames.xml 0x00A879CF + 0x005A375C (VSync), 0x0005F543 + 0x10835000 (low latency), 0x10835002 (limiter V3, driver 441.87+).
        new("vsync", NvGroup.Sync, Loc.T("Vertical_sync"), Loc.T("Driver_VSync_override_same_choices_as"), "nv-vsync", [VsyncMode, VsyncTear],
        [
            C(Loc.T("Use_the_3D_application_setting"), Loc.T("The_game_decides"), (VsyncMode, 0x60925292), (VsyncTear, TearStandard)),
            C(Loc.T("Off"), Loc.T("Force_off_Lowest_latency_tearing_without"), (VsyncMode, 0x08416747), (VsyncTear, TearStandard)),
            C(Loc.T("On"), Loc.T("Force_on_The_usual_choice_with"), (VsyncMode, 0x47814940), (VsyncTear, TearStandard)),
            C(Loc.T("Fast"), Loc.T("Fast_Sync_no_tearing_above_refresh"), (VsyncMode, 0x18888888), (VsyncTear, TearStandard)),
            C(Loc.T("Adaptive"), Loc.T("VSync_on_at_refresh_rate_off"), (VsyncMode, 0x47814940), (VsyncTear, TearAdaptive)),
            C(Loc.T("Adaptive_half_refresh_rate"), Loc.T("Adaptive_at_half_the_refresh_rate"), (VsyncMode, 0x32610244), (VsyncTear, TearAdaptive)),
            C(Loc.T("1_2_refresh_rate"), Loc.T("One_frame_per_two_refreshes"), (VsyncMode, 0x32610244), (VsyncTear, TearStandard)),
            C(Loc.T("1_3_refresh_rate"), Loc.T("One_frame_per_three_refreshes"), (VsyncMode, 0x71271021), (VsyncTear, TearStandard)),
            C(Loc.T("1_4_refresh_rate"), Loc.T("One_frame_per_four_refreshes"), (VsyncMode, 0x13245256), (VsyncTear, TearStandard)),
        ]) { Source = "CustomSettingNames.xml 0x00A879CF, 0x005A375C" },
        new("low-latency", NvGroup.Sync, Loc.T("Low_latency_mode"), Loc.T("Driver_low_latency_mode_Control_Panel"), "nv-low-latency", [LowLatencyState, LowLatencyEnabled],
        [
            C(Loc.T("Off"), Loc.T("Both_low_latency_settings_off"), (LowLatencyState, 0), (LowLatencyEnabled, 0)),
            C(Loc.T("On"), Loc.T("Control_Panel_state_On_the_Ultra"), (LowLatencyState, 1), (LowLatencyEnabled, 0)),
            C(Loc.T("Ultra"), Loc.T("Control_Panel_state_Ultra_the_Ultra"), (LowLatencyState, 2), (LowLatencyEnabled, 1)),
        ]) { MayNeedAdmin = true, Source = "CustomSettingNames.xml 0x0005F543, 0x10835000" },
        new("frame-limit", NvGroup.Sync, Loc.T("Max_frame_rate"), Loc.T("Driver_FPS_limiter_Frame_Rate_Limiter_2"), "nv-fps", [FrameRateLimit],
        [
            C(Loc.T("Off"), Loc.T("No_limit_for_this_game"), (FrameRateLimit, 0)),
            .. LimiterSteps.Select(f => Fps(FrameRateLimit, f, f is 117 or 138 or 141 or 157 or 162 or 225 or 237
                ? Loc.T("A_few_FPS_under_a_common") : Loc.F("Cap_at_FPS", f))),
        ]) { Source = "CustomSettingNames.xml 0x10835002 (0 = off, 20..1000)" },

        // ---- Not in the lists above, kept from the earlier version of the tab. Source: CustomSettingNames.xml 0x00980880, 0x1057EB71.
        new("vibrance", NvGroup.Other, Loc.T("RTX_Dynamic_Vibrance"), Loc.T("AI_colour_and_saturation_boost_for"), "nv-vibrance", [Vibrance],
            OnOff(Vibrance, Loc.T("Off_for_this_game"), Loc.T("Adds_vibrance_clarity_to_SDR_output"))) { Source = "CustomSettingNames.xml 0x00980880" },
        new("power", NvGroup.Other, Loc.T("Power_management"), Loc.T("GPU_clock_behaviour"), "nv-power", [PowerMode],
        [
            C(Loc.T("Optimal_power"), Loc.T("Clocks_drop_when_the_frame_is"), (PowerMode, 5)),
            C(Loc.T("Adaptive"), Loc.T("Clocks_follow_load"), (PowerMode, 0)),
            C(Loc.T("Prefer_max_performance"), Loc.T("Holds_high_clocks_fewer_stutters_from"), (PowerMode, 1)),
        ]) { Source = "CustomSettingNames.xml 0x1057EB71" },
    ];
}
