using System.Collections.ObjectModel;
using System.Globalization;
using DLSSUpdater.Core;

namespace DLSSUpdater.ViewModels;

public static partial class SettingsOptions
{
    public static IniOptionViewModel[] Uplift(ObservableCollection<IniOverride> rs)
    {
        IniOptionViewModel Choices(string label, string hint, string key, params OptionChoice[] choices)
        {
            var value = UpliftConfig.Defaults[key];
            var def = choices.First(c => IniOptionViewModel.Same(c.Value, value));
            return new IniOptionViewModel(label, hint, UpliftConfig.Section, key, rs,
                [new(Loc.F("Default_3", def.Label), value, def.Description), .. choices, new(Loc.T("Leave_game_setting"), null)]).About("uplift");
        }
        IniOptionViewModel Enum(string label, string hint, string key, params string[] labels) =>
            Choices(label, hint, key, labels.Select((name, i) => new OptionChoice(name, i.ToString(CultureInfo.InvariantCulture))).ToArray());
        IniOptionViewModel Bool(string label, string hint, string key) => Enum(label, hint, key, Loc.T("Off"), Loc.T("On"));
        IniOptionViewModel Number(string label, string hint, string key, params double[] values) =>
            Choices(label, hint, key, values.Select(v => new OptionChoice(v.ToString(CultureInfo.InvariantCulture), v.ToString(CultureInfo.InvariantCulture))).ToArray());
        double[] Unit() => Enumerable.Range(0, 11).Select(i => i / 10d).ToArray();
        return
        [
            Bool(Loc.T("Start_enabled"), Loc.T("2_0_0_Off_every_game"), "StartEnabled"),
            Number(Loc.T("Enable_hotkey"), Loc.T("Virtual_key_code_0_255_0"), "EnableKey", Enumerable.Range(0, 256).Select(i => (double)i).ToArray()),
            Number(Loc.T("Intensity"), Loc.T("NR_strength_0_10_the_overlay"), "Intensity", [.. Unit(), 2, 3, 4, 5, 6, 7, 8, 9, 10]),
            Enum(Loc.T("Style"), Loc.T("NR_style_A_B_or_C"), "Style", Loc.T("Style_A"), Loc.T("Style_B"), Loc.T("Style_C")),
            Enum(Loc.T("Network_preset"), Loc.T("Preset_B_Small_FP8_needs_NR"), "Preset", Loc.T("Runtime_default"), Loc.T("A_Legacy"), Loc.T("B_Small_FP8")),
            Number(Loc.T("Pass_count"), Loc.T("Number_of_NR_passes_1_10"), "PassCount", Enumerable.Range(1, 10).Select(i => (double)i).ToArray()),
            Enum(Loc.T("Model_resolution"), Loc.T("Resolution_at_which_NR_runs_Custom"), "ResolutionMode", Loc.T("Full"), Loc.T("Quality_67"), Loc.T("Balanced_58"), Loc.T("Performance_50"), Loc.T("Match_game"), Loc.T("Custom_3")),
            Number(Loc.T("Resolution_scale"), Loc.T("Custom_model_resolution_25_100"), "ResolutionScale", Enumerable.Range(25, 76).Select(i => (double)i).ToArray()),
            Enum(Loc.T("NR_stage"), Loc.T("Auto_chooses_the_NR_stage_After"), "Source", Loc.T("Auto"), Loc.T("After_DLSS"), Loc.T("Present")),
            Bool(Loc.T("Before_upscaling"), Loc.T("Run_NR_before_upscaling_experimental"), "PreUpscale"),
            Bool(Loc.T("Keep_faces"), Loc.T("Preserve_faces_costs_one_extra_NR"), "KeepFaces"),
            Number(Loc.T("Face_protection"), Loc.T("Face_protection_strength_0_1"), "FaceProtection", Unit()),
            Number(Loc.T("Lighting_scale"), Loc.T("Lighting_scale_as_a_percentage_of"), "LightingScale", 0.5, 1, 1.5, 2, 2.5, 3, 4, 5, 7.5, 10),
            Bool(Loc.T("Character_mask"), Loc.T("Enable_the_automatic_character_mask"), "AutoMask"),
            Number(Loc.T("Structure"), Loc.T("Local_structure_strength_0_1"), "LocalStructure", Unit()),
            Number(Loc.T("Tone"), Loc.T("Local_tone_strength_0_1"), "LocalTone", Unit()),
            Number(Loc.T("Skin_structure"), Loc.T("Skin_structure_strength_0_1_1"), "SkinStructure", [-1, .. Unit()]),
            Enum(Loc.T("UI_correction"), Loc.T("Auto_disable_or_enable_UI_correction"), "UICorrection", Loc.T("Auto"), Loc.T("Off"), Loc.T("On")),
            Bool(Loc.T("Hide_HUD_less_image"), Loc.T("Opt_hide_hudless_hint"), "HideHudless"),
            Enum(Loc.T("Motion_vectors"), Loc.T("Motion_vector_source_for_NR"), "MotionVectors", Loc.T("Auto"), "DLSS", Loc.T("Launchpad"), Loc.T("None_2"), Loc.T("Lumenite")),
            Enum(Loc.T("Upsampling"), Loc.T("Classic_or_edge_aware_upsampling"), "Upsampling", Loc.T("Classic"), Loc.T("Edge_aware")),
            Bool(Loc.T("Present_with_frame_generation"), Loc.T("Runs_NR_on_generated_frames_too"), "PresentWithFrameGen"),
            Bool(Loc.T("Cross_queue_passes"), Loc.T("Experimental_64_bit_DX12_only_a"), "AllowCrossQueuePasses"),
            Enum(Loc.T("Input_encoding"), Loc.T("Auto_detects_the_input_encoding_other"), "Encoding", Loc.T("Auto"), Loc.T("Linear_BT_709"), "sRGB", Loc.T("BT_2100_PQ"), "scRGB", "scRGB-nl"),
            Number(Loc.T("Diffuse_white"), Loc.T("0_automatic_otherwise_48_500_nits"), "DiffuseWhiteNits", 0, 48, 80, 100, 150, 200, 250, 300, 400, 500),
            Enum(Loc.T("Input_exposure"), Loc.T("Exposure_source_Auto_combines_the_game"), "InputExposure", Loc.T("Auto"), Loc.T("Game"), Loc.T("Metered"), Loc.T("Manual")),
            Enum(Loc.T("Auto_exposure_mode"), Loc.T("Blend_or_switch_exposure_sources_used"), "AutoExposureMode", Loc.T("Blend"), Loc.T("Switch")),
            Number(Loc.T("Auto_exposure_blend"), Loc.T("0_game_exposure_1_Uplift_meter"), "AutoExposureBlend", Unit()),
            Enum(Loc.T("Exposure_adaptation"), Loc.T("Off_or_smooth_exposure_adaptation"), "ExposureAdapt", Loc.T("Off"), Loc.T("Smooth")),
            Enum(Loc.T("VRAM_check"), Loc.T("VRAM_budget_check_policy"), "VramCheck", Loc.T("Careful"), Loc.T("Relaxed"), Loc.T("Off")),
            Number(Loc.T("Grace_period"), Loc.T("Grace_period_in_seconds_0_60"), "GraceSeconds", Enumerable.Range(0, 61).Select(i => (double)i).ToArray()),
            Enum(Loc.T("NGX_hooks"), Loc.T("Off_is_safe_mode_Present_only"), "NgxHooks", Loc.T("Auto"), Loc.T("Off")),
            Enum(Loc.T("Foreign_NR"), Loc.T("Yield_stands_down_for_a_foreign"), "ForeignNr", Loc.T("Yield"), Loc.T("Observe")),
            Enum(Loc.T("Vulkan_NR"), Loc.T("Native_Direct3D_12_or_a_separate"), "VulkanNr", Loc.T("Native"), Loc.T("Direct3D_12"), Loc.T("Helper")),
            Bool(Loc.T("Use_D3D9Ex"), Loc.T("From_next_start_exclusive_fullscreen_becomes"), "UseD3D9Ex"),
            Bool(Loc.T("NVIDIA_indicator"), Loc.T("Show_NVIDIA_s_indicator_from_the"), "ShowNvIndicator"),
            Enum(Loc.T("Log_level"), Loc.T("Amount_of_information_written_to_the"), "LogLevel", Loc.T("Error"), Loc.T("Warning"), Loc.T("Info"), Loc.T("Debug")),
            Enum(Loc.T("Mask_blend_mode"), Loc.T("NR_310_9_16_only_The"), "MaskBlendMode", Loc.T("0_undocumented"), Loc.T("1_undocumented"), Loc.T("2_undocumented"), Loc.T("3_undocumented")),
        ];
    }
}
