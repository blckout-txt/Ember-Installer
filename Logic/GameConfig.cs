using System.Text.Json;
using System.Text.Json.Serialization;

namespace EmberInstaller.Logic;

/// <summary>
/// Everything the installer knows about the game and the mod, from <c>App/Resources/Raw/gameconfig.json</c>.
/// Retargeting the installer to another game means editing that file only: the package, the store page, the
/// releases repository and Lime Loader's directory layout all come from here, and every device path is built
/// from it (no path or casing is written anywhere else).
/// </summary>
public sealed class GameConfig
{
    public string GameName { get; init; } = "";
    public string PackageName { get; init; } = "";
    public string ModName { get; init; } = "";
    public StoreConfig Store { get; init; } = new();
    public ReleasesConfig Releases { get; init; } = new();
    public LimeLoaderConfig LimeLoader { get; init; } = new();
    public GameDataConfig GameData { get; init; } = new();

    /// <summary>Where the installer keeps backups and logs on the headset's shared storage.</summary>
    public string DeviceStorage { get; init; } = "";

    public sealed class StoreConfig
    {
        public string ItemId { get; init; } = "";
        public string WebUrl { get; init; } = "";

        /// <summary>Tried in order to open the store app on the page; <see cref="WebUrl"/> is the fallback.</summary>
        public string[] AppUris { get; init; } = [];
    }

    public sealed class ReleasesConfig
    {
        public string Owner { get; init; } = "";
        public string Repository { get; init; } = "";

        /// <summary>The mod zip's file name; <c>{mod}</c> and <c>{version}</c> are filled in.</summary>
        public string ModAsset { get; init; } = "";

        /// <summary>The Lime Loader payload's file name; <c>{version}</c> is Lime Loader's version.</summary>
        public string LoaderAsset { get; init; } = "";

        public string ManifestAsset { get; init; } = "";
    }

    public sealed class LimeLoaderConfig
    {
        /// <summary>Lime Loader's folder for the game; <c>{package}</c> is filled in.</summary>
        public string BaseDirectory { get; init; } = "";

        // The rest are relative to BaseDirectory
        public string ModsDirectory { get; init; } = "";
        public string Il2CppAssembliesDirectory { get; init; } = "";
        public string GeneratorConfigFile { get; init; } = "";
        public string LatestLogFile { get; init; } = "";

        /// <summary>Lines in Latest.log meaning the interop assemblies are ready to use.</summary>
        public string[] ReadyLogLines { get; init; } = [];

        /// <summary>Lines in Latest.log meaning generation failed.</summary>
        public string[] FailedLogLines { get; init; } = [];
    }

    public sealed class GameDataConfig
    {
        public string DataDirectory { get; init; } = "";
        public string ObbDirectory { get; init; } = "";
    }

    // ---- resolved paths ------------------------------------------------------------------------------

    public string LimeBase => Fill(LimeLoader.BaseDirectory);
    public string ModsPath => DevicePath.Combine(LimeBase, LimeLoader.ModsDirectory);
    public string Il2CppAssembliesPath => DevicePath.Combine(LimeBase, LimeLoader.Il2CppAssembliesDirectory);
    public string GeneratorConfigPath => DevicePath.Combine(LimeBase, LimeLoader.GeneratorConfigFile);
    public string LatestLogPath => DevicePath.Combine(LimeBase, LimeLoader.LatestLogFile);
    public string DataPath => Fill(GameData.DataDirectory);
    public string ObbPath => Fill(GameData.ObbDirectory);
    public string BackupsPath => DevicePath.Combine(DeviceStorage, "Backups");

    public string ModAssetName(string version) => Releases.ModAsset.Replace("{mod}", ModName).Replace("{version}", version);

    public string LoaderAssetName(string limeLoaderVersion) => Releases.LoaderAsset.Replace("{version}", limeLoaderVersion);

    private string Fill(string template) => template.Replace("{package}", PackageName);

    // ---- loading -------------------------------------------------------------------------------------

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    /// <summary>Parses and validates the config; throws <see cref="InvalidDataException"/> naming what is wrong.</summary>
    public static GameConfig Parse(string json)
    {
        GameConfig? config;
        try
        {
            config = JsonSerializer.Deserialize<GameConfig>(json, Options);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"gameconfig.json: {ex.Message}", ex);
        }

        if (config == null) throw new InvalidDataException("gameconfig.json is empty");
        var problems = config.Validate();
        if (problems.Count > 0) throw new InvalidDataException("gameconfig.json: " + string.Join("; ", problems));
        return config;
    }

    public List<string> Validate()
    {
        var problems = new List<string>();
        void Require(string value, string name)
        {
            if (string.IsNullOrWhiteSpace(value)) problems.Add($"{name} is missing");
        }

        Require(GameName, "gameName");
        Require(PackageName, "packageName");
        Require(ModName, "modName");
        Require(Store.ItemId, "store.itemId");
        Require(Store.WebUrl, "store.webUrl");
        Require(Releases.Owner, "releases.owner");
        Require(Releases.Repository, "releases.repository");
        Require(Releases.ModAsset, "releases.modAsset");
        Require(Releases.LoaderAsset, "releases.loaderAsset");
        Require(Releases.ManifestAsset, "releases.manifestAsset");
        Require(LimeLoader.BaseDirectory, "limeLoader.baseDirectory");
        Require(LimeLoader.ModsDirectory, "limeLoader.modsDirectory");
        Require(LimeLoader.Il2CppAssembliesDirectory, "limeLoader.il2CppAssembliesDirectory");
        Require(LimeLoader.GeneratorConfigFile, "limeLoader.generatorConfigFile");
        Require(LimeLoader.LatestLogFile, "limeLoader.latestLogFile");
        Require(GameData.DataDirectory, "gameData.dataDirectory");
        Require(DeviceStorage, "deviceStorage");

        if (!string.IsNullOrEmpty(PackageName) && !System.Text.RegularExpressions.Regex.IsMatch(PackageName, @"^[A-Za-z][\w]*(\.[A-Za-z][\w]*)+$"))
            problems.Add($"packageName '{PackageName}' is not an Android package name");
        if (!string.IsNullOrEmpty(Store.ItemId) && !Store.ItemId.All(char.IsAsciiDigit))
            problems.Add("store.itemId must be the numeric store id");
        if (!LimeLoader.BaseDirectory.Contains("{package}"))
            problems.Add("limeLoader.baseDirectory must contain {package}");
        if (!Releases.ModAsset.Contains("{version}") || !Releases.LoaderAsset.Contains("{version}"))
            problems.Add("releases asset names must contain {version}");

        foreach (var (value, name) in new[]
                 {
                     (LimeLoader.ModsDirectory, "limeLoader.modsDirectory"),
                     (LimeLoader.Il2CppAssembliesDirectory, "limeLoader.il2CppAssembliesDirectory"),
                     (LimeLoader.GeneratorConfigFile, "limeLoader.generatorConfigFile"),
                     (LimeLoader.LatestLogFile, "limeLoader.latestLogFile"),
                 })
        {
            if (value.StartsWith('/') || value.Split('/').Contains(".."))
                problems.Add($"{name} must be relative to the base directory");
        }

        foreach (var (value, name) in new[]
                 {
                     (LimeLoader.BaseDirectory, "limeLoader.baseDirectory"),
                     (GameData.DataDirectory, "gameData.dataDirectory"),
                     (DeviceStorage, "deviceStorage"),
                 })
        {
            if (!value.StartsWith("/sdcard/") && !value.StartsWith("/storage/"))
                problems.Add($"{name} must be on shared storage (/sdcard/...)");
        }

        return problems;
    }
}

/// <summary>Paths on the headset: always '/'-separated, whatever the host platform.</summary>
public static class DevicePath
{
    public static string Combine(params string[] parts)
    {
        var result = "";
        foreach (var raw in parts)
        {
            if (string.IsNullOrEmpty(raw)) continue;
            var part = raw.Replace('\\', '/');
            if (part.StartsWith('/')) result = part.TrimEnd('/');
            else result = result.Length == 0 ? part.TrimEnd('/') : result + "/" + part.Trim('/');
        }

        return result;
    }

    /// <summary>Quotes a path (or any word) for an Android shell command.</summary>
    public static string Quote(string value) => "'" + value.Replace("'", "'\\''") + "'";
}
