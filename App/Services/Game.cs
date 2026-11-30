using EmberInstaller.Logic;

namespace EmberInstaller.Services;

/// <summary>The game this build is for: <c>Resources/Raw/gameconfig.json</c>, loaded once.</summary>
public static class Game
{
    private static readonly Lazy<GameConfig> Loaded = new(() =>
    {
        using var stream = FileSystem.OpenAppPackageFileAsync("gameconfig.json").GetAwaiter().GetResult();
        using var reader = new StreamReader(stream);
        return GameConfig.Parse(reader.ReadToEnd());
    });

    public static GameConfig Config => Loaded.Value;
}
