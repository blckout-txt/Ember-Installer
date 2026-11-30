using System.Security.Cryptography;
using System.Text;
using MelonLoader.Installer.Core.PatchSteps;

namespace EmberInstaller.Services;

/// <summary>
/// One signing key for every patched build this installer makes (kept in app-private storage), so patched builds
/// are interchangeable and the patched-APK cache stays valid.
/// </summary>
public static class SigningKey
{
    private static string FilePath => Path.Combine(FileSystem.AppDataDirectory, "patch-signing.pem");

    public static string Pem
    {
        get
        {
            if (File.Exists(FilePath)) return File.ReadAllText(FilePath);
            var pem = GenerateCertificate.CreatePem() ?? throw new InvalidOperationException("Could not create a signing key");
            File.WriteAllText(FilePath, pem);
            AppLog.Write("Created the patch signing key");
            return pem;
        }
    }

    /// <summary>Short id of the key, part of the patched-APK cache key.</summary>
    public static string Id => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Pem)))[..12].ToLowerInvariant();
}
