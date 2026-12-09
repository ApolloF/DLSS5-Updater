using System.Collections.Concurrent;
using System.IO.Enumeration;

namespace DLSSUpdater.Core;

/// <summary>
/// What the app knows about a component without looking at a game: its stable id (the key in install records, install-refs.json
/// and per-game settings), its name, the library its builds live in and the files it places.
/// </summary>
public sealed record ComponentDefinition(string Id, string Name)
{
    /// <summary>The build library; null when the component has none (config edits, a single cached file).</summary>
    public LibraryKind? Library { get; init; }
    /// <summary>Short name in the game list's mod label (<see cref="InstallManifest.ModLabel"/>); null = not shown there.</summary>
    public string? Label { get; init; }
    /// <summary>
    /// Files the component places, relative to the install folder; '*' and '?' match as in a file search, and a pattern
    /// may hold a folder ("reshade-shaders\Shaders\X_*.fx"). Install records list the exact files; these tell another
    /// install's or the user's copy of them apart.
    /// </summary>
    public IReadOnlyList<string> OwnedFiles { get; init; } = [];
    /// <summary>Stored in the record's per-component fields, not in <see cref="InstallManifest.Components"/> (see <see cref="LegacyComponents"/>).</summary>
    public bool Legacy { get; init; }

    public bool OwnsFile(string relative)
    {
        // '\' escapes in a simple expression, so both sides use '/'.
        var rel = relative.Replace('\\', '/').TrimStart('/');
        return OwnedFiles.Any(p => FileSystemName.MatchesSimpleExpression(p.Replace('\\', '/'), rel, ignoreCase: true));
    }
}

/// <summary>
/// Every component the app installs. A new one registers here once (<see cref="Register"/>); install records, removal,
/// <see cref="KnownInstalls"/>, the build cleanup and per-game picks then work for it by id.
/// </summary>
public static class ComponentRegistry
{
    public const string OptiScaler = "optiscaler";
    public const string ReShade = "reshade";
    public const string MfgUnlock = "mfg-unlock";
    public const string DlssNr = "dlss-nr";
    public const string Dlss = "dlss";
    public const string Streamline = "streamline";
    public const string RenoDx = "renodx-dlss";
    public const string Lecram = "lecram-dlss5";
    public const string Dfc = "dfc";
    public const string Uplift = "gitc-uplift";
    /// <summary>The add-ons from crosire's list, the shader packs and the preset the app places in a game that runs ReShade (<see cref="ReShadeExtras"/>).</summary>
    public const string ReShadeAddons = "reshade-addons";
    public const string ReShadeShaders = "reshade-shaders";
    public const string ReShadePreset = "reshade-preset";
    /// <summary>RenoDX HDR mods per game (named, Unreal Extended, generic Unreal and Unity). Not the ShortFuse DLSS add-on, <see cref="RenoDx"/>.</summary>
    public const string RenoDxHdr = "renodx-hdr";
    /// <summary>DLSS5-Feeder, removed from the app: older versions recorded it the generic way, so those records still undo.</summary>
    public const string Feeder = "dlss5-feeder";
    /// <summary>HSF (Capt-Hunter, private licence, import only): a ReShade add-on that feeds DLSS frame generation into games without it (<see cref="HsfLibrary"/>).</summary>
    public const string Hsf = "hsf";
    /// <summary>DXVK (Direct3D 8-11 over Vulkan): stable, development and the Lilium HDR fork; recorded the generic way (<see cref="DxvkLibrary"/>).</summary>
    public const string Dxvk = "dxvk";
    /// <summary>Luma Framework mods (Filoppi/Luma-Framework): a ReShade add-on plus its Luma\ folder, per game or the generic Unreal one (<see cref="LumaLibrary"/>).</summary>
    public const string Luma = "luma";
    /// <summary>Not a component with files: the per-game record of what the app wrote into the NVIDIA driver profile (<see cref="NvidiaRecord"/>).</summary>
    public const string NvidiaDriver = "nvidia-driver";
    /// <summary>The ReShade add-on frame limiters (ids match the catalog's <c>managedBy</c>) and the Unreal Engine.ini cap; one is active per game.</summary>
    public const string ReLimiter = "relimiter";
    public const string DisplayCommander = "display-commander";
    public const string UnrealFrameCap = "ue-frame-cap";
    /// <summary>Not a component with files: the per-game and app-wide choice of frame-limit method and cap (<see cref="FrameLimitSettings"/>).</summary>
    public const string FrameLimit = "frame-limit";

    private static readonly ConcurrentDictionary<string, ComponentDefinition> Defs = new(StringComparer.OrdinalIgnoreCase);

    static ComponentRegistry()
    {
        // The components that keep their own fields in the install record.
        Register(new(OptiScaler, "OptiScaler") { Library = LibraryKind.OptiScaler, Legacy = true, OwnedFiles = ["OptiScaler.ini", @"OptiScaler\*", @"D3D12_Optiscaler\*", @"Licenses\*"] });
        Register(new(ReShade, "ReShade") { Library = LibraryKind.ReShade, Legacy = true, OwnedFiles = [ComponentStore.ReShadeFile, "ReShade.ini"] });
        Register(new(RenoDx, "ShortFuse RenoDX DLSS") { Library = LibraryKind.RenoDx, Legacy = true, OwnedFiles = [ComponentStore.RenoDxFile, .. ComponentStore.LegacyRenoDxFiles] });
        Register(new(Lecram, "Lecram DLSS5") { Library = LibraryKind.Lecram, Legacy = true, OwnedFiles = [.. ComponentStore.LecramFiles, ComponentStore.Lecram32File, ComponentStore.LecramHostDir + @"\*"] });
        // Removed from the app; registered so the records of older versions still undo by id (no library: nothing new installs it).
        Register(new(Dfc, "Deep Fried Chicken") { Legacy = true, OwnedFiles = ComponentStore.DfcOwnedFiles });
        Register(new(Uplift, "GITC Uplift") { Library = LibraryKind.Uplift, Legacy = true, OwnedFiles = ComponentStore.UpliftFiles });
        Register(new(ReShadeAddons, "ReShade add-ons") { OwnedFiles = ["*.addon", "*.addon32", "*.addon64"] });
        Register(new(ReShadeShaders, "ReShade shaders") { OwnedFiles = [ReShadeLayout.ShadersFolder + @"\*", ReShadeLayout.ManagedFolder + @"\*"] });
        Register(new(ReShadePreset, "ReShade preset") { OwnedFiles = [ReShadeLayout.PresetsFolder + @"\*"] });
        Register(new(MfgUnlock, "MFG Unlock") { Legacy = true, OwnedFiles = [ComponentStore.MfgFile] });
        Register(new(Streamline, "Streamline") { Legacy = true, OwnedFiles = ["sl.*.dll"] });
        Register(new(DlssNr, "NR runtime") { Library = LibraryKind.DlssNr, Legacy = true, OwnedFiles = [ComponentStore.DlssNrFile, Path.Combine(ComponentStore.UpliftNrDir, ComponentStore.DlssNrFile)] });
        Register(new(Dlss, "DLSS") { Legacy = true, OwnedFiles = ComponentStore.DlssFiles });
        // Recorded the generic way. The wildcard also matches renodx-dlss.addon64, which is ShortFuse's other component.
        Register(new(RenoDxHdr, "RenoDX HDR") { Library = LibraryKind.RenoDxHdr, Label = "RenoDX HDR", OwnedFiles = ["renodx-*.addon64", "renodx-*.addon32"] });
        // Frame limiters: two add-ons sharing one library (a build is one file of one add-on), and the Engine.ini cap, which places no file.
        Register(new(ReLimiter, "ReLimiter") { Library = LibraryKind.FrameLimiter, Label = "ReLimiter", OwnedFiles = ["relimiter.addon64", "relimiter.addon32"] });
        Register(new(DisplayCommander, "Display Commander")
        {
            Library = LibraryKind.FrameLimiter,
            Label = "Display Commander",
            OwnedFiles = ["zzz_display_commander.addon64", "zzz_display_commander.addon32"],
        });
        Register(new(UnrealFrameCap, "Unreal frame cap") { Label = "UE frame cap" });
        Register(new(Dxvk, "DXVK") { Library = LibraryKind.Dxvk, Label = "DXVK", OwnedFiles = [.. DxvkDlls.All, DxvkConf.FileName] });
        Register(new(Luma, "Luma") { Library = LibraryKind.Luma, Label = "Luma", OwnedFiles = [LumaFiles.TreeDir + @"\*", "Luma-*.addon", "Luma-*.addon64", "Luma-*.addon32"] });
        Register(new(Hsf, "HSF") { Library = LibraryKind.Hsf, Label = "HSF", OwnedFiles = HsfLibrary.OwnedFiles });
        // Removed from the app, like Deep Fried Chicken: its generic records still undo, and the label shows a game that still has it.
        Register(new(Feeder, "DLSS5-Feeder")
        {
            Label = "Feeder",
            OwnedFiles = ["dlss5-feed.addon64", "dlss5-feed.addon32", @"host64\dlss5-feed-host64.exe", Path.Combine(ComponentStore.ShaderDir, "DLSS5_Feed.fx")],
        });
    }

    /// <summary>
    /// Adds a component. Registering the same definition again is fine; another definition under a taken id is a bug.
    /// Ids are stable: they are saved in every game's install record.
    /// </summary>
    public static ComponentDefinition Register(ComponentDefinition def)
    {
        if (string.IsNullOrWhiteSpace(def.Id) || def.Id.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_')))
            throw new ArgumentException(Loc.F("is_not_a_component_id_letters", def.Id), nameof(def));
        var added = Defs.GetOrAdd(def.Id, def);
        if (!ReferenceEquals(added, def) && !SameDefinition(added, def))
            throw new InvalidOperationException(Loc.F("Component_id_is_already_registered_for", def.Id, added.Name));
        return added;
    }

    private static bool SameDefinition(ComponentDefinition a, ComponentDefinition b) =>
        a.Id == b.Id && a.Name == b.Name && a.Library == b.Library && a.Label == b.Label && a.Legacy == b.Legacy
        && a.OwnedFiles.SequenceEqual(b.OwnedFiles, StringComparer.OrdinalIgnoreCase);

    public static ComponentDefinition? Find(string? id) => id is not null && Defs.TryGetValue(id, out var d) ? d : null;

    public static IReadOnlyCollection<ComponentDefinition> All => Defs.Values.ToList();

    /// <summary>The components whose builds live in <paramref name="kind"/>.</summary>
    public static IEnumerable<ComponentDefinition> OfLibrary(LibraryKind kind) => Defs.Values.Where(d => d.Library == kind);
}
