using DLSSUpdater.Scan;

namespace DLSSUpdater.Core;

/// <summary>
/// The ways the app can improve upscaling, frame generation or neural rendering (NR) in a game. Letters in the comments are the
/// method letters of docs/advisor.md "Methods".
/// </summary>
public enum Method
{
    /// <summary>A: newer DLSS files in a game that ships them.</summary>
    DlssUpdate,
    /// <summary>B: an NR add-on loaded through ReShade (ShortFuse and Lecram on the game's own DLSS, GITC Uplift with or without it).</summary>
    NeuralAddon,
    /// <summary>F: OptiScaler F5, OptiScaler's NR build.</summary>
    OptiScalerNr,
    /// <summary>E: OptiScaler without NR (FSR, XeSS, frame generation).</summary>
    OptiScaler,
    /// <summary>H: MFG Unlock.</summary>
    MfgUnlock,
    /// <summary>I: NVIDIA's driver frame generation.</summary>
    SmoothMotion,
    /// <summary>G, not in the app yet: a third-party upscaler mod for this game (REFramework PDUpscaler, ...).</summary>
    UpscalerMod,
    /// <summary>G: a Luma framework mod, installed from the Luma section of the game page (never picked for you, and not to be stacked with a RenoDX HDR mod).</summary>
    Luma,
    /// <summary>J, not in the app yet: a standalone all-in-one add-on.</summary>
    AioAddon,
    /// <summary>Row 15: the game's RenoDX HDR mod, installed from the HDR section of the game page (not a component of the methods).</summary>
    RenoDxHdr,
    /// <summary>Advice only: DXVK (Direct3D 8 to 11 over Vulkan), with the Lilium HDR fork for an HDR output the game lacks. Installed from the DXVK section of the game page.</summary>
    Dxvk,
    /// <summary>Advice only, offered once the user has imported HSF: Capt-Hunter's frame generation add-on for a game without its own DLSS-G. Installed from the HSF section of the game page.</summary>
    Hsf,
}

public enum Availability
{
    /// <summary>Everything it needs is there or downloads by itself.</summary>
    Available,
    /// <summary>Possible, after the user does what <see cref="MethodOption.Needs"/> lists.</summary>
    NeedsSetup,
    /// <summary>Not for this game or this PC; the reason says why.</summary>
    NotPossible,
    /// <summary>A real method the app doesn't install yet.</summary>
    Coming,
}

/// <param name="Components">Component ids (<see cref="ComponentRegistry"/>) the method installs; the game page turns them on.</param>
/// <param name="Needs">What is missing before it can work (an import, a manual step).</param>
/// <param name="Mode">The install mode the components need; null when it doesn't matter.</param>
/// <param name="Unverified">The research marks something this advice rests on as unverified; the reason says what.</param>
public sealed record MethodOption(Method Method, string Title, Availability Availability, string Reason,
    IReadOnlyList<string> Components, IReadOnlyList<string> Needs, InstallMode? Mode, bool Unverified)
{
    /// <summary>Set when the method adds files to a game that is risky to add them to (anti-cheat, Store install): installing asks for a confirmation and auto never picks it.</summary>
    public string? Warning { get; init; }
    /// <summary>The neural route this method leaves in the game (null when it adds none); the advisor checks it against the routes already there.</summary>
    public NrAddon? Route { get; init; }
    /// <summary>One plain line on what the method does for the player (the method's own, unless a route says it better); the longer <see cref="Reason"/> is the detail.</summary>
    public string Summary { get; init; } = MethodAdvisor.SummaryOf(Method);
    /// <summary>An add-on that goes on top of whichever method is picked (<see cref="MethodAdvisor.IsAddOn"/>), not a method of its own.</summary>
    public bool IsAddOn => MethodAdvisor.IsAddOn(Method);
    /// <summary>True when the game page can select this method's components.</summary>
    public bool Selectable => (Availability is Availability.Available or Availability.NeedsSetup) && Components.Count > 0;
}

/// <summary>
/// Ranked methods for one game. <see cref="Rows"/> are the decision-table rows (docs/advisor.md) that applied, the
/// shape first and the additive ones (15, 17, 18) after; <see cref="Blocked"/> is set when nothing may be added to the game.
/// </summary>
public sealed record MethodAdvice(IReadOnlyList<MethodOption> Methods, IReadOnlyList<int> Rows, string? Blocked)
{
    /// <summary>Shown above the methods when adding files to this game is risky; each such method also carries it as its <see cref="MethodOption.Warning"/>.</summary>
    public string? Caution { get; init; }
    /// <summary>
    /// The method to recommend: the first the game page can select without a warning. <see cref="MethodAdvisor.Advise"/> ranks
    /// Available before NeedsSetup, so a method that needs setup is only recommended when nothing available fits. A method that
    /// clashes with a neural route already in the game carries a warning, so it is never recommended; null when nothing qualifies.
    /// Add-ons (MFG Unlock) are never the recommendation: they go on top of the method.
    /// </summary>
    public MethodOption? Top => Methods.FirstOrDefault(m => !m.IsAddOn && m.Selectable && m.Warning is null);
    /// <summary>The methods the game page offers as exclusive choices: everything but the add-ons.</summary>
    public IEnumerable<MethodOption> Choices => Methods.Where(m => !m.IsAddOn);
    /// <summary>The add-ons the game page offers on top of whichever method is picked.</summary>
    public IEnumerable<MethodOption> AddOns => Methods.Where(m => m.IsAddOn);
    public IEnumerable<MethodOption> Possible => Methods.Where(m => m.Availability is Availability.Available or Availability.NeedsSetup);
    public IEnumerable<MethodOption> Unavailable => Methods.Where(m => m.Availability is Availability.NotPossible or Availability.Coming);
}

/// <summary>Everything the advisor looks at. Defaults are the plain case: nothing imported, nothing installed.</summary>
public sealed record AdvisorInput(GameInfo Game, GpuInfo Gpu)
{
    /// <summary>The game ships its own DLSS (files of ours don't count, see <see cref="Installer.HasNativeDlss"/>); null = read the game's files.</summary>
    public bool? NativeDlss { get; init; }
    /// <summary>A Microsoft Store / Xbox install whose folder is protected (<see cref="MethodAdvisor.IsProtectedStoreInstall"/>).</summary>
    public bool ProtectedInstall { get; init; }
    /// <summary>A Store / Xbox install whose folder the app can write to: allowed after a confirmation (<see cref="MethodAdvisor.IsStoreInstall"/>).</summary>
    public bool StoreInstall { get; init; }
    public CatalogOptiGame? OptiCompat { get; init; }
    public bool HudfixIncompatible { get; init; }
    /// <summary>The game's entry on RenoDX's list, when the catalog has one.</summary>
    public CatalogMod? RenoDxMod { get; init; }
    /// <summary>What Luma would install in the game (the catalog's mod or the generic Unreal one); null or not offered = the Luma catalog has nothing for it.</summary>
    public LumaChoice? Luma { get; init; }
    /// <summary>Component ids with a build in the app's library that the user imported: the NR runtime and the NR add-ons.</summary>
    public IReadOnlySet<string> Imported { get; init; } = new HashSet<string>();
    /// <summary>The Lecram build the game would use (its own pick, else the default); null when the library has none.</summary>
    public LecramBuildInfo? Lecram { get; init; }
    /// <summary>The neural routes already in the game (<see cref="NrAddons.PresentIn"/>).</summary>
    public IReadOnlyList<NrAddon> InstalledRoutes { get; init; } = [];
}

/// <summary>
/// Which methods fit a game, best first, with the reason in one line. Pure: the caller reads the game, the GPU, the catalog and the
/// library and passes them in. The rules are the decision table of docs/advisor.md (20 rows), whose
/// numbers <see cref="MethodAdvice.Rows"/> reports.
/// </summary>
public static class MethodAdvisor
{
    /// <summary>
    /// MFG Unlock adds frame generation next to the upscaler or NR route, and the installer combines it with every mode
    /// (OptiScaler + MFG, ReShade + Lecram + MFG, ...), so picking a method never takes it out. Next to OptiScaler it needs the
    /// ReShade row (<see cref="ComponentTable.Follow"/>).
    /// </summary>
    public static bool IsAddOn(Method m) => m == Method.MfgUnlock;

    /// <summary>What NR on a game without DLSS costs: the add-on runs on the finished image, so there is no upscaling.</summary>
    public static string NoDlssCaveat => Loc.T("No_upscaling_so_no_FPS_gain");

    public static string TitleOf(Method m) => m switch
    {
        Method.DlssUpdate => Loc.T("Update_the_DLSS_files"),
        Method.NeuralAddon => Loc.T("Neural_rendering_add_on"),
        Method.OptiScalerNr => Loc.T("OptiScaler_with_neural_rendering"),
        Method.OptiScaler => Loc.T("OptiScaler_FSR_XeSS_frame_generation"),
        Method.MfgUnlock => Loc.T("MFG_Unlock_2"),
        Method.SmoothMotion => Loc.T("NVIDIA_Smooth_Motion"),
        Method.UpscalerMod => Loc.T("Upscaler_mod_for_this_game"),
        Method.Luma => Loc.T("Luma_framework_mod"),
        Method.AioAddon => Loc.T("All_in_one_add_on"),
        Method.Dxvk => Loc.T("DXVK_Vulkan_translation_Lilium_HDR"),
        Method.Hsf => Loc.T("HSF_frame_generation_preview"),
        _ => Loc.T("RenoDX_HDR_mod"),
    };

    /// <summary>What a method does for the player, in one line (the row's headline; <see cref="MethodOption.Reason"/> has the detail).</summary>
    public static string SummaryOf(Method m) => m switch
    {
        Method.DlssUpdate => Loc.T("Replaces_the_game_s_DLSS_files"),
        Method.NeuralAddon => Loc.T("Adds_neural_rendering_through_a_ReShade"),
        Method.OptiScalerNr => Loc.T("OptiScaler_replaces_the_game_s_upscaler"),
        Method.OptiScaler => Loc.T("OptiScaler_replaces_the_game_s_upscaler_2"),
        Method.MfgUnlock => Loc.T("Adds_a_mod_that_turns_on"),
        Method.SmoothMotion => Loc.T("Turns_on_NVIDIA_s_driver_frame"),
        Method.UpscalerMod => Loc.T("A_community_mod_that_gives_this"),
        Method.Luma => Loc.T("Installs_this_game_s_Luma_mod"),
        Method.AioAddon => Loc.T("One_add_on_for_neural_rendering"),
        Method.Dxvk => Loc.T("Runs_an_older_Direct3D_game_on"),
        Method.Hsf => Loc.T("Feeds_NVIDIA_DLSS_frame_generation_into"),
        _ => Loc.T("Installs_this_game_s_RenoDX_mod"),
    };

    /// <summary>
    /// A Store / Xbox layout: under WindowsApps, or a MicrosoftGame.config game whose exe could not be read.
    /// </summary>
    public static bool IsStoreInstall(GameInfo game, Func<string, bool>? fileExists = null)
    {
        fileExists ??= File.Exists;
        if (game.Root.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase)) return true;
        return game.Effective.Bits == 0 && game.Exes.Count > 0 && fileExists(Path.Combine(game.Root, "MicrosoftGame.config"));
    }

    /// <summary>A Store install whose folder the app can't write to (a probe file fails): nothing can be added, whatever the user confirms.</summary>
    public static bool IsProtectedStoreInstall(GameInfo game, Func<string, bool>? fileExists = null, Func<string, bool>? canWrite = null) =>
        IsStoreInstall(game, fileExists) && !(canWrite ?? FolderWritable)(game.Root);

    /// <summary>Creates and deletes a probe file in <paramref name="dir"/>.</summary>
    public static bool FolderWritable(string dir)
    {
        try
        {
            var probe = Path.Combine(dir, ".dlssu-probe-" + Guid.NewGuid().ToString("N")[..8]);
            File.WriteAllBytes(probe, []);
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }

    public static string StoreCaution => Loc.T("Microsoft_Store_install_Store_updates_can");

    public static string AntiCheatCaution(string ac) =>
        Loc.F("anti_cheat_found_injecting_files_into", ac);

    public static MethodAdvice Advise(AdvisorInput input)
    {
        var game = input.Game;
        // Row 20: the folder is locked, so nothing can be added whatever the user says.
        if (input.ProtectedInstall)
            return Blocked(20, Loc.T("Microsoft_Store_install_the_game_folder"));

        // Row 19: a GPU without tensor cores or from another vendor.
        MethodAdvice advice;
        if (!input.Gpu.MayRunNvidiaMethods)
            advice = NonNvidia(input);
        else
        {
            var ctx = new Ctx(input);
            var rows = new List<int>();
            var methods = new List<MethodOption>();
            Shape(ctx, rows, methods);
            AddLecramWithoutDlss(ctx, methods);
            AddExtras(ctx, rows, methods);
            advice = new MethodAdvice(Rank(methods), rows, null);
        }

        // Row 20, the risky kind: adding files stays possible, after a confirmation; auto never picks it.
        var caution = string.Join(" ", new[] { game.AntiCheat is { } ac ? AntiCheatCaution(ac) : null, input.StoreInstall ? StoreCaution : null }.Where(x => x is not null));
        if (caution.Length == 0) return advice;
        return advice with
        {
            Methods = [.. advice.Methods.Select(m => m.Selectable ? m with { Warning = caution } : m)],
            Rows = [.. advice.Rows.Append(20).Distinct()],
            Caution = caution,
        };
    }

    private static MethodAdvice Blocked(int row, string reason) => new([], [row], reason);

    // ---------- row 19 ----------

    private static MethodAdvice NonNvidia(AdvisorInput input)
    {
        var gpu = input.Gpu;
        var why = gpu.IsNvidia
            ? Loc.F("has_no_RTX_tensor_cores", gpu.Name)
            : Loc.F("isn_t_an_NVIDIA_RTX_card", gpu.Label);
        var ctx = new Ctx(input);
        var methods = new List<MethodOption>
        {
            Opti(ctx, gpu.IsNvidia
                ? Loc.T("Upscaling_swap_to_FSR_or_XeSS")
                : Loc.T("FSR_or_XeSS_inputs_and_frame")),
        };
        foreach (var m in new[] { Method.DlssUpdate, Method.NeuralAddon, Method.OptiScalerNr, Method.MfgUnlock, Method.SmoothMotion })
            methods.Add(Opt(m, Availability.NotPossible, Loc.F("Needs_an_NVIDIA_RTX_card", why)));
        var rows = new List<int> { 19 };
        AddExtras(ctx, rows, methods);
        return new MethodAdvice(Rank(methods), rows, null);
    }

    // ---------- the shape rows ----------

    private sealed class Ctx(AdvisorInput input)
    {
        public AdvisorInput In { get; } = input;
        public GameInfo Game => In.Game;
        public GameTech Tech => In.Game.Effective;
        public GpuInfo Gpu => In.Gpu;
        public bool Native => In.NativeDlss ?? Game.Features.HasFlag(GameFeatures.SR);
        public GraphicsApis Api => Tech.PrimaryApi;
        public bool ApiKnown => Tech.Apis != GraphicsApis.None;
        public bool Is32 => Tech.Is32Bit;
        public bool Has(string id) => In.Imported.Contains(id);
        public bool HasFg => Game.Features.HasFlag(GameFeatures.FG);
    }

    private static void Shape(Ctx c, List<int> rows, List<MethodOption> list)
    {
        var tech = c.Tech;
        var plugin = tech.Upscalers.HasFlag(UpscalerSignals.DlssPlugin) || tech.Upscalers.HasFlag(UpscalerSignals.StreamlinePlugin);

        // Row 8: RE Engine needs REFramework before anything that loads as a proxy dll.
        if (tech.Engine == GameEngine.REEngine && !c.Is32)
        {
            rows.Add(8);
            var refw = Loc.T("REFramework_dinput8_dll_installed_first_or");
            if (c.Native)
            {
                list.Add(DlssUpdate(c, Loc.T("Newest_DLSS_files_Resident_Evil_4")));
                list.AddRange(Neural(c, Loc.T("NR_on_the_game_s_own"), refw));
                list.Add(OptiNr(c, Loc.T("OptiScaler_s_NR_build_on_the")));
            }
            else
            {
                list.Add(Opt(Method.UpscalerMod, Availability.Coming, Loc.T("RE_Engine_games_without_DLSS_get")));
                list.Add(Opti(c, Loc.T("Swaps_the_upscaler_PDUpscaler_adds_for")));
            }
            return;
        }

        if (c.Native || (tech.IsUnreal && plugin))
        {
            NativeRows(c, rows, list, viaPlugin: !c.Native);
            return;
        }

        // Rows 10, 14, 12, 13, 11: the graphics API decides before the engine.
        var api = c.Api;
        if (api is GraphicsApis.Dx9 or GraphicsApis.Dx8)
        {
            rows.Add(10);
            list.Add(api == GraphicsApis.Dx9
                ? NoDlssNeural(c, Loc.T("Direct3D_9_GITC_Uplift_runs_NR"))
                : NoDlssNeural(c, Loc.T("Direct3D_8_runs_through_ReShade_s"), unverifiedWhy: Loc.T("GITC_Uplift_s_docs_don_t")));
            if (LumaOffered(c) is { } luma) list.Add(luma);
            return;
        }
        if (api == GraphicsApis.Dx10)
        {
            rows.Add(14);
            list.Add(NoDlssNeural(c, Loc.T("Direct3D_10_game_without_DLSS"), unverifiedWhy: Loc.T("GITC_Uplift_s_docs_don_t_2")));
            return;
        }
        if (api == GraphicsApis.OpenGL)
        {
            rows.Add(12);
            list.Add(NoDlssNeural(c, Loc.T("OpenGL_needs_ReShade_6_8_or")));
            return;
        }
        if (api == GraphicsApis.Vulkan)
        {
            rows.Add(13);
            list.Add(NoDlssNeural(c, Loc.T("Vulkan_ReShade_loads_through_its_Vulkan"),
                Loc.T("ReShade_s_Vulkan_layer_installed_Settings")));
            return;
        }
        if (c.Is32)
        {
            rows.Add(11);
            list.Add(NoDlssNeural(c, Loc.T("32_bit_game_without_DLSS")));
            return;
        }

        // 64-bit DX11/DX12 (or an API we couldn't read) without any DLSS.
        var inputs = c.In.OptiCompat is { Compat: not "not-working" } oc && oc.Inputs.Count > 0 ? oc : null;
        var otherUpscaler = tech.Upscalers.HasFlag(UpscalerSignals.Fsr) || tech.Upscalers.HasFlag(UpscalerSignals.XeSS)
            || tech.Upscalers.HasFlag(UpscalerSignals.FsrPlugin) || tech.Upscalers.HasFlag(UpscalerSignals.XessPlugin);

        if (tech.IsUnreal && tech.Engine == GameEngine.Unreal)
        {
            rows.Add(7);
            var xessOnly = tech.Upscalers.HasFlag(UpscalerSignals.XessPlugin) && !tech.Upscalers.HasFlag(UpscalerSignals.FsrPlugin);
            if (xessOnly)
            {
                list.Add(Opti(c, Loc.T("Unreal_only_takes_XeSS_as_OptiScaler")));
                return;
            }
            if (otherUpscaler)
            {
                rows.Add(6);
                list.Add(Opti(c, Loc.T("The_game_has_an_FSR_plugin")));
                list.Add(NoDlssNeural(c, Loc.T("Neural_rendering_on_top_only_if") + NoDlssCaveat));
                return;
            }
            if (c.In.OptiCompat is { List: "lumaUe" } && c.Api == GraphicsApis.Dx11)
            {
                list.Add(LumaOffered(c) ?? NoLumaDownload(Loc.T("Luma_UE_replaces_this_DX11_Unreal")));
                list.Add(Opti(c, Loc.T("OptiScaler_on_top_of_what_Luma")));
            }
            list.Add(NoDlssNeural(c, Loc.T("Unreal_game_without_an_upscaler_plugin") + NoDlssCaveat));
            return;
        }

        if (inputs is not null || otherUpscaler)
        {
            rows.Add(6);
            var what = inputs is not null ? Loc.F("OptiScaler_s_list_shows_it_working", string.Join(", ", inputs.Inputs)) : Loc.T("the_game_ships_FSR_or_XeSS");
            list.Add(Opti(c, Loc.F("OptiScaler_swaps_it_for_FSR_3", Capital(what))));
            list.Add(NoDlssNeural(c, Loc.T("NR_on_top_only_if_OptiScaler") + NoDlssCaveat));
            return;
        }

        if (tech.Engine == GameEngine.Unity)
        {
            rows.Add(9);
            list.Add(NoDlssNeural(c, Loc.T("Unity_game_without_DLSS_GITC_Uplift") + NoDlssCaveat));
            list.Add(SmoothMotion(c, Loc.T("Frame_generation_only")));
            return;
        }

        rows.Add(5);
        list.Add(NoDlssNeural(c, Loc.T("No_upscaler_in_the_game_GITC") + NoDlssCaveat,
            unverifiedWhy: c.ApiKnown ? null : Loc.T("the_graphics_API_wasn_t_detected")));
        list.Add(Opt(Method.AioAddon, Availability.Coming, Loc.T("A_standalone_all_in_one_add")));
        list.Add(SmoothMotion(c, Loc.T("Frame_generation_only_no_ReShade_needed")));
    }

    public static string LecramSummary => Loc.T("Runs_neural_rendering_through_ReShade_withou");

    /// <summary>
    /// Rows 5 to 14 (a game without DLSS): where GITC Uplift is offered (<see cref="NoDlssNeural"/>), Lecram's add-on goes before it when a
    /// Lecram build is in the library.
    /// Direct3D 9, Direct3D 10, OpenGL and 32-bit games need a build with NR's host (v12.9 and newer, from the author's setup or add-on
    /// zip); 64-bit Direct3D 11 and 12 games need v12 or newer, which runs without DLSS. Not for Vulkan (ReShade's layer, as in row 3),
    /// Direct3D 8 (not a route the author names) or 32-bit Direct3D 12 (not supported yet). It needs no motion shader: NR finds the
    /// game's depth and motion itself, else uses optical flow.
    /// </summary>
    private static void AddLecramWithoutDlss(Ctx c, List<MethodOption> list)
    {
        // A game with DLSS already lists Lecram's card among its neural cards (Neural).
        if (list.Any(m => m.Route == NrAddon.Lecram)) return;
        var uplift = list.FindIndex(m => m.Method == Method.NeuralAddon && m.Title == NoDlssTitle);
        if (uplift < 0 || c.In.Lecram is not { } build || c.Api is GraphicsApis.Vulkan or GraphicsApis.Dx8) return;
        var title = Loc.F("Neural_rendering_with", ComponentTable.NameOf(ComponentRegistry.Lecram));
        MethodOption Not(string why) => Opt(Method.NeuralAddon, Availability.NotPossible, why) with { Title = title, Summary = LecramSummary };
        var kind = LecramRoute.GameKind(c.Tech);
        var host = LecramRoute.NeedsHost(c.Tech);
        MethodOption option;
        if (LecramRoute.Unsupported(c.Tech))
            option = Not(Loc.F("Lecram_s_README_games_aren_t", kind));
        else if (host && !build.Host)
            option = Not(Loc.F("games_run_NR_through_Lecram_s", kind, build.Name, LecramRoute.FirstHostBuild, ComponentStore.Lecram11File));
        else if (!build.RunsWithoutDlss)
            option = Not(Loc.F("The_Lecram_build_in_use_needs", build.Name, LecramRoute.FirstWithoutDlssBuild));
        else
        {
            var reason = host
                ? Loc.F("game_Lecram_s_add_on_runs", kind)
                : Loc.T("Lecram_s_add_on_runs_NR");
            reason += Loc.F("NR_finds_the_game_s_depth", NrCost(c.Gpu));
            var needs = NrRuntimeNeed(c) is { } nr ? new List<string> { nr } : [];
            option = Opt(Method.NeuralAddon, needs.Count == 0 ? Availability.Available : Availability.NeedsSetup, reason.Trim(),
                [ComponentRegistry.ReShade, ComponentRegistry.DlssNr, ComponentRegistry.Lecram], needs, InstallMode.ReShadeOnly)
                with
            { Route = NrAddon.Lecram, Title = title, Summary = LecramSummary };
        }
        list.Insert(uplift, option);
    }

    /// <summary>Rows 1, 2, 3 (and 4 for frame generation): the game has DLSS.</summary>
    private static void NativeRows(Ctx c, List<int> rows, List<MethodOption> list, bool viaPlugin)
    {
        if (c.Tech.IsUnreal) rows.Add(7);
        var plugin = viaPlugin ? Loc.T("Unreal_s_DLSS_plugin_is_there") : "";
        var vulkan = c.Api == GraphicsApis.Vulkan;
        var dx11 = c.Api == GraphicsApis.Dx11;
        rows.Add(vulkan ? 3 : dx11 ? 2 : 1);

        list.Add(DlssUpdate(c, Loc.T("Restore_DLSS_puts_the_game_s") + plugin, viaPlugin));
        if (vulkan)
        {
            list.Add(Opt(Method.NeuralAddon, Availability.NotPossible, Loc.T("ReShade_reaches_Vulkan_through_a_registered")));
            list.Add(OptiNr(c, Loc.T("OptiScaler_covers_Vulkan_with_the_game")));
        }
        else if (dx11)
        {
            list.AddRange(Neural(c, Loc.T("NR_on_the_game_s_DLSS"),
                null, unverified: true, unverifiedWhy: Loc.T("DX11_support_isn_t_checked_against")));
            list.Add(OptiNr(c, Loc.T("OptiScaler_s_NR_build_on_the")));
        }
        else
        {
            list.AddRange(Neural(c, Loc.T("NR_on_top_of_the_game"), null));
            list.Add(OptiNr(c, Loc.T("OptiScaler_s_NR_build_the_better")));
            list.Add(Opti(c, Loc.T("Only_for_FSR_XeSS_or_frame")));
        }
        if (c.HasFg)
        {
            rows.Add(4);
            list.Insert(1, MfgUnlock(c));
            list.RemoveAll(m => m.Method == Method.OptiScaler);
            list.Add(Opti(c, Loc.T("Frame_generation_OptiScaler_can_take_the")));
        }
    }

    // ---------- rows 15, 17 ----------

    private static void AddExtras(Ctx c, List<int> rows, List<MethodOption> list)
    {
        if (c.In.RenoDxMod is { Blocked: false } mod)
        {
            rows.Add(15);
            list.Add(Opt(Method.RenoDxHdr, Availability.Available, Loc.F("RenoDX_has_an_HDR_mod_for", mod.Name)));
        }
        // Not a table row: older Direct3D games with no RenoDX HDR mod can still get HDR output from the Lilium build of DXVK. Advice only (no components), so auto never picks it.
        if (DxvkDlls.Applies(c.In.Game.Effective.PrimaryApi) && c.In.RenoDxMod is null)
        {
            var dxvk = Opt(Method.Dxvk, Availability.Available,
                Loc.F("game_with_no_HDR_mod_of", GraphicsApiInfo.Label(c.In.Game.Effective.PrimaryApi)));
            list.Add(c.In.Game.AntiCheat is { } ac ? dxvk with { Warning = AntiCheatCaution(ac) } : dxvk);
        }
        // Not a table row: HSF (import only, private licence) for a game without its own frame generation, once the user has imported it. Advice only, never picked for you.
        if (c.Has(ComponentRegistry.Hsf) && c.Gpu.MayRunNvidiaMethods && !c.HasFg)
        {
            var hsf = Opt(Method.Hsf, Availability.NeedsSetup,
                Loc.T("Preview_Capt_Hunter_s_HSF_adds"),
                needs: [.. HsfNeeds.For(HsfNeeds.NeedsFlowSource(c.Api, c.Native), c.Gpu)]);
            list.Add(c.In.Game.AntiCheat is { } ac ? hsf with { Warning = AntiCheatCaution(ac) } : hsf);
        }
        // Row 16: a Luma mod the app can install, or a game OptiScaler's list shows running one that the Luma catalog has no download for.
        if (list.All(m => m.Method != Method.Luma))
        {
            if (LumaOffered(c) is { } luma)
            {
                rows.Add(16);
                list.Add(luma);
            }
            else if (c.In.OptiCompat is { } listed
                     && (listed.List == "lumaUe" || (listed.List == "upscalerMods" && listed.Notes?.Contains("Luma", StringComparison.OrdinalIgnoreCase) == true)))
            {
                rows.Add(16);
                list.Add(NoLumaDownload(Loc.T("OptiScaler_s_list_shows_this_game")));
            }
        }
        if (c.In.HudfixIncompatible && list.Any(m => m.Method is Method.OptiScaler or Method.OptiScalerNr))
        {
            rows.Add(17);
            for (var i = 0; i < list.Count; i++)
                if (list[i].Method is Method.OptiScaler or Method.OptiScalerNr)
                    list[i] = list[i] with { Reason = list[i].Reason + Loc.T("OptiFG_can_t_work_here_OptiScaler") };
        }
        // Row 18: a second neural consumer. An install replaces the routes it doesn't keep (Installer.RoutesOf counts only the new selection
        // plus the DX11 bridge), so only the bridge is a clash the install would leave. A method whose route clashes with it
        // (NrAddons.Conflict, the rule the game page's conflict banner uses) carries the reason as a warning: installing it asks
        // for a confirmation and it is never recommended.
        if (c.In.InstalledRoutes.Count > 0)
        {
            rows.Add(18);
            var left = c.In.InstalledRoutes.Where(r => r == NrAddon.Bridge).ToList();
            for (var i = 0; i < list.Count; i++)
                if (list[i].Route is { } route && NrAddons.Conflict(route, left) is { } why)
                    list[i] = list[i] with { Warning = why + Loc.T("Installing_it_asks_you_to_confirm") };
        }
    }

    // ---------- option builders ----------

    /// <summary>Luma is advice only (installed from its own section, never picked for you): the game has a mod, or the generic Unreal one is listed for it.</summary>
    private static MethodOption? LumaOffered(Ctx c) => c.In.Luma is { IsOffered: true } l
        ? Opt(Method.Luma, Availability.Available,
            Loc.F("Luma_has_a_mod_for_this", l.Title) +
            (l.NeedsDgVoodoo ? Loc.T("It_needs_dgVoodoo2_which_you_add") : ""))
        : null;

    private static MethodOption NoLumaDownload(string what) =>
        Opt(Method.Luma, Availability.NotPossible, Loc.F("but_the_Luma_catalog_has_no", what));

    private static MethodOption Opt(Method m, Availability a, string reason, IReadOnlyList<string>? components = null,
        IReadOnlyList<string>? needs = null, InstallMode? mode = null, bool unverified = false) =>
        new(m, TitleOf(m), a, reason, components ?? [], needs ?? [], mode, unverified);

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private static string NrCost(GpuInfo g) => g.Tier switch
    {
        RtxTier.Rtx50 => Loc.T("Full_speed_on_RTX_50"),
        RtxTier.Rtx40 => Loc.T("RTX_40_runs_NR_at_moderate"),
        RtxTier.Rtx20 or RtxTier.Rtx30 => Loc.T("RTX_20_30_run_NR_at"),
        _ => "",
    };

    private static MethodOption DlssUpdate(Ctx c, string reason, bool unverified = false) =>
        Opt(Method.DlssUpdate, Availability.Available, reason, [ComponentRegistry.Dlss], null, null, unverified);

    private static string? NrRuntimeNeed(Ctx c) =>
        c.Has(ComponentRegistry.DlssNr) ? null : Loc.T("nvngx_dlssnr_dll_downloaded_automatically_at");

    /// <summary>
    /// NR on the game's own DLSS: one card per NR add-on the game can use, so the cards never depend on the rows ticked in the table. The
    /// add-on already in the game comes first (the install keeps it), then the imported ShortFuse and Lecram add-ons, then GITC Uplift,
    /// which downloads itself.
    /// </summary>
    private static IEnumerable<MethodOption> Neural(Ctx c, string reason, string? extraNeed, bool unverified = false, string? unverifiedWhy = null)
    {
        var addons = new[] { (NrAddon.RenoDx, ComponentRegistry.RenoDx), (NrAddon.Lecram, ComponentRegistry.Lecram), (NrAddon.Uplift, ComponentRegistry.Uplift) };
        var ids = addons.Where(x => c.In.InstalledRoutes.Contains(x.Item1)).Select(x => x.Item2)
            .Concat(new[] { ComponentRegistry.RenoDx, ComponentRegistry.Lecram }.Where(c.Has))
            .Append(ComponentRegistry.Uplift)
            .Distinct();
        var needs = new List<string>();
        if (NrRuntimeNeed(c) is { } nr) needs.Add(nr);
        if (extraNeed is not null) needs.Add(extraNeed);
        var cost = NrCost(c.Gpu);
        if (unverifiedWhy is not null) reason += Loc.F("Unverified", unverifiedWhy);
        foreach (var addon in ids)
        {
            var card = Opt(Method.NeuralAddon, needs.Count == 0 ? Availability.Available : Availability.NeedsSetup,
                $"{reason} {cost}".Trim() + (addon == ComponentRegistry.Uplift ? Loc.T("GITC_Uplift_downloads_itself_ShortFuse_s") : ""),
                [ComponentRegistry.ReShade, ComponentRegistry.DlssNr, addon], needs, InstallMode.ReShadeOnly, unverified);
            yield return card with { Route = addons.First(x => x.Item2 == addon).Item1, Title = Loc.F("Neural_rendering_with", ComponentTable.NameOf(addon)) };
        }
    }

    private static MethodOption OptiNr(Ctx c, string reason)
    {
        var needs = NrRuntimeNeed(c) is { } nr ? new List<string> { nr } : [];
        return Opt(Method.OptiScalerNr, needs.Count == 0 ? Availability.Available : Availability.NeedsSetup, $"{reason} {NrCost(c.Gpu)}".Trim(),
            [ComponentRegistry.OptiScaler, ComponentRegistry.DlssNr], needs, InstallMode.OptiScaler) with
        { Route = NrAddon.OptiScaler };
    }

    private static MethodOption Opti(Ctx c, string reason)
    {
        var compat = c.In.OptiCompat;
        if (compat is { Compat: "not-working" })
            return Opt(Method.OptiScaler, Availability.NotPossible, Loc.T("OptiScaler_s_own_list_says_it") + (string.IsNullOrWhiteSpace(compat.Notes) ? "." : $": {compat.Notes}"));
        if (compat is { Compat: "single-os" }) reason += Loc.T("OptiScaler_s_list_says_it_works");
        if (compat is { Notes.Length: > 0 }) reason += Loc.F("Wiki_note", compat.Notes);
        return Opt(Method.OptiScaler, Availability.Available, reason, [ComponentRegistry.OptiScaler], null, InstallMode.OptiScaler) with { Route = NrAddon.OptiScaler };
    }

    // The add-on the app installs (mavismmg's MFGAdaUnlock) has two backends since 1.5.0 (README "Choosing a backend"): DLSS-G, the
    // default, for RTX 40 only, and Intel XeMFG for RTX 20/30/40/50 (D3D12, Intel files from its panel, no exclusive fullscreen).
    // An unreadable GPU never hides it.
    private static MethodOption MfgUnlock(Ctx c)
    {
        if (c.Gpu.Tier == RtxTier.Rtx50)
            return Opt(Method.MfgUnlock, Availability.NotPossible, Loc.T("Not_needed_RTX_50_has_multi"));
        if (!c.Gpu.IsKnown || c.Gpu.Tier == RtxTier.Rtx40)
            return Opt(Method.MfgUnlock, Availability.Available, Loc.T("Unlocks_DLSS_multi_frame_generation_on"), [ComponentRegistry.MfgUnlock]);
        if (!c.Gpu.IsNvidia || !c.Gpu.IsRtx)
            return Opt(Method.MfgUnlock, Availability.NotPossible, Loc.T("Needs_a_GeForce_RTX_card_DLSS"));
        if (c.ApiKnown && c.Api != GraphicsApis.Dx12)
            return Opt(Method.MfgUnlock, Availability.NotPossible, Loc.T("On_RTX_20_and_30_it"));
        return Opt(Method.MfgUnlock, Availability.NeedsSetup,
            Loc.T("Multi_frame_generation_on_RTX_20"),
            [ComponentRegistry.MfgUnlock],
            [Loc.T("Set_General_Frame_generation_method_to"),
             Loc.T("Install_Intel_s_libxess_fg_dll"),
             Loc.T("Borderless_or_windowed_display_mode_XeMFG")]);
    }

    private static MethodOption SmoothMotion(Ctx c, string reason)
    {
        var ok = !c.Gpu.IsKnown || c.Gpu.Tier >= RtxTier.Rtx40;
        return ok
            ? Opt(Method.SmoothMotion, Availability.Available, Loc.F("NVIDIA_s_driver_does_it_switch", reason), unverified: true)
            : Opt(Method.SmoothMotion, Availability.NotPossible, Loc.T("Smooth_Motion_needs_an_RTX_40"), unverified: true);
    }

    /// <summary>
    /// NR in a game without DLSS: GITC Uplift runs the model on the game's image (ShortFuse's add-on needs the game's own DLSS; Lecram's
    /// card is added beside this one by <see cref="AddLecramWithoutDlss"/>). The installer takes 64-bit x64 games only, so a 32-bit game
    /// gets a not-possible card.
    /// </summary>
    private static MethodOption NoDlssNeural(Ctx c, string reason, string? routeNeed = null, string? unverifiedWhy = null)
    {
        if (c.Is32) return Opt(Method.NeuralAddon, Availability.NotPossible, Loc.T("GITC_Uplift_installs_in_64_bit")) with { Title = NoDlssTitle };
        var needs = new List<string>();
        if (NrRuntimeNeed(c) is { } nr) needs.Add(nr);
        if (routeNeed is not null) needs.Add(routeNeed);
        if (unverifiedWhy is not null) reason += Loc.F("Unverified", unverifiedWhy);
        return Opt(Method.NeuralAddon, needs.Count == 0 ? Availability.Available : Availability.NeedsSetup, $"{reason} {NrCost(c.Gpu)}".Trim(),
            [ComponentRegistry.ReShade, ComponentRegistry.DlssNr, ComponentRegistry.Uplift], needs, InstallMode.ReShadeOnly, unverifiedWhy is not null)
            with
        { Route = NrAddon.Uplift, Title = NoDlssTitle };
    }

    private static readonly string NoDlssTitle = Loc.F("Neural_rendering_with", ComponentTable.NameOf(ComponentRegistry.Uplift));

    /// <summary>
    /// The order of the table: what can be used first (Available before NeedsSetup, ties in table order), then what the app doesn't
    /// install yet, then what can't be done (still shown, with its reason). The HDR and DXVK add-ons that work next to a method stay behind the methods.
    /// </summary>
    private static List<MethodOption> Rank(List<MethodOption> methods) =>
        methods.Select((m, i) => (m, i))
            .OrderBy(x => x.m.Availability switch { Availability.NotPossible => 3, Availability.Coming => 2, _ => 0 })
            .ThenBy(x => x.m.Method is Method.RenoDxHdr or Method.Dxvk or Method.Hsf ? 1 : 0)
            .ThenBy(x => x.m.Availability == Availability.NeedsSetup ? 1 : 0)
            .ThenBy(x => x.i).Select(x => x.m).ToList();
}
