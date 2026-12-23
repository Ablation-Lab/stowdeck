using System.IO;
using System.Text.Json;

namespace Stowdeck.Services;

/// <summary>
/// Claude Code deletes old conversations when it starts, 30 days after they were last used unless cleanupPeriodDays says
/// otherwise. This reads that setting (never writes it) and says when a conversation is about to go.
/// </summary>
public static class CleanupNotice
{
    public const int DefaultDays = 30, WarnDays = 5;

    /// <summary>
    /// The period in your Claude settings, or the default of 30 when it isn't set or isn't a number of days Claude Code
    /// accepts (at least 1). A file that can't be read counts as not set.
    /// </summary>
    public static int ReadDays(string? settingsPath = null)
    {
        try
        {
            using var fs = new FileStream(settingsPath ?? Path.Combine(ClaudePaths.ClaudeDir, "settings.json"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length > 4 * 1024 * 1024) return DefaultDays;
            using var doc = JsonDocument.Parse(fs, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("cleanupPeriodDays", out var v) &&
                   v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var days) && days >= 1 ? days : DefaultDays;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return DefaultDays;
        }
    }

    /// <summary>The warning from 5 days before the limit on, or null. Its age is taken from when its file last changed.</summary>
    public static string? For(DateTimeOffset lastWritten, int days, DateTimeOffset now)
    {
        var left = TimeSpan.FromDays(days) - (now - lastWritten);
        if (left > TimeSpan.FromDays(WarnDays)) return null;
        if (left <= TimeSpan.Zero) return "Claude Code may delete this conversation the next time it starts";
        int n = (int)Math.Ceiling(left.TotalDays);
        return $"Claude Code may delete this conversation in {n} day{(n == 1 ? "" : "s")}";
    }

    /// <summary>The warning for a transcript on disk; null if it isn't there.</summary>
    public static string? ForFile(string? transcript, int days, DateTimeOffset now)
    {
        if (transcript == null) return null;
        try
        {
            var fi = new FileInfo(transcript);
            return fi.Exists ? For(fi.LastWriteTimeUtc, days, now) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }
}
