using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Stowdeck.Services;

namespace Stowdeck.Models;

/// <summary>
/// The whole of groups.json. Everything here keeps what it doesn't understand: unknown fields stay in Extra, and list
/// entries that can't be used (a bad id, a wrong type) stay in <see cref="KeptList{T}.Refused"/>, so saving a change
/// never drops something you or a later version wrote.
/// </summary>
public sealed class GroupData
{
    public int Version { get; set; } = 1;
    [JsonConverter(typeof(KeptListConverter<SessionGroup>))] public KeptList<SessionGroup> Groups { get; set; } = new();
    /// <summary>Sessions you placed or took out by hand: folder rules leave them alone.</summary>
    [JsonConverter(typeof(KeptListConverter<HandledSession>))] public KeptList<HandledSession> ByHand { get; set; } = new();
    /// <summary>Whether "Not in a group" is folded on the Current tab.</summary>
    public bool NotInGroupFolded { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>The groups in your order.</summary>
    [JsonIgnore] public IEnumerable<SessionGroup> InOrder => Groups.OrderBy(g => g.Order);
    public SessionGroup? Find(string? id) => id == null ? null : Groups.FirstOrDefault(g => g.Id == id);
}

public sealed class SessionGroup : IKeptEntry
{
    public const int IdLength = 8, MaxNameLength = 40;

    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>A key from <see cref="GroupColours"/>. An unknown one is kept in the file and shown as slate.</summary>
    public string Colour { get; set; } = "";
    public int Order { get; set; }
    public bool Folded { get; set; }
    [JsonConverter(typeof(KeptListConverter<GroupFolder>))] public KeptList<GroupFolder> Folders { get; set; } = new();
    [JsonConverter(typeof(KeptListConverter<GroupSession>))] public KeptList<GroupSession> Sessions { get; set; } = new();
    [JsonConverter(typeof(KeptListConverter<SnapshotTerminal>))] public KeptList<SnapshotTerminal> Terminals { get; set; } = new();
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>
    /// Exactly 8 characters from a-z and 0-9. The id names the group's Windows Terminal window, so it reaches a command
    /// line: any other form is refused, both when the file is read and again when a command is built.
    /// </summary>
    public static bool IsValidId(string? id)
    {
        if (id is not { Length: IdLength }) return false;
        foreach (var ch in id)
            if (ch is not (>= 'a' and <= 'z' or >= '0' and <= '9')) return false;
        return true;
    }

    public static string NewId(Func<string, bool> taken)
    {
        string id;
        do id = System.Security.Cryptography.RandomNumberGenerator.GetString("abcdefghijklmnopqrstuvwxyz0123456789", IdLength);
        while (taken(id));
        return id;
    }

    /// <summary>Cleaned the way session names are, up to 40 characters. Null when nothing is left.</summary>
    public static string? CleanName(string? name)
    {
        if (NicknameStore.Clean(name) is not { } s) return null;
        if (s.Length <= MaxNameLength) return s;
        int cut = char.IsHighSurrogate(s[MaxNameLength - 1]) ? MaxNameLength - 1 : MaxNameLength; // never half an emoji
        return s[..cut].TrimEnd();
    }

    bool IKeptEntry.Accept(HashSet<string> seen)
    {
        if (!IsValidId(Id) || !seen.Add(Id)) return false;
        Name = CleanName(Name) ?? "Group";
        return true;
    }
}

/// <summary>A folder rule: sessions that start in exactly this folder from <see cref="Since"/> on join the group.</summary>
public sealed class GroupFolder : IKeptEntry
{
    public string Path { get; set; } = "";
    public DateTimeOffset Since { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    bool IKeptEntry.Accept(HashSet<string> seen) => FolderPath.Normalise(Path) is { } p && System.IO.Path.IsPathFullyQualified(Path) && seen.Add(p.ToUpperInvariant());
}

public sealed class GroupSession : IKeptEntry
{
    public const string FolderRule = "folder", Hand = "hand";

    public string Id { get; set; } = "";
    /// <summary>"hand" (stays listed when closed) or "folder" (added by a folder rule: leaves 7 days after it closed).</summary>
    public string AddedBy { get; set; } = Hand;
    public DateTimeOffset AddedAt { get; set; }
    /// <summary>When it was seen to have closed; null while it's open.</summary>
    public DateTimeOffset? ClosedAt { get; set; }
    /// <summary>The folder and title when it was last seen, to still name it if its conversation file goes.</summary>
    public string? Folder { get; set; }
    public string? Title { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    bool IKeptEntry.Accept(HashSet<string> seen) => SessionStore.IsValidSessionId(Id) && seen.Add(Id.ToLowerInvariant());
}

/// <summary>A session whose place was chosen by hand (moved to a group, or taken out of one).</summary>
public sealed class HandledSession : IKeptEntry
{
    public string Id { get; set; } = "";
    public DateTimeOffset At { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    bool IKeptEntry.Accept(HashSet<string> seen) => SessionStore.IsValidSessionId(Id) && seen.Add(Id.ToLowerInvariant());
}

/// <summary>An entry of a <see cref="KeptList{T}"/>: says whether it can be used, given the keys seen before it in the list.</summary>
internal interface IKeptEntry
{
    bool Accept(HashSet<string> seen);
}

/// <summary>A list from a file you may have edited. Entries that can't be used are set aside as they were, and written back.</summary>
public sealed class KeptList<T> : List<T>
{
    internal List<JsonElement> Refused { get; } = new();
}

internal sealed class KeptListConverter<T> : JsonConverter<KeptList<T>> where T : class
{
    public override bool HandleNull => true; // "sessions": null is simply an empty list

    public override KeptList<T> Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return new();
        using var doc = JsonDocument.ParseValue(ref reader);
        // Not a list at all: whatever holds it can't be understood, so that is refused (and kept) as a whole.
        if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new JsonException("expected a list");
        var list = new KeptList<T>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            T? entry = null;
            if (item.ValueKind == JsonValueKind.Object)
            {
                try { entry = item.Deserialize<T>(options); }
                catch (JsonException) { }
                catch (InvalidOperationException) { }
            }
            if (entry is IKeptEntry e && e.Accept(seen)) list.Add(entry);
            else list.Refused.Add(item.Clone());
        }
        return list;
    }

    public override void Write(Utf8JsonWriter writer, KeptList<T> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var item in value) JsonSerializer.Serialize(writer, item, options);
        foreach (var kept in value.Refused) kept.WriteTo(writer);
        writer.WriteEndArray();
    }
}
