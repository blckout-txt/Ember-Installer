using AssetsTools.NET.Extra;
using System;
using System.IO;
using System.IO.Compression;
using UnityVersion = AssetRipper.Primitives.UnityVersion;

namespace MelonLoader.Installer.Core.PatchSteps;

internal class DetectUnityVersion : IPatchStep
{
    public bool Run(Patcher patcher)
    {
        if (patcher.Args.UnityVersion != null && patcher.Args.UnityVersion != UnityVersion.MinVersion)
            return true;

        using FileStream apkStream = new(patcher.Info.OutputBaseApkPath, FileMode.Open, FileAccess.Read);
        using ZipArchive archive = new(apkStream, ZipArchiveMode.Read);

        AssetsManager uAssetsManager = new();
        Exception? first = null;

        // Read from globalgamemanagers directly. AssetsTools seeks, and a deflated zip entry's stream cannot, so the
        // entry is copied into memory first (it is a few MB).
        ZipArchiveEntry? managers = archive.GetEntry("assets/bin/Data/globalgamemanagers");
        if (managers != null)
        {
            try
            {
                using MemoryStream stream = Buffer(managers);
                AssetsFileInstance instance = uAssetsManager.LoadAssetsFile(stream, "/bin/Data/globalgamemanagers", true);
                patcher.Args.UnityVersion = UnityVersion.Parse(instance.file.Metadata.UnityVersion);
                patcher.Logger.Log($"Unity version: {patcher.Args.UnityVersion}");
                return true;
            }
            catch (Exception ex)
            {
                first = ex;
            }
        }

        // Older builds keep it inside data.unity3d
        ZipArchiveEntry? bundleEntry = archive.GetEntry("assets/bin/Data/data.unity3d");
        if (bundleEntry != null)
        {
            try
            {
                using MemoryStream stream = Buffer(bundleEntry);
                BundleFileInstance bundle = uAssetsManager.LoadBundleFile(stream, "/bin/Data/data.unity3d");
                AssetsFileInstance instance = uAssetsManager.LoadAssetsFileFromBundle(bundle, "globalgamemanagers");
                patcher.Args.UnityVersion = UnityVersion.Parse(instance.file.Metadata.UnityVersion);
                patcher.Logger.Log($"Unity version: {patcher.Args.UnityVersion}");
                return true;
            }
            catch (Exception ex)
            {
                first ??= ex;
            }
        }

        patcher.Logger.Log("Failed to get Unity version, cannot patch."
            + (first != null ? "\n" + first : managers == null && bundleEntry == null ? " The APK has neither globalgamemanagers nor data.unity3d." : ""));
        patcher.Args.UnityVersion = UnityVersion.MinVersion;
        return false;
    }

    private static MemoryStream Buffer(ZipArchiveEntry entry)
    {
        MemoryStream memory = new(entry.Length > 0 && entry.Length < int.MaxValue ? (int)entry.Length : 0);
        using (Stream source = entry.Open())
            source.CopyTo(memory);
        memory.Position = 0;
        return memory;
    }
}
