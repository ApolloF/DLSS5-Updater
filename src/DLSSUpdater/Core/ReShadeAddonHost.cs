using DLSSUpdater.Scan;

namespace DLSSUpdater.Core;

/// <summary>The words an add-on component uses when ReShade isn't ready for it: what it is called in a sentence, and the version complaint.</summary>
/// <param name="NeedsReShade6">The message when the installed ReShade is older than <paramref name="Minimum"/>.</param>
/// <param name="Minimum">The oldest ReShade the add-on works with; null = 6.0, the first with full add-on support.</param>
public sealed record AddonPurpose(string Name, string NeedsReShade6, Version? Minimum = null)
{
    public static readonly Version AddonSupport = new(6, 0);

    public bool Allows(Version? reshade) => reshade is null || reshade >= (Minimum ?? AddonSupport);
}

/// <summary>
/// Makes sure a game has ReShade with add-on support before an add-on component goes in (the RenoDX HDR mod, the frame limiters):
/// the managed ReShade install runs when the game has none, but not beside OptiScaler, where the user decides about ReShade.
/// </summary>
public sealed class ReShadeAddonHost(ComponentStore store, Installer installer)
{
    public async Task EnsureAsync(GameInfo game, string targetDir, HdrReShade setup, AddonPurpose purpose, IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        var m = InstallManifest.Read(targetDir);
        if (m is { ReShade: true })
        {
            CheckVersion(targetDir, m, purpose);
            return;
        }
        if (m is { Opti: true })
            throw new InvalidOperationException(Loc.F("OptiScaler_is_installed_here_without_ReShade", purpose.Name));
        var target = ReShadeNaming.Resolve(game.Effective, optiScalerLoads: false, setup.Proxy, DxvkDlls.InstalledIn(m));
        if (target.VulkanLayer && !VulkanLayer.Status(installer.VulkanHost).IsInstalled)
            throw new InvalidOperationException(Loc.T("This_game_renders_with_Vulkan_which"));
        Log.Info($"{game.Name}: no ReShade yet, installing it as {target.Display} (ReShade + add-ons) for {purpose.Name}");
        var o = new InstallOptions
        {
            Mode = InstallMode.ReShadeOnly,
            ReShade = true,
            Proxy = target.DllName ?? ReShadeNaming.Default,
            ReShadeVulkan = target.VulkanLayer,
            ReShadeBuildPick = setup.BuildPick,
            ReShadeOverrides = setup.Overrides ?? [],
            ReShadeTemplate = setup.Template ?? [],
            // MFG Unlock stays at the build the game has (a standalone becomes that build's add-on); one that left the cache takes the newest.
            Mfg = m?.Mfg == true,
            KeepMfg = m?.Mfg == true,
            MfgTag = m?.MfgTag is { } mfgTag && ComponentStore.HasMfg(mfgTag) ? mfgTag : null,
            DlssNr = m?.DlssNr == true,
            DlssNrId = m?.DlssNrId,
            Streamline = m?.Streamline == true && game.Streamline.Count > 0,
        };
        await installer.InstallAsync(game, targetDir, o, progress, ct);
        CheckVersion(targetDir, InstallManifest.Read(targetDir), purpose);
    }

    private void CheckVersion(string targetDir, InstallManifest? m, AddonPurpose purpose)
    {
        if (m is null) return;
        // Through the Vulkan layer the game holds no dll: the library build the record names is what runs.
        var version = m.ReShadeVulkan
            ? store.ReShadeBuildFor(m.ReShadeId)?.ParsedVersion
            : FileUtil.ReadVersion(Path.Combine(targetDir, m is { Mode: InstallMode.ReShadeOnly, Proxy: { } p } ? p : ComponentStore.ReShadeFile));
        if (!purpose.Allows(version))
            throw new InvalidOperationException(purpose.NeedsReShade6);
    }
}
