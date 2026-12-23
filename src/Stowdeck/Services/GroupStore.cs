using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Stowdeck.Models;

namespace Stowdeck.Services;

/// <summary>Groups can't be saved because groups.json can't be read; the message says what to do.</summary>
public sealed class GroupsUnreadableException(string message) : Exception(message);

/// <summary>
/// Your groups, in %APPDATA%\Stowdeck\groups.json. Stowdeck's data only: a group is a list of session IDs, so nothing
/// here can change a session. Thread-safe, and careful with the file:
/// - Writes are atomic, and unknown fields and unusable entries are written back as they were (see <see cref="GroupData"/>).
/// - A file that can't be read is never written over. There are simply no groups until it's fixed or moved.
/// - If the file changed since it was read (you edited it), the change is made to what's there now, not to the old copy.
/// </summary>
public sealed class GroupStore
{
    private const long MaxBytes = 4 * 1024 * 1024;

    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // readable file
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        // A key given twice, or a comment, would be lost on the next save: such a file counts as unreadable instead.
        AllowDuplicateProperties = false,
    };

    private readonly record struct Stamp(bool Exists, DateTime Written, long Length);

    private readonly string _path;
    private readonly object _gate = new();
    private GroupData _data = new();
    private Stamp? _stamp; // what _data (or _problem) was read from; null: not read yet, or worth trying again
    private string? _problem;

    public GroupStore(string? path = null) => _path = path ?? Path.Combine(AppPaths.DataDir, "groups.json");

    public string FilePath => _path;

    /// <summary>Why the groups can't be used, or null when all is well.</summary>
    public string? Problem
    {
        get { lock (_gate) { ReadIfChanged(); return _problem; } }
    }

    /// <summary>The groups as they are in the file now (none when it can't be read). Treat it as read-only: use <see cref="Update"/>.</summary>
    public GroupData Current
    {
        get { lock (_gate) { ReadIfChanged(); return _data; } }
    }

    /// <summary>
    /// Makes a change and saves it. <paramref name="change"/> gets a copy to alter and returns whether it did; the copy
    /// replaces the current groups only once it's safely in the file. Returns whether anything was saved.
    /// </summary>
    public bool Update(Func<GroupData, bool> change)
    {
        lock (_gate)
        {
            for (int attempt = 0; ; attempt++)
            {
                ReadIfChanged();
                if (_problem != null) throw new GroupsUnreadableException(_problem);
                var copy = Copy(_data);
                if (!change(copy)) return false;
                int order = 0;
                foreach (var g in copy.InOrder.ToList()) g.Order = order++;
                if (Write(copy, _stamp!.Value) is not { } written)
                {
                    if (attempt < 3) continue; // the file changed while this was being prepared: start again from what's there
                    throw new IOException("groups.json keeps changing, so it wasn't saved. Try again.");
                }
                _data = copy;
                _stamp = written;
                return true;
            }
        }
    }

    /// <summary>
    /// Reads the file's text strictly. A byte that isn't valid (a file saved as "ANSI", say) would otherwise turn into a
    /// replacement character, and the next save would make that permanent. The same goes for text that couldn't be written back.
    /// </summary>
    private static GroupData Parse(byte[] bytes)
    {
        string text;
        try
        {
            text = bytes is [0xEF, 0xBB, 0xBF, ..] ? new UTF8Encoding(false, true).GetString(bytes, 3, bytes.Length - 3)
                : bytes is [0xFF, 0xFE, ..] ? new UnicodeEncoding(false, false, true).GetString(bytes, 2, bytes.Length - 2)
                : bytes is [0xFE, 0xFF, ..] ? new UnicodeEncoding(true, false, true).GetString(bytes, 2, bytes.Length - 2)
                : new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (DecoderFallbackException) { throw new JsonException("it isn't saved as UTF-8 text"); }
        var data = JsonSerializer.Deserialize<GroupData>(text, Json) ?? throw new JsonException("it's empty");
        try { Copy(data); }
        catch (Exception ex) { throw new JsonException("it has text that can't be saved again: " + ex.Message); }
        return data;
    }

    private static GroupData Copy(GroupData d) => JsonSerializer.Deserialize<GroupData>(JsonSerializer.SerializeToUtf8Bytes(d, Json), Json)!;

    private Stamp Look()
    {
        // Not File.Exists: that also says "no" when the file is there but can't be reached, which must not pass for "no groups yet".
        try { File.GetAttributes(_path); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return default; }
        return StampOf(_path);
    }

    private static Stamp StampOf(string path)
    {
        var fi = new FileInfo(path);
        return new Stamp(true, fi.LastWriteTimeUtc, fi.Length);
    }

    private void ReadIfChanged()
    {
        Stamp now;
        try { now = Look(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Unavailable(ex); return; }
        if (_stamp == now) return;
        try
        {
            if (!now.Exists) _data = new();
            else if (now.Length > MaxBytes) throw new JsonException("it's larger than 4 MB");
            else _data = Parse(File.ReadAllBytes(_path));
            _problem = null;
            _stamp = now;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException or ArgumentException)
        {
            _data = new();
            _stamp = now; // looked at: not again until it changes
            _problem = "Your groups can't be read, so none are shown. The file has been left as it is: " + _path + "\n" +
                       "Correct it, or move it somewhere else to start again. (" + ex.Message + ")";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Unavailable(ex); }
    }

    /// <summary>Locked or unreachable right now. The groups read before still show, but nothing is saved until it can be read again.</summary>
    private void Unavailable(Exception ex)
    {
        _stamp = null;
        _problem = "Your groups can't be read at the moment: " + _path + " (" + ex.Message + ")";
    }

    /// <summary>Writes beside the file, then swaps it in. Null (nothing written) if the file isn't the one that was read.</summary>
    private Stamp? Write(GroupData data, Stamp expected)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var tmp = _path + ".tmp";
        try
        {
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(new UTF8Encoding(false).GetBytes(JsonSerializer.Serialize(data, Json)));
                fs.Flush(flushToDisk: true);
            }
            var written = StampOf(tmp); // the swap keeps the time and size
            if (Look() != expected) { File.Delete(tmp); return null; }
            try { File.Move(tmp, _path, overwrite: expected.Exists); }
            catch (IOException) when (!expected.Exists && File.Exists(_path)) { File.Delete(tmp); return null; } // someone made one just now
            return written;
        }
        catch
        {
            try { File.Delete(tmp); } catch { }
            throw;
        }
    }
}
