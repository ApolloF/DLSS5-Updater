# GITC Uplift

ReShade add-on by ghostinthecamera that runs DLSS-NR (`nvngx_dlssnr.dll`, not shipped with it) on the game image.
Open source (MIT): https://github.com/ghostinthecamera/GITC-Uplift. Facts below come from the source at commit e1681d1
(v1.6.2, 2026-10-22); file:line references are into that tree. Re-check them for every new release.
v1.4.2 → v1.6.2 changed no existing key, default or range; it added `AllowCrossQueuePasses` (1.5.0) and the hidden
`Language` (1.5.0), and the package layout and `SHA256SUMS.txt` stayed the same.
v2.0.0 (2026-11-12, mostly a refactor; file:line references below are still from v1.6.2) kept every key the app writes and
the package layout (plus `Addons/GITC-Uplift/Put nvngx_dlssnr.dll here.txt`, which the app does not extract). Changes that
matter here: `SHA256SUMS.txt` now uses the binary-mode marker (`<hash> *<name>`) and lists every packaged file; the new
`StartEnabled` key (default 0) makes every session start with NR off, writing `Enabled=0` back at start
(`src/addon/host_common.hpp`, `ApplyStartEnabled`); and Uplift now runs beside a DLSS 5 game's own `nvngx_dlssnr.dll`
instead of refusing to start.

v2.1.0 (2026-11-26; upstream retired 2.0.0 as "should not be used") fixes that probe crash (see below) and checked against 2.0.0: `reshade_config_store.cpp`,
`dlss_settings.cpp` and the package layout are identical (same three add-on files, `Uplift.fx`, `UpliftMask.fx`, `SHA256SUMS.txt` in binary mode; real download,
hash check, install and uninstall pass in `IntegrationTests`). One new key, **not exposed in the app yet**: `HideHudless` (ADVANCED, default on: hide the HUD-less
image from frame generation when NR can't use it; only matters with NR before or after frame generation). `UICorrection` On now also works at Before Framegen
(was "may not work"). Tested version: 2.1.0.

## Known issue: Before FG probe (1.8.0 to 2.0.0)

From 1.8.0, Uplift's Before FG start-up probe (`streamline_present.cpp`, `Poll`) creates a DXGI factory through Streamline's
own `CreateDXGIFactory1` export and hooks it, whatever the settings. When another layer also wraps Streamline's factory
(MFG Unlocker, or Unreal's FSR plugin with `r.FidelityFX.FI.OverrideSwapChainDX12=1`), DLSS-G's hooks run twice and the game
faults at swap-chain creation: Phantom Blade Zero (2026-11-26) crashed in `dxgi.dll` with Uplift, `sl.interposer.dll` and
NVIDIA's OTA `sl_dlss_g_override` on the stack, with and without MFG Unlock. Upstream issues 18 and 26; fixed in 29f0d43
("Probe Streamline's factories without calling its export"), after 2.0.0 and shipped in 2.1.0. Avatar: Frontiers of Pandora runs 2.0.0 fine.
The app warns at install for 1.8.0 to 2.0.0 and names 1.7.0, the last build without the probe, as the per-game pick.

## Release package

- Asset `GITC-Uplift-<version>.zip` plus `SHA256SUMS.txt` on GitHub releases (tag `v<version>`).
- Files: `gitc-uplift.addon64`, `gitc-uplift.addon32`, `gitc-uplift-helper64.exe`, `Uplift.fx`, `UpliftMask.fx`.
- Install (README): the add-on files and a `GITC-Uplift\` folder go into ReShade's add-on folder (game folder unless
  `[ADDON] AddonPath` says otherwise); the `.fx` files go into ReShade's shader folder. The README says to delete old
  `uplift.addon64` / `uplift.addon32` / `uplift-helper64.exe` when updating; the code has no rename migration.
- Needs the ReShade build with full add-on support. Vulkan and OpenGL need ReShade 6.8+.
- Version: `CMakeLists.txt:2` (`project(uplift VERSION 1.6.2)`), logged at load. Add-on name "GITC Uplift".
- State folder `%LOCALAPPDATA%\Uplift` (or env `UPLIFT_STATE_DIR`).

## Runtime (nvngx_dlssnr.dll) lookup

`environment.cpp:22-41`: if `SnippetPath` is set, only that path (relative = game folder). Otherwise
`<addon dir>\GITC-Uplift\`, then `<addon dir>\`, then the game folder. A copy mapped from the game folder is blocked
(`addon.cpp:1764-1773`; on RTX 50 NVIDIA's DLSS loads that copy first). So the app puts the dll in `GITC-Uplift\`.
README: NR 310.8 tested for older RTX cards; 310.9.16 experimental, kernels for RTX 50 only; network preset B needs 310.9.16.

## Helper process

`gitc-uplift-helper64.exe` next to the add-on runs NR for: 32-bit games (`gitc-uplift.addon32`, always), D3D9 games in
the 64-bit add-on, Vulkan with `VulkanNr=2`, 32-bit D3D12. 32-bit games still use the 64-bit `nvngx_dlssnr.dll`.

## Conflicts

- Refuses to run while a module named `renodx-dlss.addon64`, `renodx-dlss.addon`, `renodx-dlss5.addon64` or
  `renodx-dlss5.addon` is loaded (`environment.cpp:73-82`); `renodx-dlssfix` does not count. That covers ShortFuse's add-on
  and Lecram's v10 file; Lecram v11 (`dlss5-nr.addon64`) is caught at run time instead (env marker
  `RENODX_DLSS5_NR_RUNTIME_LOADED`, live foreign NGX NR features, or the dll already mapped), only when `ForeignNr=0` (Yield).
- No OptiScaler code. OptiScaler's own NR (if any) would count as a foreign NR producer.

## ReShade.ini `[Uplift]`

Read/write through ReShade's config API (`reshade_config_store.cpp`). Bools `1`/`0` (also `true`/`false` on read); choices
are the enum index; out-of-range or unreadable values keep the default with a warning; floats clamp after overlay edits.
`ConfigVersion` = 3 (written on save). Migration: `< 3` and `InputExposure=Game` → Auto. `Enabled` is re-read every second.

Main keys (default; range; values). H = hidden in the overlay.

| Key | Default | Range / values |
|---|---|---|
| Enabled | 0 | bool; overlay "Enable" |
| StartEnabled | 0 | bool (2.0.0+); 0 = forced off at every game start |
| EnableKey | 0 | VK code 0-255, 0 = none |
| Intensity | 1.0 | 0-10 (slider 0-1) |
| Style | 0 | 0 Style A, 1 B, 2 C |
| Preset | 1 | 0 Runtime default, 1 A: Legacy, 2 B: Small FP8 (needs NR 310.9.16) |
| PassCount | 1 | 1-10 |
| ResolutionMode | 0 | 0 Full, 1 Quality 67%, 2 Balanced 58%, 3 Performance 50%, 4 Match game, 5 Custom |
| ResolutionScale | 100 | 25-100 (Custom %) |
| Source | 0 | NR stage: 0 Auto, 1 After DLSS, 2 Present |
| PreUpscale | 0 | bool; before upscaling (experimental) |
| ResolutionAfterDlss / ResolutionPresent | 0 | as ResolutionMode |
| ResolutionScaleAfterDlss / ResolutionScalePresent | 100 | 25-100 |
| KeepFacesAfterDlss / KeepFacesPresent | 0 | bool |
| LocalStructure / LocalTone | 1.0 | 0-1 |
| AutoMask | 1 | bool; Character mask |
| SkinStructure | 1.0 | 0-1, -1 = follow Structure |
| KeepFaces | 0 | bool (one extra NR run per frame) |
| FaceProtection | 0 | 0-1 |
| LightingScale | 2.5 | 0.5-10 (% of height) |
| Mask | 0 | 0 Auto (UPLIFT_MASK), 1 Off |
| MaskBlendMode | 1 | 0-3; NR 310.9.16 only; value meanings undocumented |
| UICorrection | 0 | 0 Auto, 1 Off, 2 On |
| MotionVectors | 0 | 0 Auto, 1 DLSS, 2 Launchpad, 3 None, 4 Lumenite |
| Upsampling | 1 | 0 Classic, 1 Edge-aware |
| PresentWithFrameGen | 0 | bool; NR at Present also runs on generated frames (3-4x per game frame at 3x/4x FG); overlay asks before enabling |
| AllowCrossQueuePasses | 0 | bool (1.5.0+); experimental, 64-bit D3D12 only: a DLSS-stage pass and a later Present pass on different GPU queues; with FG also needs PresentWithFrameGen; overlay asks before enabling |
| Encoding | 0 | 0 Auto, 1 Linear BT.709, 2 sRGB, 3 BT.2100 PQ, 4 scRGB, 5 scRGB-nl |
| DiffuseWhiteNits | 0 | 0 = auto, else 48-500 |
| TransferStrength / ColorStrength | 1.0 | 0-1 |
| InputExposure | 0 | 0 Auto, 1 Game, 2 Metered, 3 Manual |
| AutoExposureMode | 0 | 0 Blend, 1 Switch (only with InputExposure Auto) |
| AutoExposureBlend | 0.8 | 0-1 (game exposure 0 … Uplift meter 1) |
| ExposureAdapt | 1 | 0 Off, 1 Smooth |
| AdaptBrighterStops / AdaptDarkerStops | 2 / 0.7 | 0.1-20 stops/s |
| LinearUnitNits | 0 | 0 = auto, else 1-10000 |
| SourcePrimaries | 0 | 0 Auto, 1 BT.709, 2 BT.2020, 3 AP1 |
| NeuralTransfer | 0 | 0 Bounded ratio, 1 Consistent |
| ChromaClamp | 0 | 0-3 stops, 0 = off |
| NearBlackGuard | 0 | bool |
| GraceSeconds | 5 | 0-60 |
| BudgetMarginMB | 0 | 0-65536 MiB, 0 = auto (512) |
| VramCheck | 0 | 0 Careful, 1 Relaxed, 2 Off |
| AutoResume / AutoRetry | 1 | bool |
| ShowNvIndicator | 0 | bool, from next load |
| LogLevel | 2 | 0 Error, 1 Warning, 2 Info, 3 Debug |
| SnippetPath | empty | runtime path, from next game start |
| NgxHooks | 0 | 0 Auto, 1 Off (safe mode: Present only), from next start |
| ForeignNr | 0 | 0 Yield, 1 Observe |
| VulkanNr | 0 | 0 Native, 1 Direct3D 12, 2 Helper |
| UseD3D9Ex | 0 | bool, from next start; exclusive fullscreen becomes borderless |
| ChainedHistory | 1 | bool (diagnostic) |
| StateRestore | 0 | 0 Full, 1 Minimal |
| MotionScaleX / MotionScaleY | 1 | -4..4 |

Look ("Shape result") keys, all shown: `ShapeResult` 0, `EditStrength` 1 (0-2), `Brighten`/`Darken`/`ResultColor`/
`HueShift`/`Shadows`/`Midtones`/`Highlights`/`LargeScaleTone`/`FineDetail` 1 (0-2), `MaxBrighten`/`MaxDarken` 0 (0-3 stops),
`MaxColorChange` 0 (0-0.5), `DetailRadius` 2 (0.25-10), `HaloSuppression` 0 (0-1), `Stabilize` 0 (Off/Static/Motion),
`StabilizeMs` 250 (16-2000), `StabilizeDetail` 0.

Face mask (advanced): `ShowFaceMask` 0, `FaceMaskThreshold` 1.5 (0-10), `FaceMaskFull` 6 (1-30), `FaceMaskStrength` 2
(0.5-4), `FaceMaskSoftness` 0.5 (0.1-2), `FaceEdgeFalloff` 0.15 (0.05-1), `FaceLightingDensity` 0.3 (0.05-1),
`FaceFillSkin` 1, `FaceFillRadius` 3 (0.5-10), `FaceFillTolerance` 0.04 (0.005-0.2), `FaceSpeckSize` 2 (0-3 px, 0 off).

Per pass 2..10: `Pass<N>FollowPass1` 1, `Intensity`, `Style`, `LocalTone`, `LocalStructure`, `SkinStructure`, `AutoMask`,
`TransferStrength`, `ColorStrength`, `Stage` (0 Same as previous, 1 Before upscaling, 2 After DLSS, 3 Present), `Preset`
(0 inherit, 1 Legacy, 2 Small FP8). Pass rows are not saved while `FollowPass1=1`.

Hidden / no effect: `Language` (1.5.0+, 0 English, 1 Simplified Chinese; set from the overlay's top-right selector), `DLSSQualityMode`, `DLSSPreset*`, `DLSSAutoExposure`, `PedestalRemoval`, `DepthDirection`,
`GlobalTone`, `Performance`, `AdjustVulkanDevices`, `AdjustVulkanDevicesForNgx`, `VulkanNativeNr`,
`DiagnosticRemoveDevice`, `DlssPlacementBlocked` (bookkeeping latch), `ConfigVersion`. The app does not write these.

## App

DLSS5 Updater installs the x64 add-on, helper and both effects, writes `[Uplift] Enabled=1`, and places the NR runtime
from the NR library (downloaded from the catalog mirror or imported) in `GITC-Uplift\nvngx_dlssnr.dll`. ReShade + add-ons mode is required; other NR
routes are displaced and restored on uninstall. Releases newer than tested v2.0.0 warn in the log. `StartEnabled` is
exposed with Uplift's default (off), so from 2.0.0 the user turns NR on in-game unless they switch it on.

The app exposes the main stage, resolution, strength, face protection, exposure, compatibility (including cross-queue passes) and diagnostics options.
The look/shape keys, advanced face-mask keys, per-pass keys, HDR detail keys and hidden keys remain in the in-game
GITC Uplift tab. `SnippetPath` is not exposed: the app uses Uplift's default runtime lookup folder. Numeric dropdowns
provide common values; other values within the documented ranges can be entered in Advanced.
