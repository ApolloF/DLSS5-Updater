# OptiScaler (mainline)

[optiscaler/OptiScaler](https://github.com/optiscaler/OptiScaler): the upstream project the F5 fork is based on, without DLSS neural
rendering. Open source, so the facts below come from the release asset, its `OptiScaler.ini` and `setup_windows.bat`. The app's rules for it
are `OptiSources.Mainline` (`Core/OptiSources.cs`).

## What the user gets

A second build in the OptiScaler pickers (Settings default and each game's pick) next to F5: "OptiScaler (mainline) v0.9.5 · download".
**F5 stays the default**: "Newest" follows F5, nothing installs mainline unless it is picked, and a pick of it is kept like any other
build pick. Mainline has no `[DlssNr]`, `[F5Low]` or `[MFGUnlock]` sections, so the options that need them are hidden while it is the
build in use and the install doesn't write them. Mainline OptiScaler still takes over the game's NGX calls (as `docs/advisor.md` row 18 says of
stock OptiScaler), so next to an NR add-on (RenoDX DLSS, Lecram, GITC Uplift) it gets the same "one neural consumer" warning as F5 does; MFG Unlock
and ReShade work beside it as before.

## Source and verification

- Releases of `optiscaler/OptiScaler` on GitHub; asset `Optiscaler_<version>-final.<date>[.<label>].7z` (a letter after the version, `._Reup`
  and `._MM` also occur). Nightlies are pre-releases without that name and never match.
- GitHub publishes a SHA-256 digest for the asset; the download is refused without one or on a mismatch (`ComponentStore.VerifyAsync`).
- The 7z is read with SharpCompress (already used for DXVK). Every entry must stay inside the package folder, or the extraction fails whole.
- The app tag is `v0.9.5-main` (suffix `-main`), so its cache folder, install record and picks stay apart from F5's `-f5`.
- Only the newest release is offered; older ones appear once they are in the library (kept like F5's: the newest two per source by default).

## Checked builds

| Tag | Asset | Checked | Notes |
|---|---|---|---|
| **v0.9.5** (2026-11-16, "the last 0.9 release"; v10 only exists as the `nightly` pre-release) | `Optiscaler_0.9.5-final.20261116.7z`, 70 MB | yes, 2026-12-02 (tested tag v0.9.5) | Real download, digest check, install into a test folder and uninstall pass (`IntegrationTests`). Not run in a game. |

## Package layout (v0.9.5)

Flat, as `setup_windows.bat` expects it next to the game's exe: `OptiScaler.dll` (the proxy), `OptiScaler.ini`, `fakenvapi.dll`/`.ini`,
`dlssg_to_fsr3_amd_is_better.dll`, `amd_fidelityfx_*.dll`, `libxess*.dll`, `libxell.dll`, `D3D12_Optiscaler\D3D12Core.dll`, `Licenses\`, the setup
scripts and a readme. The install (`Installer.InstallOpti`, `PlaceLooseFiles`):

- `OptiScaler.dll` becomes the chosen proxy name; `OptiScaler.ini` is merged like F5's (only keys the build has are written).
- Every other top-level file except the setup scripts, `!!…txt` and `.md`/`.txt` files is placed beside the exe, recorded
  (`InstallManifest.OptiLoose`) and backed up if the game has a file of that name (mainline replaces the game's own `libxess.dll` and
  FidelityFX dlls by design). `D3D12_Optiscaler` and `Licenses` are mirrored like F5's folders (the licence `.md` files stay).
- Updating to another mainline build removes a loose file the new build no longer has. Uninstall puts everything back.
- **Switching** between F5 and mainline takes the other build's own files out first (F5: its `OptiScaler\` folder and the NR forwarder;
  mainline: the loose files and `D3D12_Optiscaler`), then installs the chosen one. `OptiScaler.ini` is kept and merged, and keys the new build
  lacks that the app had written are removed again.

## Keys the app doesn't write for mainline

Whole sections `[DlssNr]`, `[F5Low]`, `[MFGUnlock]`, `[Memory]`; `[DLSSG] AdaMfgUnlock/AmpereMfgUnlock/Preset`, `[XeSS] UnrealDepth` and the F5 `[HDR]`
output keys (mainline's `[HDR]` has `ForceHDR`, `UseHDR10`). Menu, plugin (`LoadReshade`) and hotfix keys exist in both.

## Not verified

Mainline OptiScaler in a real game (menu key, ReShade loading, frame generation), and whether the settings the app shows for both builds
read the same in 0.9.5 as in F5 (the keys exist; their meaning was not compared option by option). 0.9.5 is in maintenance mode upstream.
