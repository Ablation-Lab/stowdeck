using System.Text.Json.Serialization;

// Stowdeck 2.2.0's snapshot classes, exactly as released (without their comments), to check that it can still read, and
// save again, a snapshot from a later version. Don't update them.
namespace Stowdeck.Tests.V22;

public sealed class Snapshot
{
    public int Version { get; set; } = 1;
    public string Name { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public string? Note { get; set; }
    public List<SnapshotSession> Sessions { get; set; } = new();
    [JsonConverter(typeof(TolerantTerminalListConverter))]
    public List<SnapshotTerminal>? Terminals { get; set; }
    [JsonIgnore]
    public List<SnapshotTerminal> ValidTerminals =>
        (Terminals ?? new()).Where(t => t != null && t.Kind == SnapshotTerminal.TerminalKind).ToList();
    [JsonExtensionData] public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }
}

public sealed class SnapshotSession
{
    public string? SessionId { get; set; }
    public string ProjectDir { get; set; } = "";
    public string? Nickname { get; set; }
    public string? Title { get; set; }
    public string? Summary { get; set; }
    public DateTimeOffset? LastActive { get; set; }
    public string? Note { get; set; }
    [JsonExtensionData] public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }
    [JsonIgnore]
    public bool IsOtherKind => Extra != null && Extra.TryGetValue("kind", out var k) &&
                               !(k.ValueKind == System.Text.Json.JsonValueKind.String && k.GetString() is "claude" or "session");
}

public sealed class SnapshotTerminal
{
    public const string TerminalKind = "terminal";
    public string? Kind { get; set; }
    public string Type { get; set; } = "shell";
    public string Label { get; set; } = "";
    public string ProjectDir { get; set; } = "";
    public bool? FolderIsStartFolder { get; set; }
    public string? Shell { get; set; }
    public string? ShellExe { get; set; }
    public string? Agent { get; set; }
    public string? CommandLine { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public string? Note { get; set; }
    [JsonExtensionData] public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }
}

public sealed class TolerantTerminalListConverter : JsonConverter<List<SnapshotTerminal>?>
{
    public override List<SnapshotTerminal>? Read(ref System.Text.Json.Utf8JsonReader reader, Type typeToConvert, System.Text.Json.JsonSerializerOptions options)
    {
        using var doc = System.Text.Json.JsonDocument.ParseValue(ref reader);
        if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array) return null;
        var list = new List<SnapshotTerminal>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (item.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
            try
            {
                if (System.Text.Json.JsonSerializer.Deserialize<SnapshotTerminal>(item, options) is { } t) list.Add(t);
            }
            catch (System.Text.Json.JsonException) { }
            catch (InvalidOperationException) { }
        }
        return list;
    }

    public override void Write(System.Text.Json.Utf8JsonWriter writer, List<SnapshotTerminal>? value, System.Text.Json.JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var t in value ?? new()) System.Text.Json.JsonSerializer.Serialize(writer, t, options);
        writer.WriteEndArray();
    }
}
