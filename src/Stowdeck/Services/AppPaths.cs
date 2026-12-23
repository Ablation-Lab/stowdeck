using System.IO;

namespace Stowdeck.Services;

/// <summary>Where the app keeps its own files: %APPDATA%\Stowdeck (settings, names, snapshots, logs, cache).</summary>
public static class AppPaths
{
    public const string DataFolderName = "Stowdeck";

    public static string AppData => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    /// <summary>
    /// For trying a build without touching your own data: a full path to use instead of %APPDATA%\Stowdeck. The move
    /// from the app's old name is skipped while it's set, so nothing else in %APPDATA% is read or changed either.
    /// </summary>
    public const string DataDirVariable = "STOWDECK_DATA_DIR";

    /// <summary>The unit tests point this at a temporary folder.</summary>
    internal static string? DataDirOverride { get; set; }

    /// <summary>The folder given by <see cref="DataDirVariable"/> (only a full path counts), or null.</summary>
    internal static string? CustomDataDir =>
        DataDirOverride ?? (Environment.GetEnvironmentVariable(DataDirVariable) is { Length: > 0 } dir && Path.IsPathFullyQualified(dir) ? dir : null);

    public static string DataDir => CustomDataDir ?? Path.Combine(AppData, DataFolderName);
}
