using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Stowdeck.Services;

/// <summary>Names can't be saved because nicknames.json can't be read; the message says what to do.</summary>
public sealed class NamesUnreadableException(string message) : Exception(message);

/// <summary>
/// Your own names for sessions, kept in %APPDATA%\Stowdeck\nicknames.json and keyed by session ID.
/// Stowdeck's data only: Claude Code's files are never touched. <see cref="SharedFile{T}"/> looks after the file, which
/// Stowdeck Building uses too: a name given there shows here, and one that can't be read is never written over. Entries
/// and fields that aren't understood are written back as they were.
/// </summary>
public sealed class NicknameStore
{
    public const int MaxLength = 80;
    private const string NameField = "name", SetAtField = "setAt", HandedOnField = "handedOnTo";

    /// <summary>The whole file, and the usable names in it.</summary>
    private sealed class Names(JsonObject all)
    {
        public JsonObject All { get; } = all;
        public Dictionary<string, string> ById { get; } = Usable(all);

        private static Dictionary<string, string> Usable(JsonObject all)
        {
            var byId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (id, entry) in all)
                if (SessionStore.IsValidSessionId(id) && Clean(Text(entry, NameField)) is { } name) byId[id] = name;
            return byId;
        }
    }

    private static readonly JsonDocumentOptions Strict = new() { AllowDuplicateProperties = false }; // one of the two would be lost
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // readable file
    };

    private readonly SharedFile<Names> _file;

    /// <param name="whyNot">Asked under the lock before every change: a reason not to make it now, or null. Stowdeck Building passes <see cref="RunningSign.WhyNot"/>.</param>
    public NicknameStore(string? path = null, Func<string?>? whyNot = null) =>
        _file = new(path ?? Path.Combine(AppPaths.DataDir, "nicknames.json"), "names", () => new Names(new JsonObject()), Parse,
            names => names.All.ToJsonString(Json), problem => new NamesUnreadableException(problem), whyNot);

    private static Names Parse(string text) =>
        new(JsonNode.Parse(text, documentOptions: Strict) as JsonObject ?? throw new JsonException("it isn't a list of names"));

    public string FilePath => _file.FilePath;

    /// <summary>Why names can't be changed, or null when all is well. The ones read before still show.</summary>
    public string? Problem => _file.Problem;

    /// <summary>The nickname for a session, or null. Always as it is in the file now.</summary>
    public string? Get(string? sessionId) =>
        SessionStore.IsValidSessionId(sessionId) ? _file.Current.ById.GetValueOrDefault(sessionId!) : null;

    /// <summary>All the names as they are now, by session ID: for a list, where asking for each one would look at the file each time.</summary>
    public IReadOnlyDictionary<string, string> All => _file.Current.ById;

    /// <summary>
    /// Sets (or, for an empty name, clears) a session's nickname. Returns the stored name or null. Throws, with nothing
    /// changed, if it couldn't be saved.
    /// </summary>
    public string? Set(string sessionId, string? name)
    {
        if (!SessionStore.IsValidSessionId(sessionId)) throw new ArgumentException("Not a session ID.", nameof(sessionId));
        var clean = Clean(name);
        _file.Update(names =>
        {
            if (clean == null) return Remove(names.All, sessionId);
            Put(names.All, sessionId, clean);
            return true;
        });
        return clean;
    }

    public void Clear(string sessionId) => Set(sessionId, null);

    public int Count => _file.Current.ById.Count;

    // ------------------------------------------------------------------ a conversation that goes on under a new ID

    /// <summary>Every named session, with the ID its name was last handed on to.</summary>
    internal IReadOnlyList<(string Id, string? HandedOnTo)> Named()
    {
        var names = _file.Current;
        return names.ById.Keys.Select(id => (id, Text(Find(names.All, id).Entry, HandedOnField))).ToList();
    }

    /// <summary>
    /// The conversation <paramref name="from"/> went on as <paramref name="to"/>: that one gets its name too, unless you've
    /// named it already. A name is handed on once, and its entry notes that: whichever step of a longer chain it went to,
    /// and whoever did it, a name you clear afterwards stays cleared. From there on it's the new one's name that goes on.
    /// Returns whether <paramref name="to"/> got a name.
    /// </summary>
    public bool HandOn(string from, string to)
    {
        if (!SessionStore.IsValidSessionId(from) || !SessionStore.IsValidSessionId(to) || Same(from, to)) return false;
        bool named = false;
        _file.Update(names =>
        {
            named = false;
            if (!names.ById.TryGetValue(from, out var name) || Find(names.All, from).Entry is not JsonObject old || Text(old, HandedOnField) != null) return false;
            if (!names.ById.ContainsKey(to)) { Put(names.All, to, name); named = true; }
            old[HandedOnField] = to;
            return true;
        });
        return named;
    }

    // ------------------------------------------------------------------ entries

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string? Text(JsonNode? entry, string field) =>
        entry is JsonObject o && o[field] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    /// <summary>The entry for an ID, however its letters are written. If there are several, the last, which is the one that counts.</summary>
    private static (string? Key, JsonNode? Entry) Find(JsonObject all, string id)
    {
        var found = all.LastOrDefault(e => Same(e.Key, id));
        return (found.Key, found.Value);
    }

    private static bool Remove(JsonObject all, string id)
    {
        var keys = all.Select(e => e.Key).Where(k => Same(k, id)).ToList();
        foreach (var key in keys) all.Remove(key);
        return keys.Count > 0;
    }

    private static void Put(JsonObject all, string id, string name)
    {
        var (key, entry) = Find(all, id);
        if (entry is not JsonObject o)
        {
            o = new JsonObject();
            all[key ?? id] = o;
        }
        o[NameField] = name;
        o[SetAtField] = DateTimeOffset.Now;
    }

    /// <summary>Trims, collapses whitespace, drops control characters and caps the length; empty means "no name".</summary>
    public static string? Clean(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var sb = new StringBuilder(Math.Min(name.Length, MaxLength));
        bool space = false;
        foreach (var ch in name.Trim())
        {
            if (char.IsControl(ch) || char.IsWhiteSpace(ch)) { space = sb.Length > 0; continue; }
            if (char.GetUnicodeCategory(ch) is System.Globalization.UnicodeCategory.Format) continue; // invisible bidi/format marks
            if (space) { sb.Append(' '); space = false; }
            if (sb.Length >= MaxLength) break;
            sb.Append(ch);
        }
        // Never half an emoji, cut off here or before: it couldn't be saved.
        for (int i = sb.Length - 1; i >= 0; i--)
        {
            if (!char.IsSurrogate(sb[i])) continue;
            if (i > 0 && char.IsSurrogatePair(sb[i - 1], sb[i])) i--;
            else sb.Remove(i, 1);
        }
        var s = sb.ToString().Trim();
        return s.Length == 0 ? null : s;
    }
}
