using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Stowdeck.Services;

/// <summary>
/// The mark that keeps a conversation from being opened twice. A new claude takes a few seconds before anybody can see it
/// running, so whoever opens one marks its session ID first, and everybody looks for a mark before opening: Stowdeck's
/// window, its connector and Stowdeck Building. A mark counts for a minute.
///
/// Each is a small file, &lt;data folder&gt;\opening\&lt;session ID&gt;.json: {"by":"Stowdeck","pid":1234,"at":"…"}.
/// They're only made and removed under the <see cref="DataLock"/>, so of two who open the same one only one gets it.
/// </summary>
/// <param name="by">Who's opening, as the others will say it.</param>
public sealed class OpenMarks(string? dataDir = null, string by = "Stowdeck", Func<DateTimeOffset>? clock = null)
{
    public const string FolderName = "opening";
    public static readonly TimeSpan Lasts = TimeSpan.FromSeconds(60);

    public sealed record Mark(string By, DateTimeOffset At);

    private readonly string _data = dataDir ?? AppPaths.DataDir;
    private readonly Func<DateTimeOffset> _now = clock ?? (() => DateTimeOffset.UtcNow);
    private string Dir => Path.Combine(_data, FolderName);
    private string FileOf(string id) => Path.Combine(Dir, id.ToLowerInvariant() + ".json");

    /// <summary>For a folder that can't be written to: at least this program doesn't open one twice.</summary>
    private static readonly ConcurrentDictionary<string, Mark> Own = new(StringComparer.OrdinalIgnoreCase);
    private string OwnKey(string id) => _data + "|" + id;

    /// <summary>The mark on a session, if it was opened less than a minute ago.</summary>
    public Mark? Find(string? sessionId)
    {
        if (!SessionStore.IsValidSessionId(sessionId)) return null;
        var mark = Read(FileOf(sessionId!)) ?? Own.GetValueOrDefault(OwnKey(sessionId!));
        return mark != null && Counts(mark.At) ? mark : null;
    }

    /// <summary>
    /// Marks a session as being opened. Returns null when it's yours to open, or the reason it isn't. With
    /// <paramref name="again"/> a mark that's there doesn't count: you were asked, and want a second one.
    /// </summary>
    public string? Take(string sessionId, bool again = false) => Take(new[] { (sessionId, again) }).GetValueOrDefault(sessionId);

    /// <summary>The same for several at once, each listed once. Returns the reason for every one that isn't yours to open.</summary>
    public IReadOnlyDictionary<string, string> Take(IReadOnlyList<(string Id, bool Again)> sessions)
    {
        if (sessions.Any(s => !SessionStore.IsValidSessionId(s.Id))) throw new ArgumentException("Not a session ID.", nameof(sessions));
        var refused = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var mine = new Mark(by, _now());
        int done = 0;
        try
        {
            using var held = DataLock.TryTake(_data);
            if (held == null)
            {
                foreach (var (id, _) in sessions) refused[id] = "another program was busy with Stowdeck's files, so it wasn't clear whether it's being opened already. Try again";
                return refused;
            }
            Directory.CreateDirectory(Dir);
            ClearOld();
            for (; done < sessions.Count; done++)
            {
                var (id, again) = sessions[done];
                if (!again && Find(id) is { } theirs) refused[id] = Taken(theirs);
                else File.WriteAllText(FileOf(id), JsonSerializer.Serialize(new { by = mine.By, pid = Environment.ProcessId, at = mine.At }), new UTF8Encoding(false));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The folder can't be used at all. That mustn't keep you from your sessions, so it's only noted here.
            LaunchGuard.LogEvent("DATA", "couldn't mark a session as being opened: " + ex.Message);
            foreach (var (id, again) in sessions.Skip(done))
                if (!again && Find(id) is { } own) refused[id] = Taken(own);
                else Own[OwnKey(id)] = mine;
        }
        return refused;
    }

    private static string Taken(Mark mark) => $"{mark.By} opened it less than a minute ago, and it's probably still starting";

    /// <summary>It didn't open after all: the mark goes, so it can be tried again straight away.</summary>
    public void Release(string sessionId) => Remove(sessionId, _ => true);

    /// <summary>
    /// These were seen running, so from now on that says enough, and closing one lets it be opened again at once. A mark
    /// made after <paramref name="looked"/> stays: it's for a new start.
    /// </summary>
    public void Seen(IEnumerable<string> running, DateTimeOffset looked)
    {
        foreach (var id in running.Where(SessionStore.IsValidSessionId))
            if (Find(id) is { } mark && mark.At < looked) Remove(id, m => m.At < looked);
    }

    private void Remove(string sessionId, Func<Mark, bool> which)
    {
        if (!SessionStore.IsValidSessionId(sessionId)) return;
        Own.TryRemove(OwnKey(sessionId), out _);
        try
        {
            if (!File.Exists(FileOf(sessionId))) return;
            using var held = DataLock.TryTake(_data);
            if (held != null && Read(FileOf(sessionId)) is { } mark && which(mark)) File.Delete(FileOf(sessionId));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // it stops counting by itself
    }

    /// <summary>A minute either way: a mark from the future (the clock was put back) doesn't count for ever.</summary>
    private bool Counts(DateTimeOffset at) => (_now() - at).Duration() < Lasts;

    private static Mark? Read(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            try
            {
                using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var json = JsonDocument.Parse(fs);
                return new Mark(NicknameStore.Clean(json.RootElement.GetProperty("by").GetString()) ?? "Another program", json.RootElement.GetProperty("at").GetDateTimeOffset());
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or IOException)
            {
                return new Mark("Another program", File.GetLastWriteTimeUtc(file)); // half written, say: somebody is opening it
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private void ClearOld()
    {
        foreach (var file in Directory.EnumerateFiles(Dir, "*.json"))
            if (Read(file) is { } mark && !Counts(mark.At)) try { File.Delete(file); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
