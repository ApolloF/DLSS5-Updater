using System.IO.Compression;

namespace DLSSUpdater.Core;

public sealed partial class ComponentStore
{
    internal static ReleaseInfo? UpliftRelease(IEnumerable<GhRelease> releases)
    {
        foreach (var r in releases.Where(r => !r.Draft).OrderByDescending(r => r.PublishedAt))
        {
            var name = $"GITC-Uplift-{r.TagName.TrimStart('v', 'V')}.zip";
            var zip = r.Assets.FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (zip is null) continue;
            var files = new List<(string, string, string?)> { (zip.Name, zip.Url, zip.Sha256) };
            if (r.Assets.FirstOrDefault(a => a.Name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase)) is { } sums)
                files.Add((sums.Name, sums.Url, null));
            return new ReleaseInfo { Tag = r.TagName, Published = r.PublishedAt, Prerelease = r.Prerelease, Notes = r.Body, Stale = r.Stale, Files = files };
        }
        return null;
    }

    private async Task<ReleaseInfo?> ResolveUpliftAsync(CancellationToken ct) =>
        UpliftRelease(await _gh.GetReleasesAsync(UpliftRepo, 10, ct));

    internal static void VerifyUplift(string zip, string assetName, string? sums)
    {
        if (sums is null) return;
        // sha256sum format: "<hash>  <name>", or "<hash> *<name>" in binary mode (2.0.0+); names may contain spaces.
        var hash = sums.Split('\n').Select(l => l.Trim().Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries))
            .Where(parts => parts.Length == 2)
            .FirstOrDefault(parts => parts[1].TrimStart().TrimStart('*').Equals(assetName, StringComparison.Ordinal))?[0];
        if (hash is null || hash.Length != 64 || !hash.All(Uri.IsHexDigit)
            || !FileUtil.Sha256(zip).Equals(hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(Loc.F("SHA256SUMS_verification_failed", assetName));
    }

    internal static void ExtractUplift(string zip, string pkg)
    {
        using var archive = ZipFile.OpenRead(zip);
        foreach (var rel in UpliftFiles)
        {
            var source = rel.StartsWith(ShaderDir, StringComparison.OrdinalIgnoreCase)
                ? "Shaders/" + Path.GetFileName(rel) : "Addons/" + rel;
            var entry = archive.Entries.FirstOrDefault(e => e.FullName.Replace('\\', '/').Equals(source, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidDataException(Loc.F("GITC_Uplift_missing_from_the_package", source));
            var dest = Path.Combine(pkg, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            entry.ExtractToFile(dest, true);
        }
    }

    public async Task<string> EnsureUpliftAsync(string? tag, IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        var r = CachedOrNewest(Component.Uplift, tag, Uplift, "GITC Uplift")
            ?? throw new InvalidOperationException(Loc.T("GITC_Uplift_release_unknown_offline_and"));
        var dir = TagDir(Component.Uplift, r.Tag);
        var pkg = Path.Combine(dir, "pkg");
        await _locks[Component.Uplift].WaitAsync(ct);
        try
        {
            if (IsCached(Component.Uplift, r.Tag) && UpliftFiles.All(f => File.Exists(Path.Combine(pkg, f)))) return pkg;
            var marker = Path.Combine(dir, CompleteMarker);
            if (File.Exists(marker))
            {
                File.Delete(marker);
                ReleasesChanged();
            }
            if (r.FromCache) throw new InvalidOperationException(Loc.T("Cached_GITC_Uplift_files_are_incomplete"));
            var (name, url, _) = r.Files[0];
            var zip = Path.Combine(dir, name);
            await _gh.DownloadAsync(url, zip, Loc.F("GITC_Uplift_3", r.Tag), progress, ct);
            try
            {
                var sums = r.Files.FirstOrDefault(f => f.Name == "SHA256SUMS.txt");
                var text = sums.Url is null ? null : await _gh.GetStringAsync(sums.Url, ct);
                progress?.Report(new TransferProgress(Loc.T("Verifying_GITC_Uplift"), null));
                await Task.Run(() =>
                {
                    VerifyUplift(zip, name, text);
                    progress?.Report(new TransferProgress(Loc.T("Extracting_GITC_Uplift"), null));
                    ExtractUplift(zip, pkg);
                }, ct);
                MarkComplete(Component.Uplift, r);
                NoteAdded(r.Tag);
                Log.Info($"Cached GITC Uplift {r.Tag}");
                return pkg;
            }
            finally { File.Delete(zip); }
        }
        finally { _locks[Component.Uplift].Release(); }
    }
}
