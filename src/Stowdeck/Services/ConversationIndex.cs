using System.Buffers;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Stowdeck.Services;

/// <summary>
/// The text of Claude Code conversations (what you typed and Claude's replies; not tool output, thinking or
/// subagents), kept in memory for "Search conversations". Built in the background on first use and then kept
/// up to date by reading only what was appended to each transcript since. Transcripts are opened read-only with
/// full sharing, exactly like <see cref="SessionStore"/>: they are never changed and Claude Code is never blocked.
/// Thread-safe: one update or search runs at a time.
/// </summary>
public sealed class ConversationIndex
{
    private const int ChunkBytes = 1 << 20;
    private const int MaxLineBytes = 4 * 1024 * 1024; // bigger lines are images or huge tool output: skipped
    /// <summary>Per session, the most recent text is kept up to this length (about 8 MB of memory).</summary>
    public const int MaxCharsPerSession = 4_000_000;

    // The values a message record's "type" has, quoted. Matching the value rather than "type":"user" keeps the
    // pre-check working however the JSON is spaced.
    private static readonly byte[] UserType = "\"user\""u8.ToArray();
    private static readonly byte[] AssistantType = "\"assistant\""u8.ToArray();

    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);

    private sealed class Entry
    {
        public long Offset;
        public string Text = "";
    }

    /// <summary>Transcripts indexed so far and their total text length (for the status line and tests).</summary>
    public (int Sessions, long Chars) Size
    {
        get { lock (_gate) return (_entries.Count, _entries.Values.Sum(e => (long)e.Text.Length)); }
    }

    /// <summary>Forgets everything (when "Search conversations" is turned off), freeing the memory.</summary>
    public void Clear()
    {
        lock (_gate) _entries.Clear();
    }

    /// <summary>
    /// Brings the given transcripts up to date and searches them. Returns, per transcript path with at least one
    /// word found, a snippet for each word found. Progress made before a cancellation is kept for next time.
    /// </summary>
    public Dictionary<string, IReadOnlyDictionary<string, string>> Search(SearchQuery query, IEnumerable<string> transcripts, CancellationToken ct = default)
    {
        var result = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        lock (_gate)
        {
            var wanted = transcripts.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var path in wanted)
            {
                ct.ThrowIfCancellationRequested();
                var text = Update(path, ct);
                if (query.IsEmpty || text.Length == 0) continue;
                var found = SessionSearch.FindInText(query, text);
                if (found.Count > 0) result[path] = found;
            }
            // Transcripts no longer listed (the window got shorter, a session was deleted) don't stay in memory.
            var keep = wanted.ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var gone in _entries.Keys.Where(k => !keep.Contains(k)).ToList()) _entries.Remove(gone);
        }
        return result;
    }

    /// <summary>The indexed text of one transcript after bringing it up to date (for tests).</summary>
    internal string TextOf(string path)
    {
        lock (_gate) return Update(path, CancellationToken.None);
    }

    private string Update(string path, CancellationToken ct)
    {
        if (!_entries.TryGetValue(path, out var entry)) _entries[path] = entry = new Entry();
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
            long len = fs.Length;
            // Shorter than before, or rewritten so our offset no longer ends a line: start again.
            if (len < entry.Offset || (entry.Offset > 0 && !EndsLineAt(fs, entry.Offset)))
            {
                entry.Offset = 0;
                entry.Text = "";
            }
            if (len > entry.Offset) ReadFrom(fs, entry, len, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception)
        {
            // Deleted, locked or unreadable right now: keep what we have and try again next time.
        }
        return entry.Text;
    }

    private static bool EndsLineAt(FileStream fs, long offset)
    {
        fs.Seek(offset - 1, SeekOrigin.Begin);
        return fs.ReadByte() == '\n';
    }

    /// <summary>Reads complete lines from the entry's offset; a partial last line (Claude mid-write) waits for next time.</summary>
    private static void ReadFrom(FileStream fs, Entry entry, long end, CancellationToken ct)
    {
        var buf = ArrayPool<byte>.Shared.Rent(ChunkBytes);
        var carry = new ArrayBufferWriter<byte>();
        var added = new StringBuilder();
        long readPos = entry.Offset, consumed = entry.Offset;
        bool skipping = false; // inside a line too long to keep
        fs.Seek(entry.Offset, SeekOrigin.Begin);
        try
        {
            int n;
            while (readPos < end && (n = fs.Read(buf, 0, (int)Math.Min(buf.Length, end - readPos))) > 0)
            {
                int i = 0;
                while (i < n)
                {
                    int nl = buf.AsSpan(i, n - i).IndexOf((byte)'\n');
                    if (nl < 0)
                    {
                        if (!skipping)
                        {
                            if (carry.WrittenCount + (n - i) > MaxLineBytes) { skipping = true; carry.Clear(); }
                            else carry.Write(buf.AsSpan(i, n - i));
                        }
                        break;
                    }
                    var piece = buf.AsSpan(i, nl);
                    if (!skipping)
                    {
                        if (carry.WrittenCount == 0) ExtractText(piece, added);
                        else if (carry.WrittenCount + piece.Length <= MaxLineBytes)
                        {
                            carry.Write(piece);
                            ExtractText(carry.WrittenSpan, added);
                        }
                    }
                    carry.Clear();
                    skipping = false;
                    consumed = readPos + i + nl + 1;
                    i += nl + 1;
                }
                readPos += n;
                if (ct.IsCancellationRequested) break; // keep what was read so far
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buf);
        }
        entry.Offset = consumed;
        if (added.Length > 0) entry.Text = Keep(entry.Text, added);
        ct.ThrowIfCancellationRequested();
    }

    /// <summary>Appends new text, keeping only the most recent <see cref="MaxCharsPerSession"/> characters.</summary>
    private static string Keep(string old, StringBuilder added)
    {
        if (added.Length >= MaxCharsPerSession) return added.ToString(added.Length - MaxCharsPerSession, MaxCharsPerSession);
        int fromOld = Math.Min(old.Length, MaxCharsPerSession - added.Length);
        return string.Concat(old.AsSpan(old.Length - fromOld), added.ToString());
    }

    /// <summary>
    /// Adds the conversation text of one transcript line: the text you typed (not commands, tool results or
    /// meta records) and the text of Claude's replies. Streams through the JSON without building a document,
    /// skipping everything else (tool output can be megabytes).
    /// </summary>
    internal static void ExtractText(ReadOnlySpan<byte> line, StringBuilder into)
    {
        if (line.Length > 0 && line[^1] == (byte)'\r') line = line[..^1];
        bool user = line.IndexOf(UserType) >= 0;
        if (!user && line.IndexOf(AssistantType) < 0) return; // cheap pre-check: not a message record
        try
        {
            var r = new Utf8JsonReader(line);
            if (!r.Read() || r.TokenType != JsonTokenType.StartObject) return;
            string? type = null;
            bool skip = false;
            List<string>? texts = null;
            while (r.Read() && r.TokenType == JsonTokenType.PropertyName)
            {
                if (r.ValueTextEquals("type"u8))
                {
                    r.Read();
                    type = r.TokenType == JsonTokenType.String ? r.GetString() : null;
                }
                else if (r.ValueTextEquals("isSidechain"u8) || r.ValueTextEquals("isMeta"u8) ||
                         r.ValueTextEquals("isCompactSummary"u8) || r.ValueTextEquals("isVisibleInTranscriptOnly"u8))
                {
                    r.Read();
                    if (r.TokenType == JsonTokenType.True) skip = true;
                }
                else if (r.ValueTextEquals("message"u8))
                {
                    r.Read();
                    if (r.TokenType == JsonTokenType.StartObject) ReadMessage(ref r, texts ??= new List<string>());
                    else r.Skip();
                }
                else
                {
                    r.Read();
                    r.Skip();
                }
            }
            if (skip || texts == null || (type != "user" && type != "assistant")) return;
            foreach (var t in texts)
            {
                if (type == "user" && IsNoise(t)) continue;
                into.Append(t).Append('\n');
            }
        }
        catch (JsonException) { }               // malformed or cut-off line
        catch (InvalidOperationException) { }   // a string cut mid-character
    }

    private static void ReadMessage(ref Utf8JsonReader r, List<string> texts)
    {
        while (r.Read() && r.TokenType == JsonTokenType.PropertyName)
        {
            if (!r.ValueTextEquals("content"u8))
            {
                r.Read();
                r.Skip();
                continue;
            }
            r.Read();
            if (r.TokenType == JsonTokenType.String)
            {
                if (r.GetString() is { Length: > 0 } s) texts.Add(s);
            }
            else if (r.TokenType == JsonTokenType.StartArray)
            {
                while (r.Read() && r.TokenType != JsonTokenType.EndArray)
                {
                    if (r.TokenType == JsonTokenType.StartObject) ReadBlock(ref r, texts);
                    else r.Skip();
                }
            }
            else r.Skip();
        }
    }

    /// <summary>One content block: only {"type":"text"} is kept (not thinking, tool calls or tool results).</summary>
    private static void ReadBlock(ref Utf8JsonReader r, List<string> texts)
    {
        string? blockType = null, text = null;
        while (r.Read() && r.TokenType == JsonTokenType.PropertyName)
        {
            if (r.ValueTextEquals("type"u8))
            {
                r.Read();
                blockType = r.TokenType == JsonTokenType.String ? r.GetString() : null;
            }
            else if (r.ValueTextEquals("text"u8))
            {
                r.Read();
                text = r.TokenType == JsonTokenType.String ? r.GetString() : null;
                if (text == null) r.Skip();
            }
            else
            {
                r.Read();
                r.Skip();
            }
        }
        if (blockType == "text" && !string.IsNullOrEmpty(text)) texts.Add(text);
    }

    /// <summary>Command echoes, reminders and interruption notices that Claude Code records as user messages.</summary>
    private static bool IsNoise(string text)
    {
        var t = text.TrimStart();
        return t.StartsWith('<') || t.StartsWith("[Request interrupted", StringComparison.Ordinal) ||
               t.StartsWith("Caveat:", StringComparison.Ordinal);
    }
}
