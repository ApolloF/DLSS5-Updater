# MFG Unlock

ReShade add-on by mavismmg that unlocks multi frame generation (DLSS-G on RTX 40, Intel XeMFG on RTX 20/30).
Open source (MIT, https://github.com/mavismmg/MFGAdaUnlock-RenoDx). Facts below come from the release notes, `README.md`,
`docs/settings.md` and the source (`src/addons/mfgunlock/addon.cpp`, `addon_dlss5.inl`, `nr_runtime.hpp`, and for the standalone
`src/addons/mfgunlock/standalone/standalone_main.cpp` and `prepare_core.py`) at tags 1.9.0, 1.11.0, 1.12.0, 1.12.1, 1.13.0 and 2.1.1; there is
nothing to probe. Re-check them for every new release.

## Checked builds

Asset `renodx-mfgunlock.addon64` on GitHub releases (tag without `v`, `ComponentStore.MfgRepo`), downloaded with the digest GitHub
publishes; since 1.12.2 also `mfgunlock-standalone.dll` (see "Two routes"). The app downloads only the newest release; imports of older
builds keep working.

| Tag | Date | SHA-256 of the asset | Config diff against the previous row |
|---|---|---|---|
| 1.9.0 | 2026-11-07 | not recorded | last build checked before this table (README, 2026-10-18 and 2026-11-07) |
| 1.10.0, 1.10.1 | 2026-11-16, 11-17 | not checked | no change to a `[RenoDX.MFGUnlock]` key the app offers; new `[DLSSG]`/`[Diagnostics]` keys (`StreamlineLog`, `HudFix`, `XmxGenerator` ...) live in `MFGAdaUnlock.ini` |
| 1.11.0 | 2026-11-22 | `f8c806fe99fa200614be0c04f0a7908dd9e2de6d28ed67bb309bcd9fb66d703b` | performance overlay (`[Overlay]`, `MFGAdaUnlock.ini`), `[DLSSG] HostGameReflex`, `[Diagnostics] CrashDump` hang dump; `[RenoDX.MFGUnlock]` table unchanged |
| 1.12.0 | 2026-11-23 | `f7cc86a84c05436409a1b7a59499ffb9d8d5cec51ed6fe0e8bb4e55885e62ebf` | DLSS 5 neural rendering (`[DLSS5]`, `[DLSS5.Looks]`, `MFGAdaUnlock.ini`), `[Diagnostics] ForceDRED`; `[RenoDX.MFGUnlock]` table unchanged |
| 1.12.1 | 2026-11-26 | `fc5afd831c1fea5b6c0ecc7a47b0a14b37d78a0f0eecbbfba72459f14a061977` | `[DLSS5] Budget` and `Silhouettes`; `[RenoDX.MFGUnlock]` table unchanged |
| 1.12.2 | 2026-12-10 | add-on `196de436b739c9099eb0f1b05471daab2a9e03c9f6a64fbda06db844eedf285c`, standalone `477d04ff2d4a8281a7ff708f01404cc31a3fee4b72f25e09862d00ca12edf2b4` | new `[RenoDX.MFGUnlock] DlssFrameGenerationPreset`; `RuntimeSelectionMode` also answers the NVIDIA app's Streamline override (same values); the standalone; floating panel (`[Panel]`), `[DLSSG] LiveSwitch`, `StreamlineFolder`, `[DLSS5] Pass2*`/`Pass3*` in `MFGAdaUnlock.ini` |
| 1.13.0 | 2026-12-15 | add-on `2495b4079892217435fad32ca70e9d86ece1fb158e8d396e30cbafe8994177dd`, standalone `6f9a1ce1ab0c8dcdc46e39f7b8af5e71c647c8cc5f77866cacab53820857725f` | `[RenoDX.MFGUnlock]` table unchanged; the standalone reads `[MFGUNLOCK] EarlyLoad` from `MFGUnlock-Core.ini` and sets it itself on RTX 20/30; Frame Warp (`[FrameWarp]`), `[Panel] WindowScale`, panel in Russian, all in `MFGAdaUnlock.ini` |
| 2.0.0, 2.1.0, 2.1.1 | 2026-12-23, 12-24 | 2.1.1: add-on `a1dcce16fad1a1abab30256109b55304cda0eb1ea44b5a898078b321814f3dc4`, standalone `5e632336e8fb909e8fbc01d6ee4452f80b21800b0c7721aa79f73173e029af87` | `[RenoDX.MFGUnlock]` keys and defaults unchanged; frame generation and DLSS for games without DLSS (`[DLSSG] AddFrameGeneration`, `[SceneFeed]`, `MFGAdaUnlock.ini`, off by default, not set up by the app); 32-bit games (`mfgunlock-32bit.zip`, not downloaded). Upstream says Windows Defender may block the standalone (`Program:Win32/Contebrew.A!ml`) |

`MfgConfig.TestedVersion` is 2.1.1. A newer build logs "newer than the tested" when it is installed. SHA-256 of 1.12.2 and 1.13.0 checked
against GitHub's published digests on 2026-12-16, of 2.1.1 on 2026-12-29. 2.x was not run in a game.

## Two routes (`MfgRoute`)

Since 1.12.2 each release has two assets and upstream says to use one or the other, never both:

- **Add-on** (`renodx-mfgunlock.addon64`): a ReShade add-on. The app's route for every game with ReShade or OptiScaler, as before.
- **Standalone** (`mfgunlock-standalone.dll`): ReShade's core (crosire, BSD-3-Clause) built with the add-on inside, placed beside the exe
  under a proxy name. `standalone_main.cpp` (1.13.0): in *active* mode the core starts with its own ini and log, `MFGUnlock-Core.ini` and
  `MFGUnlock-Core.log` beside the exe, unpacks the embedded add-on to `%LOCALAPPDATA%\MFGUnlock\core\<hash>`, loads the other `.addon64`
  files beside it (another MFG Unlock file there is skipped) and turns on a Vulkan layer for the process (`VK_ADD_LAYER_PATH`, manifest under
  `%LOCALAPPDATA%\MFGUnlock\vulkan\<hash>`). It goes *dormant* (every export forwards to the system dll, the embedded add-on is loaded into
  the other ReShade) when a ReShade module is loaded, when a file beside the exe named `dxgi`, `d3d9`, `d3d10`, `d3d11`, `d3d12`, `dinput8`,
  `opengl32`, `ddraw`, `winmm`, `version` (.dll), `ReShade64.dll` or `ReShade64.asi` contains the text `ReShadeVersion`, or when
  `MFGUNLOCK_CORE_OFF` is set. A leftover `ReShade.ini` doesn't matter, except with a registered ReShade Vulkan layer, where it only warns.

The app takes the standalone only when MFG Unlock is the only injector for the game (`MfgRoute.Availability`, `MfgRoute.Ticked`):

1. MFG Unlock on, the OptiScaler row off (ReShade + add-ons mode), the ReShade row off, no NR add-on;
2. no component of ours that runs in ReShade in the record (`MfgRoute.ReShadeComponents`: ReShade add-ons, shaders, preset, RenoDX HDR,
   ReLimiter, Display Commander, Luma, HSF, Feeder);
3. no ReShade beside the exe by upstream's rule (`MfgRoute.ReShadeBeside`), once this install has taken out the files of ours it removes
   (our ReShade proxy or `ReShade64.dll`, our OptiScaler proxy, the old standalone) and put back what they replaced;
4. the build has the dll (a standalone whose download or check fails is not kept, the tag is cached with the add-on only and the next online
   install tries again): on disk (`<cache>\mfgunlock\<tag>\mfgunlock-standalone.dll`, or imported beside the add-on as `local`), or listed
   by the release GitHub just returned (the install downloads it). Offline only what is on disk counts;
5. a free file name: the game's pick (`GameOverride.MfgStandaloneProxy`, chosen in Install location while the route is standalone), else the
   name the standalone already has while it is ours and there (so an update never moves it), else the first of `dxgi.dll`, `winmm.dll`, `dinput8.dll`, `version.dll` (upstream's README list) with no file beside the exe. Our own standalone
   counts as free; another file never does, so the route never replaces a dll (Place keeps its backup step anyway).

Otherwise the add-on route applies, unchanged: next to OptiScaler the install brings ReShade (OptiScaler loads it); in ReShade + add-ons
mode ticking MFG Unlock ticks ReShade, and an install with MFG Unlock and both injectors off still refuses. The install log and the line under
the component table say why the standalone was not possible. On the game page ticking MFG Unlock doesn't tick ReShade and unticking ReShade
leaves MFG Unlock on while the standalone is possible (`ComponentTable.Follow(..., standaloneOk)`); when it stops being possible while those
ticks take it (another build, a name taken), ReShade is ticked again and the route line says so. Method cards never take out a ReShade of
ours that is installed in the game for the standalone; only unticking the ReShade row does.

Switching: an install that brings ReShade (the ReShade row, RenoDX HDR or another add-on through `ReShadeAddonHost`, OptiScaler) takes the
standalone out before ReShade is placed (its name may be ReShade's proxy) and puts the add-on of the same build in, in the same run; with ReShade gone and the
conditions above met again, the next install swaps back and takes the add-on out. A DLSS-only update leaves either as it is.

Record: the legacy MFG fields stay (`Mfg`, `MfgTag` for both routes, so `KeepingInstalledVersions`, the cache cleanup, `KnownInstalls`
and `LegacyComponents` keep working); `MfgStandalone` names the file placed (null = add-on route), `MfgCoreIni` the keys written into
`MFGUnlock-Core.ini`. Uninstall deletes the dll and the ini when we created it, or restores the game's ini. `MFGUnlock-Core.log` and
`%LOCALAPPDATA%\MFGUnlock` are made by the dll at runtime and stay.

Downgrade: an app version before this one reads a standalone record as an MFG Unlock add-on install (it keeps `MfgStandalone` and
`MfgCoreIni` as unknown fields). If it then installs ReShade and the add-on into the game, the standalone stays beside them unless ReShade
takes its file name (then it overwrites it, as a file of its own); a standalone left there finds that ReShade and goes dormant, and finding
the add-on file beside the exe, loads nothing itself. Its uninstall still deletes the dll and the ini we created (both are in the record's
file list).

## Config files

| File | Section | Written by | Keys |
|---|---|---|---|
| the game's `ReShade.ini` (add-on route) | `[RenoDX.MFGUnlock]` | the app (Settings, game config) and the add-on's panel | below |
| `MFGUnlock-Core.ini` beside the exe (standalone route) | `[RenoDX.MFGUnlock]`, `[MFGUNLOCK]` | the app, the add-on's panel and the core (ReShade's own settings) | below; `[MFGUNLOCK] EarlyLoad` |
| `MFGAdaUnlock.ini` beside the game | `[Overlay]`, `[DLSSG]`, `[DLSS5]`, `[DLSS5.Looks]`, `[Diagnostics]`, `[Panel]`, `[XeFG]`, `[FrameWarp]` ... | the add-on's own panel only | the add-on's panel |

The add-on reads its keys with `reshade::get_config_value(nullptr, "RenoDX.MFGUnlock", ...)` (`addon.cpp` 1.13.0), which is ReShade's global
config (`ReShadeGetConfigValue` with no runtime, `source/addon.cpp` in crosire/reshade). `prepare_core.py` (1.13.0) patches the core's
`ini_file.cpp` and `dll_main.cpp` so that file is `MFGUnlock-Core.ini`, so in the standalone the same keys live there. The app writes the
`[RenoDX.MFGUnlock]` part of the ReShade profile there, merged as for `ReShade.ini` (a value the panel changed wins unless it is still ours;
keys of ours the profile dropped go while they hold our value), and never `[ADDON] LoadFromDllMain`: in the core's ini it named a stale file
(`addon.cpp` 1.13.0, `HasEarlyLoadEntry`).

The app never reads or writes `MFGAdaUnlock.ini` (see "Neural rendering" below for why that matters).

## `[RenoDX.MFGUnlock]` keys the app offers

Every key but `DlssFrameGenerationPreset` is in the documented table of 1.4.1 (the oldest README checked) and of 1.9.0, 1.11.0, 1.12.0,
1.12.1 and 1.13.0, and is read by `addon.cpp` of 1.12.1 with the same meaning, so no option needs a per-build gate: an import older than
1.4.1 is the only build that could lack one, and the app does not claim support for those. `RuntimeSelectionMode`'s documentation grew in
1.12.2 (it also answers `SL_DLSS_OVERRIDE`, the NVIDIA app's Streamline override, on with 2 and off with 1, in this game only); the values
are the same and the help topic says so. Ranges (C = stated in docs/settings.md or release notes,
D = clamp read from `addon.cpp` 1.12.1):

| Key | Default | Values the app offers | Fact |
|---|---|---|---|
| `ForceMultiplier` | 0 | 2-6 | C; D: out of range becomes 0 |
| `MaxCount` | 4 | 3-5 | C; D: clamped to 2-5 |
| `DynamicMFG` | 0 | 1 | C; priority over `ForceMultiplier`. 1.8.5+: accepts 310.9.1 or newer with Streamline 2.14 or newer, the runtime's support bit decides; validated pairs stay 310.9.1 + 2.14.1 and 310.9.16 + 2.14.16 |
| `DynamicTargetFPS` | 0 (refresh) | 60-240 | C; D: 0-1000; ignored with VSync |
| `RuntimeSelectionMode` | 0 | 1, 2 | C; D: out of range becomes 0 |
| `HDRCompatibilityMode` | 0 (Native) | 1-3 | C; D: out of range becomes 2 |
| `ReflexModeOverride` | 0 | 1-3 | C |
| `ReflexSourceFpsCap` | 0 | 60-240 | C (the number is the output cap, despite the name) |
| `ReflexVrrHeadroomEnabled` | 0 | 1 | C |
| `ReflexVrrHeadroomBasisPoints` | 100 | 50-300 | C; invalid becomes 100 |
| `RaiseFrameCeiling` | 0 | 1 | C |
| `ForceFlipMeteringOff` | 0 | 1 | C |
| `DepthEdgeGuardLevel` | 0 | 1-4 | C; D: out of range becomes 0 |
| `BoundaryArtifactMitigationMode` | 1 | 0-2 | C |
| `DlssFrameGenerationPreset` | 0 | 1-3 (A-C) | C, 1.12.2. Written only for 1.12.2 or newer and for imports (`MfgConfig.Reads`); hidden by build is a follow-up, the hint says "1.12.2 or newer". A and B: NVIDIA's runtime logs UI recomposition off/on; C undocumented |
| `[ADDON] LoadFromDllMain` | (ReShade) | `renodx-mfgunlock.addon64` | "Load MFG Unlock early"; ReShade's key, not the add-on's. Standalone route: written as `[MFGUNLOCK] EarlyLoad=1` in `MFGUnlock-Core.ini` (1.13.0 `LoadEarly()`), and the option shows in the game's MFG Unlock group instead of ReShade's |

### Not exposed

`Enabled`, `TemporalFix`, `BlackwellFrameworkKernels`, `ExperimentalAdaptiveQuality`, `AdaptiveQualityProfile` and
`AdaptiveQualityV3*`, `ThinGeometry*`, `Rtx50QualityFixes` (research or restart-only quality controls that the add-on's panel
exposes), `DlssSuperResolutionPreset`, `DlssRayReconstructionPreset` (the NVIDIA profile tab has presets), `DynamicMaxMultiplier`
(1.8.5; the NVIDIA profile tab has the driver's own ceiling), `ReflexPacingMethod` (experimental), `DynamicReflexSourceCap`,
`FixedOutputFpsCap` (legacy migration keys). `AutoEarlyLoad` and `PreAdaAdmission` are in the 1.9.0 table and gone from the 1.11.0
one (the notes do not say why). None of them is written.

## 1.11.0 to 1.12.1: what is new and what the app does with it

| Feature | Keys (file) | Default | App |
|---|---|---|---|
| Performance overlay, Shift+F10 | `[Overlay] PerfOverlay`, `PerfOverlayLevel` (0 Minimal, 1 Standard, 2 Full), `PerfOverlayCorner`, `PerfOverlayScale` (50-200), `PerfOverlayOpacity`, `PerfOverlayKey` (121 = F10), `PerfOverlayModifier` (0 none, 1 Shift, 2 Ctrl, 3 Alt) (`MFGAdaUnlock.ini`) | off | not written; named in the `comp-mfg` help topic |
| Game's own Reflex while MFG Unlock hosts Streamline | `[DLSSG] HostGameReflex` (`MFGAdaUnlock.ini`) | 1 | not written; "leave unset unless asked" |
| Crash and hang records | `[Diagnostics] CrashDump`, `ForceDRED` (`MFGAdaUnlock.ini`) | 0 | not written |
| DLSS 5 neural rendering (NR) | `[DLSS5] Enabled`, `RuntimePath`, `Network`, `Style`, `Intensity`, `LocalTone`, `LocalStructure`, `Skin`, `ProtectHud`, `Scale`, `Passes`, `Budget` (1.12.1), `Silhouettes` (1.12.1), `HookPoint`, `Motion`, `TaaFinder`, `Stability`, `PaperWhite`, `ToggleKey`, `CompareKey`, `KeyModifier`, `VramMargin`, `Coexist` (`MFGAdaUnlock.ini`) | off | never written, never turned on; named in the `comp-mfg` help topic |

## 1.12.2 and 1.13.0: what is new and what the app does with it

| Feature | Keys (file) | App |
|---|---|---|
| Standalone | `mfgunlock-standalone.dll`; `[MFGUNLOCK] EarlyLoad` (`MFGUnlock-Core.ini`, 1.13.0) | route above |
| DLSS Frame Generation preset | `[RenoDX.MFGUnlock] DlssFrameGenerationPreset` | option, 1.12.2+ |
| Floating panel, its key and size | `[Panel] Window`, `WindowKey`, `WindowModifier`, `WindowScale` (`MFGAdaUnlock.ini`) | not written |
| NVIDIA DLSS-G / XeMFG DLSS-G switch without restart | `[DLSSG] LiveSwitch` (`MFGAdaUnlock.ini`) | not written |
| Add frame generation's Streamline folder | `[DLSSG] StreamlineFolder` (`MFGAdaUnlock.ini`) | not written |
| DLSS 5 passes with their own look | `[DLSS5] Pass2*`, `Pass3*` (`MFGAdaUnlock.ini`) | never written (one-consumer rule below) |
| Reflex 2 Frame Warp (WIP, off) | `[FrameWarp]` (`MFGAdaUnlock.ini`) | not written |

## Neural rendering and the one-consumer rule

MFG Unlock 1.12.0 can run NVIDIA's DLSS 5 NR itself. It does not ship or download `nvngx_dlssnr.dll`: the user puts one beside the
game's exe (or sets `[DLSS5] RuntimePath`). It is off by default (`[DLSS5] Enabled=0`) and needs a game restart to turn on.

The app's rule (docs/advisor.md row 18: one neural consumer per game; every NR route detours the game's NGX calls) therefore holds
by construction, and this is what makes it hold:

- The app writes only `[RenoDX.MFGUnlock]` keys into `ReShade.ini`, never `MFGAdaUnlock.ini`, so `[DLSS5] Enabled` stays at the
  add-on's default (off) in everything the app installs. Tests assert that no offered option, default profile or install writes it.
- `[DLSS5] Coexist` defaults to 0: MFG Unlock's NR stands aside when another DLSS 5 mod is loaded. The detection (1.12.1
  `nr_runtime.hpp`, `Foreign()`, I: read from source) is a loaded module whose file name contains `dlss5` and `.addon` (Lecram's
  `dlss5-nr.addon64`, `renodx-dlss5.addon64`), or an NGX feature 18 (NR) created by someone else. ShortFuse's `renodx-dlss.addon64`,
  `gitc-uplift.addon64` and OptiScaler's NR do not have `dlss5` in their name, so they are caught only through the NGX create
  call, if at all. Do not rely on it: a user who turns on the DLSS 5 tab in the add-on's panel next to one of them gets two
  consumers. The `comp-mfg` help topic says so.
- Not done yet: warning at install time when a game's `MFGAdaUnlock.ini` already has `[DLSS5] Enabled=1` while another NR
  route is installed. That check belongs in `Installer`'s conflict step (`NrAddons` has no MFG route; adding one touches every
  switch over `NrAddon`).

## Dynamic MFG pairs (MfgCompat)

`MfgCompat.Pairs` holds the validated DLSS-G + Streamline pairs of the version matrix in `docs/settings.md` 1.12.1:
310.9.0 + 2.12.x (fixed MFG only), 310.9.1 + 2.14.1 (Dynamic validated on D3D12), 310.9.16 + 2.14.16 (tested with XeMFG DLSS-G in
Cyberpunk 2077; in-game validation of the rest pending). The add-on itself accepts any 310.9.1+ with Streamline 2.14+ and lets the
runtime decide, so the app's "only validated with" message is advice, not a block.

## Release notes

`ReleaseNotes.Summarize` shows the first heading and the first four top-level bullets. The 1.11.0 to 1.12.1 notes start with an
intro paragraph, then `## Performance overlay` / `## DLSS 5 tab` / `## DLSS 5` with a bullet list: the summary is that heading plus
those bullets (`ReleaseNotesTests`, MFG notes).

## Licence

MIT (c) 2026 ImDreamt; redistribution is allowed, and the app downloads the asset from the author's GitHub release.
