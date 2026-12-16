using System.Collections.Concurrent;
using System.Text;

namespace DLSSUpdater.Core;

/// <summary>
/// Where MFG Unlock goes in a game. The add-on route (<see cref="ComponentStore.MfgFile"/>, loaded by ReShade) is the default; since 1.12.2
/// the release also has <see cref="ComponentStore.MfgStandaloneFile"/>, ReShade's core with the add-on inside, placed beside the exe under a
/// proxy name for games without ReShade. Upstream: use one or the other, never both (src/addons/mfgunlock/standalone/standalone_main.cpp
/// at 1.13.0, docs/addons/mfg-unlock.md). The standalone is used only when MFG Unlock is the only injector the game gets: ReShade and
/// OptiScaler unticked, no ReShade add-on of ours in the game, no ReShade beside the exe, a build that has the dll and a free file name.
/// </summary>
public static class MfgRoute
{
    /// <summary>The standalone's own ini beside the exe: ReShade's core reads it instead of ReShade.ini, and the add-on its keys with it.</summary>
    public const string CoreIni = "MFGUnlock-Core.ini";
    /// <summary>The standalone's section in <see cref="CoreIni"/>; 1.13.0 reads <c>EarlyLoad</c> there.</summary>
    public const string CoreSection = "MFGUNLOCK";
    public const string EarlyLoadKey = "EarlyLoad";

    /// <summary>The names upstream's README offers for the standalone, in the order the app tries them.</summary>
    public static readonly IReadOnlyList<string> ProxyNames = ["dxgi.dll", "winmm.dll", "dinput8.dll", "version.dll"];

    /// <summary>The files the standalone looks at beside the exe for another ReShade (kProxyNames in standalone_main.cpp).</summary>
    public static readonly IReadOnlyList<string> ReShadeNames =
        ["dxgi.dll", "d3d9.dll", "d3d10.dll", "d3d11.dll", "d3d12.dll", "dinput8.dll", "opengl32.dll", "ddraw.dll", "winmm.dll", "version.dll", "ReShade64.dll", "ReShade64.asi"];

    /// <summary>What upstream's check finds in a ReShade build: the export name, as plain text in the file.</summary>
    internal const string ReShadeMarker = "ReShadeVersion";

    /// <summary>The components of ours that run inside ReShade: with one of them in the game, ReShade stays and MFG Unlock is its add-on.</summary>
    public static readonly IReadOnlyList<string> ReShadeComponents =
    [
        ComponentRegistry.ReShadeAddons, ComponentRegistry.ReShadeShaders, ComponentRegistry.ReShadePreset, ComponentRegistry.RenoDxHdr,
        ComponentRegistry.ReLimiter, ComponentRegistry.DisplayCommander, ComponentRegistry.Luma, ComponentRegistry.Hsf, ComponentRegistry.Feeder,
    ];

    /// <summary>The route for a game: <see cref="Proxy"/> is the file name the standalone goes in as, null for the add-on route; <see cref="Reason"/> says why not.</summary>
    public sealed record Choice(string? Proxy, string? Reason)
    {
        public bool Standalone => Proxy is not null;
    }

    /// <summary>The ticks that ask for the standalone: MFG Unlock alone, with OptiScaler (the mode), ReShade and the ReShade add-ons off.</summary>
    public static bool Ticked(InstallOptions o) => o.Mfg && o.ReShadeOnly && !o.ReShade && !o.RenoDx && !o.Lecram && !o.Uplift;

    /// <summary>
    /// The conditions that don't depend on the ticks: a build with the standalone (<paramref name="hasStandalone"/>), no ReShade component of
    /// ours in the record, no ReShade beside the exe once this install has taken out what is ours, and a free file name
    /// (<paramref name="wanted"/>, or the first free of <see cref="ProxyNames"/>).
    /// </summary>
    public static Choice Availability(string dir, InstallManifest? m, bool hasStandalone, string? tag, string? wanted)
    {
        if (!hasStandalone)
            return new(null, tag is null or ComponentStore.LocalMfgTag ? Loc.T("MFG_standalone_no_build") : Loc.F("MFG_standalone_no_build_tag", tag));
        if (m?.Components.FirstOrDefault(c => ReShadeComponents.Contains(c.Id, StringComparer.OrdinalIgnoreCase)) is { } hosted)
            return new(null, Loc.F("MFG_standalone_reshade_component", ComponentRegistry.Find(hosted.Id)?.Name ?? hosted.Id));
        if (ReShadeBeside(dir, m) is { } reshade)
            return new(null, Loc.F("MFG_standalone_reshade_beside", reshade));
        return PickProxy(dir, m, wanted);
    }

    /// <summary>The route an install with <paramref name="o"/> takes: the standalone when the ticks ask for it and <see cref="Availability"/> allows it.</summary>
    public static Choice For(InstallOptions o, string dir, InstallManifest? m, bool hasStandalone, string? tag, string? wanted) =>
        Ticked(o) ? Availability(dir, m, hasStandalone, tag, wanted) : new(null, null);

    /// <summary>
    /// The file name for the standalone: <paramref name="wanted"/>, else the name it has now (ours and there), else the first of
    /// <see cref="ProxyNames"/> with no file beside the exe.
    /// A file this install takes out (the standalone or the proxy of ours) counts as free, unless it put back an original there. Never a
    /// name another file holds.
    /// </summary>
    public static Choice PickProxy(string dir, InstallManifest? m, string? wanted)
    {
        // Auto keeps the name the standalone already has while it is ours and there, so an update never moves it.
        if (wanted is null && m?.MfgStandalone is { } current && ProxyNames.Contains(current, StringComparer.OrdinalIgnoreCase)
            && File.Exists(Path.Combine(dir, current)) && Entry(m, dir, Path.Combine(dir, current)) is { } rel && m.Owns(rel))
            return new(current, null);
        if (wanted is not null)
            return !ProxyNames.Contains(wanted, StringComparer.OrdinalIgnoreCase) ? new(null, Loc.F("MFG_standalone_name_unknown", wanted))
                : After(dir, m, wanted) is null ? new(wanted, null) : new(null, Loc.F("MFG_standalone_name_taken", wanted));
        foreach (var name in ProxyNames)
            if (After(dir, m, name) is null) return new(name, null);
        return new(null, Loc.F("MFG_standalone_no_free_name", string.Join(", ", ProxyNames)));
    }

    /// <summary>
    /// The name of a ReShade beside the exe, by upstream's rule (a file under one of <see cref="ReShadeNames"/> holding "ReShadeVersion"),
    /// as it will be after this install takes out the files of ours; null when there is none. Our own standalone never counts.
    /// </summary>
    public static string? ReShadeBeside(string dir, InstallManifest? m = null)
    {
        foreach (var name in ReShadeNames)
        {
            if (name.Equals(m?.MfgStandalone, StringComparison.OrdinalIgnoreCase)) continue;
            if (After(dir, m, name) is { } path && Contains(path, ReShadeMarker)) return name;
        }
        return null;
    }

    /// <summary>
    /// The file at <paramref name="name"/> once a standalone install has taken out what is ours there (the standalone, the proxy of our
    /// ReShade or OptiScaler, ReShade64.dll): the original it put back, or nothing; any other file as it is. Null = the name is free.
    /// </summary>
    internal static string? After(string dir, InstallManifest? m, string name)
    {
        var full = Path.Combine(dir, name);
        if (m is not null && Going(m, name) && Entry(m, dir, full) is { } rel && m.Owns(rel))
            return m.BackupOf(rel) is { } b && Path.Combine(InstallManifest.BackupDirFor(dir), b.Backup) is var backup && File.Exists(backup) ? backup : null;
        return File.Exists(full) ? full : null;
    }

    /// <summary>The files of ours under that name a standalone install takes out (<c>Installer</c>: the injectors off, the old standalone).</summary>
    private static bool Going(InstallManifest m, string name) =>
        name.Equals(m.MfgStandalone, StringComparison.OrdinalIgnoreCase)
        || name.Equals(ComponentStore.ReShadeFile, StringComparison.OrdinalIgnoreCase)
        || name.Equals(m.Proxy, StringComparison.OrdinalIgnoreCase) && (m.Mode == InstallMode.ReShadeOnly ? m.ReShade : m.Opti);

    private static string? Entry(InstallManifest m, string dir, string full)
    {
        try { return InstallManifest.Entry(full, dir, FileUtil.Normalize(Path.Combine(dir, m.RootRel))); }
        catch (Exception ex) when (ex is UnsafeManifestException or ArgumentException or NotSupportedException) { return null; }
    }

    private static readonly ConcurrentDictionary<string, (long Length, DateTime Written, bool Found)> Seen = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The file holds <paramref name="text"/> as ASCII (files over 256 MB are skipped, as upstream does). Remembered per size and write time.</summary>
    internal static bool Contains(string path, string text)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length == 0 || info.Length >= 256L << 20) return false;
        var key = info.FullName + "|" + text;
        if (Seen.TryGetValue(key, out var known) && known.Length == info.Length && known.Written == info.LastWriteTimeUtc) return known.Found;
        var found = false;
        try { found = Scan(path, Encoding.ASCII.GetBytes(text)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Info($"  {path}: not readable ({ex.Message})"); }
        Seen[key] = (info.Length, info.LastWriteTimeUtc, found);
        return found;
    }

    private static bool Scan(string path, byte[] needle)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
        var buffer = new byte[(1 << 20) + needle.Length];
        var kept = 0;
        int read;
        while ((read = stream.Read(buffer, kept, buffer.Length - kept)) > 0)
        {
            var length = kept + read;
            if (buffer.AsSpan(0, length).IndexOf(needle) >= 0) return true;
            // The tail that could start a match across the chunk boundary goes to the front.
            kept = Math.Min(needle.Length - 1, length);
            buffer.AsSpan(length - kept, kept).CopyTo(buffer);
        }
        return false;
    }
}
