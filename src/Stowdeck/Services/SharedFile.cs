using System.IO;
using System.Text;
using System.Text.Json;

namespace Stowdeck.Services;

/// <summary>Reads text strictly, for files that are written back.</summary>
internal static class StrictText
{
    /// <summary>
    /// UTF-8, or what Notepad's other choices write. A byte that isn't valid (a file saved as "ANSI", say) would otherwise
    /// turn into a replacement character, and the next save would make that permanent.
    /// </summary>
    public static string Decode(byte[] bytes)
    {
        try
        {
            return bytes is [0xEF, 0xBB, 0xBF, ..] ? new UTF8Encoding(false, true).GetString(bytes, 3, bytes.Length - 3)
                : bytes is [0xFF, 0xFE, ..] ? new UnicodeEncoding(false, false, true).GetString(bytes, 2, bytes.Length - 2)
                : bytes is [0xFE, 0xFF, ..] ? new UnicodeEncoding(true, false, true).GetString(bytes, 2, bytes.Length - 2)
                : new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (DecoderFallbackException) { throw new JsonException("it isn't saved as UTF-8 text"); }
    }
}

/// <summary>
/// One of the files Stowdeck and Stowdeck Building both use (names, groups), looked after so that nothing in it gets lost:
/// - A change is made under the <see cref="DataLock"/>, always to what's in the file at that moment, and swapped in whole.
/// - A file that can't be read, because it's damaged or another program has it, is never written over and never taken for
///   an empty one. What was read before still shows, and a change is refused with the reason.
/// - A file that vanishes while it's in use is written again, with everything it had, by the next change.
/// Thread-safe. Reading never waits for somebody else's change, and never makes a file or a folder.
/// </summary>
/// <param name="path">The file. The lock is the one of its folder.</param>
/// <param name="what">What's in it, for messages: "names", "groups".</param>
/// <param name="none">What there is while there's no file.</param>
/// <param name="parse">Text to content. Throws a <see cref="JsonException"/> for anything that couldn't be written back whole.</param>
/// <param name="format">Content to text. What <paramref name="parse"/> makes of it is the same again.</param>
/// <param name="unreadable">Makes the exception for a change to a file that can't be read.</param>
/// <param name="whyNot">Asked under the lock before every change: a reason not to make it now, or null.</param>
internal sealed class SharedFile<T>(string path, string what, Func<T> none, Func<string, T> parse, Func<T, string> format,
    Func<string, Exception> unreadable, Func<string?>? whyNot = null) where T : class
{
    private const long MaxBytes = 4 * 1024 * 1024;
    private readonly record struct Stamp(bool Exists, DateTime Written, long Length);
    /// <summary>One look at the file: its content, or a problem. <paramref name="Again"/>: it may well be readable in a moment.</summary>
    private readonly record struct Reading(DateTime At, Stamp Stamp, T? Content, string? Problem, bool Again, bool InUse = false);

    private readonly object _gate = new(); // for the fields below. Nothing is written while holding it
    private T _content = none();
    private Stamp? _stamp; // what _content (or _problem) was read from; null: not read yet, or worth trying again
    private bool _settled; // it was old enough when it was read that a later change must look different
    private string? _problem;
    private bool _known;   // _content came from the file, now or earlier
    private bool _looked;

    public string FilePath => path;
    private string Dir => Path.GetDirectoryName(Path.GetFullPath(path))!;
    private string Name => Path.GetFileName(path);

    /// <summary>Why the file can't be used at the moment, or null when all is well.</summary>
    public string? Problem
    {
        get { lock (_gate) { ReadIfChanged(); return _problem; } }
    }

    /// <summary>What's in the file now, or what was last read if it can't be read. Treat it as read-only: use <see cref="Update"/>.</summary>
    public T Current
    {
        get { lock (_gate) { ReadIfChanged(); return _content; } }
    }

    /// <summary>
    /// Whether this change would change anything, tried on a copy without the lock. For whatever has slow things to look up
    /// first, or seldom changes anything: nobody has to wait for that.
    /// </summary>
    public bool WouldChange(Func<T, bool> change)
    {
        T copy;
        lock (_gate) { ReadIfChanged(); copy = Copy(_content); }
        return change(copy);
    }

    /// <summary>
    /// Makes a change and saves it. <paramref name="change"/> gets a copy to alter and returns whether it did; it may be
    /// asked more than once. Returns whether anything was saved. After <see cref="DataLock.Patience"/> it gives up and
    /// throws, and then nothing has changed.
    /// </summary>
    public bool Update(Func<T, bool> change)
    {
        long until = Environment.TickCount64 + (long)DataLock.Patience.TotalMilliseconds;
        using var held = TakeLock();
        ThrowIfNot();
        for (bool first = true; ; first = false)
        {
            // Always read here, even if the file looks the same: two changes in one tick of the clock look alike.
            var now = Read();
            // An editor may save in two steps, with no file for a moment in between.
            for (int i = 0; first && i < 5 && !now.Stamp.Exists && now.Problem == null; i++) { Thread.Sleep(20); now = Read(); }
            while (now.Again && Environment.TickCount64 < until) { Thread.Sleep(15); now = Read(); }
            T copy;
            lock (_gate)
            {
                Take(now);
                if (now.InUse) throw new SharedFileBusyException($"Another program has {Name} open, so this wasn't saved. Try again.");
                if (_problem != null) throw unreadable(_problem);
                copy = Copy(_content);
            }
            if (!change(copy)) return false;
            var text = format(copy);
            var saved = parse(text); // so what's written can be read again, and is what's kept here
            if (Write(text, now.Stamp, until) is { } written)
            {
                bool wasGone;
                lock (_gate)
                {
                    wasGone = _known && !now.Stamp.Exists;
                    (_content, _stamp, _settled, _problem, _known) = (saved, written, false, null, true);
                }
                if (wasGone) LaunchGuard.LogEvent("DATA", $"{Name} wasn't there any more, so it was written again with the {what} read before");
                return true;
            }
            // Somebody who doesn't know the lock (you, in an editor) changed the file meanwhile: start again from what's there.
            if (Environment.TickCount64 >= until) throw new SharedFileBusyException($"{Name} keeps changing, so it wasn't saved. Try again.");
        }
    }

    private DataLock TakeLock()
    {
        DataLock? held;
        try { held = DataLock.TryTake(Dir); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SharedFileBusyException($"Nothing can be written in {Dir}, so this wasn't saved. ({ex.Message})", ex);
        }
        return held ?? throw new SharedFileBusyException($"Another program is changing your names or groups right now, so this wasn't saved. Try again.");
    }

    private void ThrowIfNot()
    {
        if (whyNot?.Invoke() is { } reason) throw new InvalidOperationException(reason);
    }

    private T Copy(T content) => parse(format(content));

    // ------------------------------------------------------------------ reading

    private void ReadIfChanged()
    {
        bool first = !_looked;
        _looked = true;
        if (_stamp is { } s && _settled)
        {
            try { if (Look() == s) return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // Read says so
        }
        var now = Read();
        // The very first look decides what you see for a while, so a file somebody has for a moment gets a second one.
        for (int i = 0; first && i < 10 && (now.Again || (!now.Stamp.Exists && i < 2 && File.Exists(Path.Combine(Dir, DataLock.FileName)))); i++)
        {
            Thread.Sleep(20);
            now = Read();
        }
        Take(now);
    }

    /// <summary>Two changes in one tick of the clock look the same, so a file read as fresh as this is read once more a little later.</summary>
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(100);

    private void Take(Reading now)
    {
        _problem = now.Problem;
        _stamp = now.Again ? null : now.Stamp;
        _settled = !now.Stamp.Exists || now.At - now.Stamp.Written is var age && (age < TimeSpan.Zero || age > Tick);
        if (now.Problem != null) return; // what was read before still shows
        if (now.Content != null) (_content, _known) = (now.Content, true);
        else if (!_known) _content = none();
        // else: it was there and has gone. Nobody empties it by deleting it, so what was in it is kept.
    }

    private Reading Read()
    {
        var at = DateTime.UtcNow;
        Stamp now = default;
        try
        {
            now = Look();
            if (!now.Exists) return new(at, now, null, null, false);
            if (now.Length > MaxBytes) throw new JsonException("it's larger than 4 MB");
            byte[] bytes;
            // Shared with everybody. Windows still can't swap in a new one while it's open, so it's read in one go and closed.
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                bytes = new byte[Math.Min(fs.Length, MaxBytes + 1)];
                fs.ReadExactly(bytes);
            }
            var content = parse(StrictText.Decode(bytes));
            try { Copy(content); }
            catch (Exception ex) { throw new JsonException("it has text that can't be saved again: " + ex.Message); }
            return new(at, now, content, null, false);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException or ArgumentException or FormatException)
        {
            return new(at, now, null, $"Your {what} can't be read, so they can't be changed either. The file has been left as it is: {path}\n" +
                                  $"Correct it, or move it somewhere else and carry on {(_known ? "with the ones read before" : "without it")}. ({ex.Message})", false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(at, now, null, $"Your {what} can't be read at the moment: {path} ({ex.Message})", true, DataLock.IsInUse(ex));
        }
    }

    private Stamp Look()
    {
        // Not File.Exists: that also says "no" when the file is there but can't be reached, which must not pass for "nothing yet".
        try { File.GetAttributes(path); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return default; }
        return StampOf(path);
    }

    private static Stamp StampOf(string file)
    {
        var fi = new FileInfo(file);
        return new Stamp(true, fi.LastWriteTimeUtc, fi.Length);
    }

    // ------------------------------------------------------------------ writing (only under the lock)

    /// <summary>Writes beside the file, then swaps it in. Null (nothing written) if the file isn't the one that was read.</summary>
    private Stamp? Write(string text, Stamp expected, long until)
    {
        ClearLeftovers();
        var tmp = $"{path}.{Environment.ProcessId}-{Guid.NewGuid().ToString("N")[..8]}.tmp";
        try
        {
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(new UTF8Encoding(false).GetBytes(text));
                fs.Flush(flushToDisk: true);
            }
            var written = StampOf(tmp); // the swap keeps the time and size
            while (true)
            {
                if (Look() != expected) return null;
                ThrowIfNot(); // once more: an older Stowdeck may have started meanwhile
                try
                {
                    File.Move(tmp, path, overwrite: expected.Exists);
                    return written;
                }
                catch (IOException) when (!expected.Exists && File.Exists(path)) { return null; } // someone made one just now
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (new FileInfo(path) is { Exists: true, IsReadOnly: true })
                        throw new SharedFileBusyException($"{Name} is marked as read-only, so this wasn't saved.", ex);
                    if (Environment.TickCount64 >= until) throw new SharedFileBusyException($"Another program has {Name} open, so this wasn't saved. Try again. ({ex.Message})", ex);
                    Thread.Sleep(15); // somebody is reading it without sharing: a moment later it works
                }
            }
        }
        finally
        {
            try { File.Delete(tmp); } catch { } // gone already when it was swapped in
        }
    }

    /// <summary>A program that ended while writing leaves its temporary file. Under the lock nobody else is writing, so any is a leftover.</summary>
    private void ClearLeftovers()
    {
        try
        {
            foreach (var old in Directory.EnumerateFiles(Dir, Name + ".*-*.tmp")) File.Delete(old);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // next time
    }
}
