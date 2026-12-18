namespace DLSSUpdater.Core;

/// <summary>
/// MFG Unlock's config contract (mavismmg/MFGAdaUnlock-RenoDx, MIT); see docs/addons/mfg-unlock.md. The add-on reads two files:
/// the game's ReShade.ini, section <see cref="Section"/> (the keys the app offers, all present since 1.4.1), and
/// <see cref="AddonIni"/> beside the game (performance overlay, DLSS 5 neural rendering, diagnostics, written by the add-on's own panel).
/// The app never writes <see cref="AddonIni"/>: its DLSS 5 neural rendering (<c>[DLSS5] Enabled</c>, off by default) would be a second
/// neural route next to the one the app installs (docs/advisor.md, one neural consumer), and the add-on only stands aside for
/// another add-on whose file name has "dlss5" in it or that created NR through the driver (1.12.1 nr_runtime.hpp, Foreign()).
/// </summary>
public static class MfgConfig
{
    public const string TestedVersion = "1.13.0";
    public const string Section = "RenoDX.MFGUnlock";
    public const string AddonIni = "MFGAdaUnlock.ini";

    /// <summary>1.12.2: DLSS Frame Generation preset for this game (0 = the game's or driver profile's, 1-3 = A-C).</summary>
    public const string FgPresetKey = "DlssFrameGenerationPreset";
    public static readonly Version FgPresetSince = new(1, 12, 2);

    /// <summary>
    /// Whether the build behind <paramref name="tag"/> reads <paramref name="key"/> of <see cref="Section"/>: every key the app offers is in
    /// 1.4.1 and newer, <see cref="FgPresetKey"/> only from 1.12.2. An imported build ("local", version unknown) gets it: older builds ignore
    /// a key they don't know.
    /// </summary>
    public static bool Reads(string key, string? tag) =>
        !key.Trim().Equals(FgPresetKey, StringComparison.OrdinalIgnoreCase) || FileUtil.ParseTag(tag) is not { } v || v >= FgPresetSince;

    public static string? Warning(string? tag) => FileUtil.ParseTag(tag) > FileUtil.ParseTag(TestedVersion)
        ? Loc.F("MFG_Unlock_is_newer_than_the", tag, TestedVersion) : null;
}
