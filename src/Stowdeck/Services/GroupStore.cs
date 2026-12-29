using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using Stowdeck.Models;

namespace Stowdeck.Services;

/// <summary>Groups can't be saved because groups.json can't be read; the message says what to do.</summary>
public sealed class GroupsUnreadableException(string message) : Exception(message);

/// <summary>
/// Your groups, in %APPDATA%\Stowdeck\groups.json. Stowdeck's data only: a group is a list of session IDs, so nothing
/// here can change a session. <see cref="SharedFile{T}"/> looks after the file, which Stowdeck Building uses too, and
/// unknown fields and unusable entries are written back as they were (see <see cref="GroupData"/>).
/// </summary>
public sealed class GroupStore
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // readable file
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        // A key given twice, or a comment, would be lost on the next save: such a file counts as unreadable instead.
        AllowDuplicateProperties = false,
    };

    private readonly SharedFile<GroupData> _file;

    /// <param name="whyNot">Asked under the lock before every change: a reason not to make it now, or null. Stowdeck Building passes <see cref="RunningSign.WhyNot"/>.</param>
    public GroupStore(string? path = null, Func<string?>? whyNot = null) =>
        _file = new(path ?? Path.Combine(AppPaths.DataDir, "groups.json"), "groups", () => new GroupData(),
            text => JsonSerializer.Deserialize<GroupData>(text, Json) ?? throw new JsonException("it's empty"),
            data => JsonSerializer.Serialize(data, Json), problem => new GroupsUnreadableException(problem), whyNot);

    public string FilePath => _file.FilePath;

    /// <summary>Why the groups can't be used, or null when all is well.</summary>
    public string? Problem => _file.Problem;

    /// <summary>The groups as they are in the file now, or as last read when it can't be read. Treat it as read-only: use <see cref="Update"/>.</summary>
    public GroupData Current => _file.Current;

    /// <summary>
    /// Makes a change and saves it. <paramref name="change"/> gets a copy to alter and returns whether it did; the copy
    /// replaces the current groups only once it's safely in the file. Returns whether anything was saved.
    /// </summary>
    public bool Update(Func<GroupData, bool> change) => _file.Update(data =>
    {
        if (!change(data)) return false;
        int order = 0;
        foreach (var g in data.InOrder.ToList()) g.Order = order++;
        return true;
    });

    /// <summary>
    /// <see cref="GroupRules.Maintain"/>, for every refresh. Looking sessions up can take a while, so that's done before the
    /// lock is taken, each of them once; and mostly nothing has changed, and then the lock isn't taken at all.
    /// </summary>
    public bool KeepInStep(IReadOnlyCollection<GroupMember> open, Func<string, string?, SessionInfo?> lookup, DateTimeOffset now)
    {
        var known = new Dictionary<string, SessionInfo?>(StringComparer.OrdinalIgnoreCase);
        SessionInfo? Look(string id, string? folder) => known.TryGetValue(id, out var info) ? info : known[id] = lookup(id, folder);
        bool Maintain(GroupData data) => GroupRules.Maintain(data, open, Look, now);
        return _file.WouldChange(Maintain) && Update(Maintain);
    }
}
