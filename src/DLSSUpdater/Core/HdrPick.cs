using DLSSUpdater.Scan;

namespace DLSSUpdater.Core;

public enum HdrKind { None, Named, UeExtended, UnrealGeneric, UnityGeneric, Custom }

/// <summary>How Unreal Extended gets HDR into a game; read from the wiki notes in the catalog (<see cref="CatalogEngineGame.Method"/>).</summary>
public enum UeMethod { Native, Ini, Upgrade }

/// <summary>
/// What the RenoDX HDR component would install in one game, and why. <see cref="Kind"/> None means nothing is offered and
/// <see cref="Reason"/> says why in one line.
/// </summary>
public sealed record HdrChoice
{
    public HdrKind Kind { get; init; }
    /// <summary>The catalog entry that names the library group: the mod id for a named mod, else "unreal", "unity" or "ue-extended".</summary>
    public string? ModId { get; init; }
    public string Title { get; init; } = "";
    /// <summary>Why this was picked, or why nothing was.</summary>
    public string Reason { get; init; } = "";
    public CatalogBinary? File { get; init; }
    /// <summary>The library build the game is pinned to (<see cref="HdrPin"/>); null follows the catalog's file above.</summary>
    public HdrBuild? Pinned { get; init; }
    public CatalogMod? Mod { get; init; }
    public CatalogEngineGame? EngineGame { get; init; }
    /// <summary>Unreal Extended settings for this game (method, upgrades, Engine.ini); null for every other kind.</summary>
    public UeSettings? Ue { get; init; }
    /// <summary>The author's page for the mod, if the catalog or the generic add-on has one.</summary>
    public string? Link { get; init; }
    /// <summary>Caveats worth a line: in progress, opted out of Unreal Extended, no 32-bit build.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
    /// <summary>Unreal game without its own mod: the Unreal Extended switch applies.</summary>
    public bool CanToggleUeExtended { get; init; }

    public bool IsOffered => Kind != HdrKind.None && File is not null;

    /// <summary>Everything the files and ini edits depend on; an install is current while its stored signature matches.</summary>
    public string Signature(int? peakNits, string? userEdits = null) =>
        string.Join('|', Kind, ModId, File?.Sha256, Ue?.Signature, peakNits?.ToString() ?? "") + (string.IsNullOrEmpty(userEdits) ? "" : "|" + userEdits);
}

/// <summary>Unreal Extended per game: which path it takes and which keys that needs.</summary>
public sealed record UeSettings(UeMethod Method, bool Known, IReadOnlyList<(string Format, int Mode)> Upgrades, bool? CopyDestinations,
    IReadOnlyList<(string Section, string Key, string Value)> EngineIni)
{
    /// <summary>[renodx] Set_Path: 1 = the SDR upgrade path, 0 = the game's native HDR path.</summary>
    public int SetPath => Method == UeMethod.Upgrade ? 1 : 0;

    /// <summary>Only the "ini" method (and an unknown UE5 game) needs HDR switched on in Engine.ini.</summary>
    public bool WritesEngineIni => Method == UeMethod.Ini;

    public string Signature => $"{Method}:{Known}:{string.Join(',', Upgrades.Select(u => u.Format + "=" + u.Mode))}:{CopyDestinations}:" +
                               string.Join(',', EngineIni.Select(k => $"{k.Section}/{k.Key}={k.Value}"));

    public static int ModeValue(string? mode) => mode switch { "output-size" => 1, "output-ratio" => 2, "any-size" => 3, _ => 0 };

    /// <summary>
    /// The catalog's entry for the game when it has one. An entry without a native or ini method is a wiki "SDR to HDR" row: the
    /// upgrade path, the add-on's own default. Without an entry: UE4 and games whose Unreal version is unknown take the upgrade
    /// path (no Engine.ini edit); UE5 takes the native path with HDR switched on in Engine.ini.
    /// </summary>
    public static UeSettings For(GameTech tech, CatalogEngineGame? entry)
    {
        if (entry is not null)
        {
            var method = entry.Method switch { "native" => UeMethod.Native, "ini" => UeMethod.Ini, _ => UeMethod.Upgrade };
            return new UeSettings(method, true,
                entry.Upgrades.Select(u => (u.Format, ModeValue(u.Mode))).Where(u => u.Item2 > 0).ToList(),
                entry.CopyDestinations,
                entry.EngineIni.Select(k => (k.Section, k.Key, k.Value)).ToList());
        }
        return tech.UeMajor >= 5
            ? new UeSettings(UeMethod.Ini, false, [], null, [])
            : new UeSettings(UeMethod.Upgrade, false, [], null, []);
    }
}

/// <summary>
/// Which RenoDX HDR mod a game gets: the named mod (Steam AppID first), else for Unreal Unreal Extended or the plain generic add-on
/// (the user's switch), for Unity the generic add-on in the game's bitness, else nothing. Pure: it reads the catalog and what the
/// scan found, and changes nothing.
/// </summary>
public sealed class HdrPicker
{
    public const string UeExtendedId = "ue-extended", UnrealId = "unreal", UnityId = "unity";

    private readonly CatalogRenodx _catalog;
    private readonly GameMatcher _matcher;
    private readonly List<(string Key, CatalogEngineGame Game)> _engineGames;

    public HdrPicker(CatalogRenodx catalog)
    {
        _catalog = catalog;
        _matcher = new GameMatcher(catalog);
        _engineGames = catalog.EngineGames.Select(g => (GameMatcher.Normalize(g.Name), g)).Where(g => g.Item1.Length > 0).ToList();
    }

    /// <param name="ueExtended">The user's switch for Unreal games without a named mod; null = the default (Unreal Extended unless the catalog opts the game out).</param>
    /// <param name="manualMod">A catalog mod id or generic id (<see cref="UeExtendedId"/>, <see cref="UnrealId"/>, <see cref="UnityId"/>) the user picked by hand; null = automatic.</param>
    public HdrChoice Pick(GameInfo game, bool? ueExtended, string? manualMod = null)
    {
        if (game.AntiCheat is { } ac)
            return None(Loc.F("anti_cheat_no_add_on_is", ac));

        var tech = game.Effective;
        var bits = tech.Bits;
        if (manualMod is not null) return ByHand(game, manualMod, bits);
        var match = _matcher.Match(game);
        var mod = match.Mod;

        if (IsBlocked(game, mod) is { } blocked) return None(blocked, mod);

        string? engine = null;
        var why = "";
        if (mod is not null)
        {
            var how = match.Kind switch
            {
                MatchKind.AppId => Loc.F("Steam_AppID", game.SteamAppId),
                MatchKind.Override => Loc.T("the_catalog_s_name_list"),
                _ => Loc.T("its_name"),
            };
            if (mod.Files.Any(f => f.IsInstallable))
                return Named(mod, how, bits);
            if (mod.Generic is UnrealId or UnityId)
            {
                engine = mod.Generic;
                why = Loc.F("uses_the_generic_add_on_matched", mod.Name, (engine == UnrealId ? "Unreal" : "Unity"), how);
            }
            else
                return None(Loc.F("has_a_RenoDX_mod_but_the", mod.Name) +
                            (mod.Links?.Nexus is not null || mod.Links?.Discord is not null || mod.Links?.Discussion is not null ? Loc.T("see_the_mod_s_own_page") : "."), mod);
        }
        else
        {
            engine = tech.Engine switch
            {
                GameEngine.Unreal => UnrealId,
                GameEngine.Unity => UnityId,
                _ => null,
            };
            // A stray .u/.upk file makes a UE4/5 game look like UE3, and some layouts hide the engine: the wiki's Unreal tables know better.
            if ((tech.Engine is GameEngine.Unknown or GameEngine.UnrealLegacy) && ListedAsUnreal(game.Name))
            {
                engine = UnrealId;
                why = Loc.T("The_RenoDX_wiki_lists_this_game_as_Unreal");
            }
            else if (tech.Engine == GameEngine.UnrealLegacy)
                return None(Loc.T("Unreal_Engine_3_and_older_aren"));
            if (engine is null)
                return None(tech.Engine == GameEngine.Unknown
                    ? Loc.T("No_RenoDX_mod_is_known_for")
                    : Loc.F("No_RenoDX_mod_is_known_for_2", tech.EngineLabel));
        }

        // The generic add-ons only come in 32 or 64 bit; a game whose exe couldn't be read is taken as 64-bit.
        return engine == UnrealId ? Unreal(game, bits == 32 ? 32 : 64, ueExtended, why) : Unity(game, bits == 32 ? 32 : 64, why);
    }

    /// <summary>
    /// The mod the user picked by hand. The catalog's blocklist and "no download" rules still say so, but as a note: the user may know better.
    /// Bitness and download availability are facts, so a missing build still refuses.
    /// </summary>
    private HdrChoice ByHand(GameInfo game, string id, int bits)
    {
        var size = bits == 32 ? 32 : 64;
        var note = IsBlocked(game, _catalog.Mods.FirstOrDefault(m => m.Id.Equals(id, StringComparison.OrdinalIgnoreCase)));
        HdrChoice choice;
        if (id.Equals(UeExtendedId, StringComparison.OrdinalIgnoreCase)) choice = Unreal(game, size, true, Loc.T("You_picked_it_by_hand"));
        else if (id.Equals(UnrealId, StringComparison.OrdinalIgnoreCase)) choice = Unreal(game, size, false, Loc.T("You_picked_it_by_hand"));
        else if (id.Equals(UnityId, StringComparison.OrdinalIgnoreCase)) choice = Unity(game, size, Loc.T("You_picked_it_by_hand"));
        else if (_catalog.Mods.FirstOrDefault(m => m.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) is { } mod)
        {
            if (mod.Files.Any(f => f.IsInstallable)) choice = Named(mod, Loc.T("your_pick"), size);
            else if (mod.Generic is UnrealId or UnityId) choice = ByHand(game, mod.Generic, bits);
            else choice = None(Loc.F("has_no_download_in_the_catalog", mod.Name), mod);
        }
        else choice = None(Loc.F("The_mod_you_picked_isn_t", id));
        return note is null || !choice.IsOffered ? choice : choice with { Notes = [.. choice.Notes, note] };
    }

    /// <summary>The mods the user may pick by hand: every catalog mod with a download or a generic add-on, then the three generic add-ons.</summary>
    public IReadOnlyList<(string Id, string Name)> ManualChoices()
    {
        var list = _catalog.Mods.Where(m => m.Files.Any(f => f.IsInstallable) || m.Generic is UnrealId or UnityId)
            .Select(m => (m.Id, m.Name)).ToList();
        foreach (var g in _catalog.Generic.Where(g => g.Files.Any(f => f.IsInstallable)))
            if (g.Id is UeExtendedId or UnrealId or UnityId) list.Add((g.Id, g.Name));
        return list.DistinctBy(c => c.Id, StringComparer.OrdinalIgnoreCase).OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static HdrChoice Named(CatalogMod mod, string how, int bits)
    {
        var file = FileFor(mod.Files, bits);
        var notes = new List<string>();
        if (mod.Compat == "in-progress") notes.Add(Loc.T("The_mod_is_marked_in_progress"));
        if (mod.Notes is { Length: > 0 } n) notes.Add(n.Replace('\n', ' '));
        if (file is null)
            return None(Loc.F("the_catalog_has_no_build_for", mod.Name, (bits == 32 ? "32-bit" : bits == 64 ? "64-bit" : "usable")), mod);
        return new HdrChoice
        {
            Kind = HdrKind.Named,
            ModId = mod.Id,
            Title = mod.Name,
            Mod = mod,
            File = file,
            Reason = Loc.F("has_its_own_RenoDX_mod_matched", mod.Name, how),
            Link = mod.Links?.Discussion ?? mod.Links?.Nexus ?? mod.Links?.Discord,
            Notes = notes,
        };
    }

    private HdrChoice Unreal(GameInfo game, int bits, bool? ueExtended, string why)
    {
        var overrides = _catalog.Overrides;
        var optedOut = overrides.OptsOutOfUeExtended(game.SteamAppId, game.Name);
        var wanted = ueExtended ?? !optedOut;
        var notes = new List<string>();
        if (optedOut)
            notes.Add(ueExtended == true
                ? Loc.T("The_catalog_says_this_game_shouldn")
                : Loc.T("The_catalog_opts_this_game_out"));

        if (bits == 32)
            return None(why + Loc.T("The_Unreal_add_ons_are_64"));

        var entry = FindEngineGame("ue-extended", game.Name);
        if (wanted)
        {
            var g = _catalog.GenericFor(UeExtendedId);
            var file = g is null ? null : FileFor(g.Files, 64);
            if (file is null) return None(why + Loc.T("The_catalog_has_no_Unreal_Extended"));
            if (entry?.Compat == "in-progress") notes.Add(Loc.T("Listed_as_in_progress_for_Unreal"));
            var ue = UeSettings.For(game.Effective, entry);
            return new HdrChoice
            {
                Kind = HdrKind.UeExtended,
                ModId = UeExtendedId,
                Title = g!.Name,
                File = file,
                EngineGame = entry,
                Ue = ue,
                Reason = why + (ueExtended == true ? Loc.T("Unreal_Extended_as_you_chose") : Loc.T("Unreal_game_without_its_own_mod")) +
                         (entry is null ? "" : Loc.T("The_wiki_lists_this_game")),
                Link = ModPage(UeExtendedId),
                Notes = notes,
                CanToggleUeExtended = true,
            };
        }
        var plain = _catalog.GenericFor(UnrealId);
        var plainFile = plain is null ? null : FileFor(plain.Files, 64);
        if (plainFile is null) return None(why + Loc.T("The_catalog_has_no_generic_Unreal"));
        var listed = FindEngineGame("unreal", game.Name);
        if (listed?.Compat == "in-progress") notes.Add(Loc.T("Listed_as_in_progress_for_the"));
        return new HdrChoice
        {
            Kind = HdrKind.UnrealGeneric,
            ModId = UnrealId,
            Title = plain!.Name,
            File = plainFile,
            EngineGame = listed,
            Reason = why + (ueExtended == false ? Loc.T("Plain_generic_Unreal_add_on_as") : Loc.T("Plain_generic_Unreal_add_on")),
            Link = ModPage(UnrealId),
            Notes = notes,
            CanToggleUeExtended = true,
        };
    }

    private HdrChoice Unity(GameInfo game, int bits, string why)
    {
        var g = _catalog.GenericFor(UnityId);
        var file = g is null ? null : FileFor(g.Files, bits);
        if (file is null)
            return None(why + (g is null ? Loc.T("The_catalog_has_no_generic_Unity") : Loc.F("The_catalog_has_no_bit_generic", bits)));
        var entry = FindEngineGame("unity", game.Name);
        var notes = new List<string>();
        if (entry?.Compat == "in-progress") notes.Add(Loc.T("Listed_as_in_progress_for_the_2"));
        if (entry?.Notes is { Length: > 0 } n) notes.Add(n.Replace('\n', ' '));
        return new HdrChoice
        {
            Kind = HdrKind.UnityGeneric,
            ModId = UnityId,
            Title = g!.Name + $" ({bits}-bit)",
            File = file,
            EngineGame = entry,
            Reason = why + Loc.F("Unity_game_without_its_own_mod", bits),
            Link = ModPage(UnityId),
            Notes = notes,
        };
    }

    /// <summary>The catalog's reason when the game is blocked: the matched entry's flag, or a blocklist item naming the game or the entry.</summary>
    private string? IsBlocked(GameInfo game, CatalogMod? mod)
    {
        if (mod is { Blocked: true }) return Blocked(mod.Name, mod.BlockReason);
        var key = GameMatcher.Normalize(game.Name);
        foreach (var b in _catalog.Overrides.Blocklist)
        {
            var byId = mod is not null && b.Id is not null && b.Id.Equals(mod.Id, StringComparison.OrdinalIgnoreCase);
            var byName = b.Name is not null && GameMatcher.Normalize(b.Name) is { Length: > 0 } n && (n == key || (mod is not null && n == GameMatcher.Normalize(mod.Name)));
            if (byId || byName) return Blocked(game.Name, b.Reason);
        }
        return null;
    }

    private static string Blocked(string name, string? reason) =>
        Loc.F("is_blocked_in_the_catalog", name) + (string.IsNullOrWhiteSpace(reason) ? "." : $": {reason.Trim().TrimEnd('.')}.");

    /// <summary>The game is on the wiki's Unreal Extended or generic Unreal table under its exact name (no "contains": this overrides the scan).</summary>
    private bool ListedAsUnreal(string gameName)
    {
        var key = GameMatcher.Normalize(gameName);
        return key.Length > 0 && _engineGames.Any(g => g.Key == key && g.Game.Engine is UeExtendedId or UnrealId);
    }

    private CatalogEngineGame? FindEngineGame(string engine, string gameName)
    {
        var key = GameMatcher.Normalize(gameName);
        if (key.Length == 0) return null;
        var rows = _engineGames.Where(g => g.Game.Engine == engine).ToList();
        if (rows.FirstOrDefault(g => g.Key == key).Game is { } exact) return exact;
        // "Hades II" is not "Hades": an entry that is the name plus only a sequel number doesn't match.
        var contained = rows.Where(g => g.Key.Length >= 6 && key.Contains(g.Key, StringComparison.Ordinal)
                                        && !(key.StartsWith(g.Key, StringComparison.Ordinal) && GameMatcher.IsSequelSuffix(key[g.Key.Length..])))
            .OrderByDescending(g => g.Key.Length).FirstOrDefault();
        return contained.Game;
    }

    /// <summary>
    /// The x64 file for a 64-bit game; the x86 file for a 32-bit one. With unknown bitness (0) x64 first, else x86. Only files
    /// with a hash count.
    /// </summary>
    private static CatalogBinary? FileFor(IEnumerable<CatalogBinary> files, int bits)
    {
        var usable = files.Where(f => f.IsInstallable).ToList();
        CatalogBinary? Of(string arch) => usable.FirstOrDefault(f => f.Arch.Equals(arch, StringComparison.OrdinalIgnoreCase));
        return bits switch { 32 => Of("x86"), 64 => Of("x64"), _ => Of("x64") ?? Of("x86") };
    }

    private static HdrChoice None(string reason, CatalogMod? mod = null) =>
        new() { Kind = HdrKind.None, Reason = reason, Mod = mod, Title = mod?.Name ?? "", Link = mod?.Links?.Discussion ?? mod?.Links?.Nexus ?? mod?.Links?.Discord };

    /// <summary>The author's repository for each generic add-on (the catalog README lists the same sources).</summary>
    private static string? ModPage(string id) => id switch
    {
        UnrealId => "https://github.com/clshortfuse/renodx",
        UnityId => "https://github.com/NotVoosh/renodx-unity",
        UeExtendedId => "https://github.com/marat569/renodx",
        _ => null,
    };
}
