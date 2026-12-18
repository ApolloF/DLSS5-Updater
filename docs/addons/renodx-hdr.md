# RenoDX HDR mods per game (`renodx-hdr`)

HDR for games that have no HDR of their own, through RenoDX add-ons for ReShade. This is a different component from
[ShortFuse's DLSS add-on](renodx-dlss-sf.md) (`renodx-dlss`): another id, another library, and both can be installed in one game.
Component id `renodx-hdr` (`ComponentRegistry.RenoDxHdr`), recorded the generic way (`docs/design.md` section 7).

## Component model

| Part | Here |
|---|---|
| Source | Download only, from the catalog ([catalog.md](../catalog.md)): the mirror copy when the licence allows one, else the author's own URL with the catalog's hash. No hash = no install. No import. |
| Library | `components\renodx-hdr\<sha256>\<file>` + `version.json` (`HdrBuild`: id, file, arch, mod id and name, catalog version, first seen, url, licence). |
| Build id / label | SHA-256 of the add-on file. The label is the catalog's version, the date the build was first seen plus its short hash (`2026-10-21-48fa2f3`), because the authors' snapshot builds have none. |
| Order | Newest first by the catalog's first-seen date. The library groups by mod, so the cleanup keeps the newest builds of each mod (default 2). |
| Default | "Newest": the build the catalog lists now for the game's pick. A game may pin one of the library builds of its mod (below). |
| Per-game pick | The mod itself (see "Which mod a game gets"). The Unreal Extended switch is stored per game in `GameOverride.Components["renodx-hdr"].Options["ue-extended"]`. The *build* pin is `GameOverride.BuildPick("renodx-hdr")`, offered on the game page as "Build for this game" (Default + the library builds of the same mod and architecture, newest first). A pinned build is installed and updated from the library without a download; if it left the library the game follows the catalog again. |
| Cleanup | In `BuildCleanup` as `LibraryKind.RenoDxHdr`. Protected: builds installed in any game (also for games on unplugged drives, through `install-refs.json`), per-game and default picks. Downloaded builds may go in the automatic cleanup. |
| Install | `InstalledComponent` with the add-on file and its hash, the `reshade.ini` and `Engine.ini` keys with their previous value or absent, the Engine.ini attribute change, and extras (`signature`, `mod`, `kind`, `method`, `peakNits`, `engineIni`). |
| Config | The `[renodx]` keys, Engine.ini and the peak brightness, below. There is no `TestedVersion`: the add-ons are rolling snapshots, and the catalog's per-game method data is what is checked. |
| Update check | A build with another SHA-256 in the catalog, another mod, another method, or a changed peak brightness. Reads the cached catalog; offline nothing is requested and nothing throws. |
| Docs and tests | This page; `tests/DLSSUpdater.Tests/Hdr*.cs`. |

## Which mod a game gets

`HdrPicker` (pure, `Core/HdrPick.cs`) goes through these in order and stops at the first that applies:

1. **Anti-cheat detected:** nothing. No add-on is injected into such games; the page says so.
2. **Catalog blocklist** (a flagged entry, or a `blocklist` item naming the game or the entry): nothing, with the catalog's reason.
3. **Named mod** by `GameMatcher`: overrides, then Steam AppID, then the normalised name (see catalog.md). Its file by bitness
   (`.addon64` for 64-bit, `.addon32` only when the catalog has one; unknown bitness takes x64 first). A named entry without
   a download (Nexus or Discord only) gives nothing and links its page; it does not fall back to an engine add-on. An entry that
   upstream points at the generic Unreal or Unity add-on follows the engine path below. `compat: in-progress` is shown as a note.
4. **Unreal 4 and 5, no named mod:** Unreal Extended by default; the user's switch selects the plain generic Unreal add-on
   instead. A catalog `ueExtendedOptOut` makes the plain add-on the default for that game (the user can still switch Unreal
   Extended on, with the catalog's warning shown). Both Unreal add-ons are 64-bit only: a 32-bit Unreal game gets nothing.
5. **Unity, no named mod:** the generic Unity add-on in the game's bitness (`.addon32` only when the catalog has one).
6. **Unreal Engine 3 and older, RE Engine, unknown engines:** nothing, with the reason. A game the scan took for Unreal Engine 3
   or couldn't place, but which the wiki's Unreal Extended or generic Unreal table lists under its exact normalised name, takes
   the Unreal path of step 4 instead (a stray `.u`/`.upk` file makes a UE4/5 game look like UE3).

The engine, bitness and Unreal version come from the game scan (`GameInfo.Tech`). The wiki's per-engine tables
(`engineGames`) add the Unreal Extended method and a note per game; a game is matched by its normalised name, exactly or as
"contains" (six letters or more, with the sequel guard of `GameMatcher`).

## What an install does

1. The build is downloaded into the library (mirror first, then the author) and checked against the catalog's size and SHA-256.
2. ReShade must be in the game. If it isn't, it is installed through the managed ReShade install (ReShade + add-ons mode): the game's
   ReShade build pick, the proxy name for the game's API (`ReShadeNaming`; the game's saved proxy name wins), `ReShade32.dll` for a
   32-bit game (with the `.addon32` build), the ReShade.ini template and overrides. A Vulkan game goes through the Vulkan layer when it is
   installed (`VulkanLayer.Status`), else it is refused with a line pointing to Settings → ReShade. A game with OptiScaler but no
   ReShade is not installed into; the page says what to do. ReShade 6 or newer is required.
3. The add-on goes into the folder of `[ADDON] AddonPath` in `ReShade.ini` when that is set (first entry, relative to the folder
   ReShade sits in, a trailing wildcard dropped), else next to ReShade. A path outside the game falls back to the ReShade folder.
   A file already there is backed up and put back on remove. Other RenoDX add-ons in the folder are warned about; `renodx-dlss*` is not.
4. The keys below are written; every file change, key and attribute is recorded before it is made.
5. Remove undoes exactly that, in reverse: attributes, keys (previous value back, or the key removed; a section the app added
   goes with its last key; a file the app created goes), the add-on, the original file. Anything the user changed since stays
   and is reported.

## `ReShade.ini` `[renodx]` (facts)

Source for the add-on side: `src/games/ue-extended/addon.cpp` and `src/utils/settings.hpp` of
[marat569/renodx](https://github.com/marat569/renodx) (MIT, read 2026-10-21), which is the code behind `renodx-ue-extended.addon64`.

| Key | Meaning (C = from the add-on source) | App writes |
|---|---|---|
| `Set_Path` | C: 0 "Off: fix native or Engine.ini HDR", 1 "On: upgrade SDR to HDR"; default 1; global | Unreal Extended: `0` for the native and ini methods, `1` for upgrade and for a wiki row without a method (the "SDR to HDR" rows). No wiki entry: UE4 and unknown Unreal version `1`, UE5 `0`. |
| `Upgrade_<FORMAT>` | C: 0 Off, 1 Output size, 2 Output ratio, 3 Any size; default 0; global | Empty placeholder; the one or two formats the wiki entry names get their mode (`1`/`2`/`3`). |
| `Upgrade_CopyDestinations` | C: 0 Off, 1 On; default 0 | `0` when the wiki entry says to switch it off. |
| `Upgrade_SwapChainCompatibility`, `Upgrade_UseSCRGB` | C: exist, global | Empty placeholder. |
| `ForceBorderless` | C: 0/1, default 1 | UE Extended `1`, generic: empty placeholder. |
| `PreventFullscreen`, `DumpLUTShaders`, `FxUpgradeRender` | Not read from source. These are the values the ecosystem uses (research section 3.1). | UE Extended: `1`, `0`, `1`. Generic: empty placeholders (no `FxUpgradeRender`). |
| `SettingsMode` | C: 0 Simple, 1 Intermediate, 2 Advanced; the upgrade settings are only visible from 1 or 2 | UE Extended: `2`. Generic: placeholder. |
| Unity-only placeholders | `Blit_Copy_Hack, DumpUberShaders, Force_Pipeline_Cloning, Scaling_Offset, Swapchain_Encoding, Tonemap_Offset, Use_Resource_Cloning, Use_Swapchain_Proxy`: from the research notes, not verified in the Unity add-on's source | Empty placeholders |

**Missing keys only.** A key counts as missing when the file doesn't have it or has it empty. A value the user set is never
overwritten. A key we wrote that the user changed afterwards is released: an update leaves it, a remove leaves it. Generic Unreal
and Unity get only the empty placeholders, so the keys show up in the file for the user to edit. Named mods get no `[renodx]`
keys at all (their config is their own).

Empty values: the add-on's `ReadFromConfig` falls back to the setting's default when ReShade's `get_config_value` returns false.
Whether ReShade returns false for a key with an empty value was not checked in ReShade's source; the ecosystem writes the same
placeholders, so it is assumed.

## `Engine.ini` for Unreal Extended

Only for the **ini** method (the wiki says "Engine.ini", or no wiki entry and Unreal 5). Not for native, upgrade, a wiki row
without a method, the generic add-ons, UE4 without a wiki entry, or Unity.

- **Where** (`EngineIniLocator`): the catalog's per-game path (a folder or an `.ini`, relative to `%LOCALAPPDATA%`; only inside
  AppData, Documents or the game); else the first existing `%LocalAppData%\<Project>\Saved\Config\<platform>` (also tried with
  the game folder's name); then `Documents\My Games\<Game>\Saved\Config\<platform>`; then `<Project>\Saved\Config\<platform>`
  inside the game and its sibling projects; if none exists, `%LocalAppData%\<Project>\Saved\Config\Windows` (`WinGDK` for a
  Game Pass layout) is created. `<Project>` is the folder above `Binaries`. The platform folder follows the copy, because a game
  played from two stores has both: a GDK build (`Binaries\WinGDK`) only reads `WinGDK`; another copy from the Xbox app tries
  `WinGDK`, `Windows`, `WindowsNoEditor`; every other copy `Windows`, `WindowsNoEditor`, `WinGDK`.
- **Keys** (research section 3.2): `[SystemSettings] r.AllowHDR=1, r.HDR.EnableHDROutput=1, r.HDR.Display.OutputDevice=3,
  r.HDR.Display.ColorGamut=2, r.HDR.UI.CompositeMode=1` and `[/Script/Engine.RendererSettings] r.LUT.UpdateEveryFrame=1`.
  A game whose wiki entry names its own keys (`engineIni` in the catalog, for example Black Myth: Wukong's single
  `r.HDR.EnableHDROutput=1`) gets those instead. Only missing keys are appended; existing lines, duplicates and comments are kept.
- **Read-only** is set on the file afterwards so the engine doesn't rewrite it; the attribute change is recorded and undone. A file that was
  read-only already stays read-only.
- **Exact restore**: line endings, a missing final newline and a UTF-8 byte order mark are kept through the write and the undo, so a remove gives
  back the original bytes (tested).

## Peak brightness

One global setting (Settings, nits, 80 to 10000, empty = off). When set it is written as `ToneMapPeakNits` into `[renodx-preset1]`,
`[renodx-preset2]` and `[renodx-preset3]` (C: the add-on's presets are the sections `renodx-preset1..3`, and `ToneMapPeakNits` is a
per-preset setting with default 203). It replaces what the presets hold (it is the user's own choice in this app), the previous
values come back on remove or when the setting is cleared, and changing it makes installed games show "settings changed" as an update.
The key's spelling matters: ReShade looks keys up case-sensitively (C: `ini_file.hpp`, `std::unordered_map<std::string, ...>`).
The generic Unreal and Unreal Extended add-ons read `ToneMapPeakNits`; the generic Unity add-on reads `toneMapPeakNits` (C:
`src/games/unityengine/addon.cpp` of NotVoosh/renodx-unity, read 2026-12-16). For a named or imported add-on the app reads the
add-on file and uses the spelling it holds; with both or neither it writes `ToneMapPeakNits`. A game installed before this
(3.4.x) keeps its capitalised key until the mod is removed and installed again: the app's ini edits match keys case-insensitively.

## Unverified or undecided

- Empty placeholder values (above).
- `PreventFullscreen`, `DumpLUTShaders`, `FxUpgradeRender` values and the Unity placeholders (above).
- "Upgrade Path: Off" in the wiki notes is taken as the native method (`Set_Path=0`, no Engine.ini).
- Wiki notes are free text; the generator turns the ones it recognises into `method`, `upgrades`, `copyDestinations` and `engineIni`.
  A row it gives no method is taken as the upgrade path with its `upgrades` (every such row in the 2026-12 catalog says "SDR to HDR");
  the UE4-upgrade / UE5-ini defaults are only for games the wiki doesn't list.

## Checked builds (catalog, 2026-10-21)

| Add-on | Source (licence) | Catalog version |
|---|---|---|
| `renodx-ue-extended.addon64` | marat569/renodx (MIT), mirrored | 2026-10-21-48fa2f3 |
| `renodx-unrealengine.addon64` | clshortfuse/renodx (MIT), mirrored | 2026-10-21-3250814 |
| `renodx-unityengine.addon64` / `.addon32` | NotVoosh/renodx-unity (MIT), mirrored | 2026-10-21-a284b29 / 2026-10-21-ec1bf09 |
| Named mods | each author's own URL; mirrored when its repository's licence allows | per file in `catalog.json` |

The mirror's release notes carry each mirrored file's licence and copyright notice (catalog repo README).

## Known gaps

- Games installed with OptiScaler but without ReShade are refused until ReShade is switched on in the main install.
- Unreal project folders and Engine.ini locations beyond the order above (custom launchers, Xbox `WindowsApps` paths that can't be read) fall back to the new-file path.
- `r.LUT.UpdateEveryFrame=1` (the wiki: real-time sliders from UE 5.3) is only written with the Engine.ini method. Writing it for every
  Unreal 5 game would make many more Engine.ini files read-only, so it waits for a per-game switch on the game page.

## Compared with RHI 2.9.6.10

[RHI](https://github.com/RankFTW/RHI) (ReShade HDR Installer, GPL-3.0) installs the same add-ons. Its behaviour was read in its
docs and code in December 2026 to check ours; nothing of it is copied (this app is MIT).

| Case | RHI | Here |
|---|---|---|
| Which mod | Named wiki mod, else generic Unreal (Unreal Extended by default) or Unity; a curated list of native-HDR games takes Unreal Extended even over a named mod | Same order and default. No "over the named mod" list: the catalog has no such data |
| Matching | User name mappings, exact normalised name, "game contains entry", "entry starts with game" with a sequel guard | The same, plus Steam AppID and catalog overrides first, and length guards on "contains" |
| Engine from data | Unknown or UE3 scan + listed in its Unreal database → Unreal | Same, from the wiki's Unreal tables, exact name only (fixed here) |
| Wiki row without a method | Upgrade path (`Set_Path=1`), its upgrades, no Engine.ini | Same (fixed here: UE5 games got `Set_Path=0` and Engine.ini HDR, and their upgrades were dropped) |
| No wiki entry | UE4 upgrade; UE5 and unknown version native + Engine.ini | UE4 and unknown version upgrade, UE5 native + Engine.ini: no Engine.ini edit on a guess |
| Engine.ini folder | Follows the copy's store (Game Pass `WinGDK` only, else `Windows` first) | Same (fixed here: `WinGDK` came first for every copy) |
| `r.LUT.UpdateEveryFrame` | Written for every Unreal game, with a per-game switch | Only with the Engine.ini method (Known gaps) |
| Peak brightness | Spelling per add-on, read from the add-on file | Same (fixed here: the Unity add-on never saw `ToneMapPeakNits`) |
| 32/64-bit | 32-bit file when the game is 32-bit; an add-on32-only mod is offered as the main file | 32-bit file only for a 32-bit game; no cross-bitness install |
| Blocked | Wiki unlinks, external-only links, non-game blacklist | Catalog blocklist; no add-on at all in anti-cheat games |
| Other add-ons in the folder | Duplicate downloads ("(1)") deleted | Warned about; files the app didn't place are never deleted |
| Updates | Size or SHA-256 of the author's snapshot URL | Catalog SHA-256 (hash-checked download) |
| Remove | Whole `[renodx]` section | Exactly the keys written, previous values back |
| Luma | Exact or tolerant name (edition words and brackets dropped, year guard); generic Unreal for any DirectX 11 Unreal game below UE5 | Exact normalised name ("Resident Evil 4" must not take the 2005 mod); generic Unreal on its own only for games on the Luma wiki's Unreal table, any other by hand |

Not here yet: per-game `[renodx]` values for Unity games and forced per-game keys (the catalog has only free-text notes for them),
the Source engine add-on and zip packages such as Batman: Arkham City (each a new install route), and the per-game Unreal version,
bitness and engine corrections RHI keeps in its manifest (here the user sets them on the game page).
