using System.IO.Compression;
using EmberInstaller.Logic;

namespace EmberInstaller.Services;

/// <summary>
/// Installs a mod release zip into Lime Loader's folder: only the files the zip has are replaced, files the previous
/// release had and this one does not are removed, and every installed file is checked on the headset afterwards.
/// The install manifest is kept in app storage.
/// </summary>
public static class ModInstaller
{
    private static string ManifestPath => Path.Combine(FileSystem.AppDataDirectory, "install-manifest.json");

    public static InstallManifest? Current =>
        File.Exists(ManifestPath) ? InstallManifest.Deserialize(File.ReadAllText(ManifestPath)) : null;

    /// <summary>
    /// Installs the zip's files. With <paramref name="interopOnly"/> only Il2CppAssemblies and Config.cfg are placed
    /// (used before the first launch, so Lime Loader finds a ready cache), and the manifest is left alone.
    /// </summary>
    public static async Task<IReadOnlyList<InstallTarget>> InstallAsync(string modZip, ReleaseManifest release, bool interopOnly,
        Action<string> progress, CancellationToken token)
    {
        var config = Game.Config;
        var extract = Path.Combine(FileSystem.CacheDirectory, "mod-extract");
        if (Directory.Exists(extract)) Directory.Delete(extract, true);

        ModZipLayout.Plan plan;
        using (var zip = ZipFile.OpenRead(modZip))
        {
            plan = ModZipLayout.Map(zip.Entries.Select(e => e.FullName), config);
            foreach (var target in plan.Files)
            {
                var local = Path.Combine(extract, target.RelativePath.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(local)!);
                zip.GetEntry(target.EntryName)!.ExtractToFile(local);
            }
        }

        foreach (var ignored in plan.Ignored) AppLog.Write($"  (not installed: {ignored})");

        var files = interopOnly
            ? plan.Files.Where(f => !f.RelativePath.StartsWith(config.LimeLoader.ModsDirectory + "/", StringComparison.Ordinal)).ToList()
            : plan.Files.ToList();
        if (files.Count == 0) return files;

        // Files the last install had that this release dropped
        if (!interopOnly)
        {
            foreach (var removed in InstallManifest.Removed(Current, files.Select(f => f.RelativePath)))
            {
                await Adb.ShellAsync($"rm -f {DevicePath.Quote(DevicePath.Combine(config.LimeBase, removed))}");
                AppLog.Write($"Removed {removed} (not in {release.ModVersionText})");
            }
        }

        var installed = new List<InstalledFile>();
        int done = 0;
        foreach (var target in files)
        {
            token.ThrowIfCancellationRequested();
            progress($"Installing {target.RelativePath} ({++done}/{files.Count})");
            var local = Path.Combine(extract, target.RelativePath.Replace('/', Path.DirectorySeparatorChar));
            await Adb.ShellAsync($"mkdir -p {DevicePath.Quote(target.DevicePath[..target.DevicePath.LastIndexOf('/')])}");
            await Adb.PushAsync(local, target.DevicePath);
            installed.Add(new InstalledFile(target.RelativePath, await ReleaseService.Sha256Async(local), new FileInfo(local).Length));
        }

        // Check what landed on the headset
        progress("Checking the installed files...");
        var onDevice = await DeviceGame.HashTreeAsync(config.LimeBase);
        var check = new InstallManifest { Files = installed };
        var problems = check.Problems(onDevice);
        if (problems.Count > 0) throw new IOException("Installed files do not match the release: " + string.Join(", ", problems.Take(5)));

        if (!interopOnly)
        {
            var manifest = new InstallManifest
            {
                ModVersion = release.ModVersionText,
                LimeLoaderVersion = release.LimeLoaderVersionText,
                InstalledAt = DateTimeOffset.UtcNow,
                Files = installed,
            };
            await File.WriteAllTextAsync(ManifestPath, manifest.Serialize(), token);
            AppLog.Write($"Installed {config.ModName} {release.ModVersionText} ({installed.Count} files)");
        }

        Directory.Delete(extract, true);
        return files;
    }

    /// <summary>Problems with the installed files compared to the manifest (empty when they all match).</summary>
    public static async Task<IReadOnlyList<string>> VerifyAsync()
    {
        var manifest = Current;
        if (manifest == null) return ["No mod has been installed by this installer"];
        return manifest.Problems(await DeviceGame.HashTreeAsync(Game.Config.LimeBase));
    }
}
