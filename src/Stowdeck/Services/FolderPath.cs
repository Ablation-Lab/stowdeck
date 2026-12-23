using System.IO;

namespace Stowdeck.Services;

/// <summary>Comparing folders as paths: full, without a trailing separator, whatever the case.</summary>
internal static class FolderPath
{
    public static string? Normalise(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir)) return null;
        try
        {
            var full = Path.GetFullPath(dir.Trim());
            return full.Length > 3 ? full.TrimEnd('\\', '/') : full;
        }
        catch { return null; }
    }

    public static bool Same(string? a, string? b) =>
        Normalise(a) is { } x && Normalise(b) is { } y && string.Equals(x, y, StringComparison.OrdinalIgnoreCase);
}
