using System.Text.Json;
using Stowdeck.Models;
using Stowdeck.Services;

namespace Stowdeck.ViewModels;

/// <summary>What the Save box is given and what's made of it (kept apart from the windows so it can be tested).</summary>
internal static class SnapshotSaving
{
    public static SaveCandidate Candidate(CurrentRow row, SnapshotGroup? group, bool tick) => new()
    {
        SessionId = row.Info != null ? row.SessionId : null, // no transcript yet => it opens as a fresh session
        ProjectDir = row.ProjectDir!,
        Nickname = row.Nickname,
        Title = row.Info?.Title,
        Summary = row.Info?.LastPrompt,
        LastActive = row.LastActive,
        IsRunning = row.IsOpen,
        Pid = row.Running?.Pid,
        StartedAt = row.Running?.StartedAt,
        IsChecked = tick,
        Group = group,
    };

    /// <summary>What's ticked, in the order it's saved in. The box itself keeps its own order. Call off the UI thread.</summary>
    public static List<SaveCandidate> InTabOrder(List<SaveCandidate> picked, TabOrder tabs, Func<IReadOnlyList<RunningEntry>> running) =>
        picked.Any(c => c.IsRunning) ? tabs.Read(running).Sort(picked, c => (c.SessionId, c.Pid, c.StartedAt)) : picked;

    public static Snapshot Build(string name, string? note, IReadOnlyCollection<SaveCandidate> picked, DateTimeOffset now) => new()
    {
        Name = name,
        CreatedAt = now,
        Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
        Terminals = picked.Any(c => c.Terminal != null)
            ? picked.Where(c => c.Terminal != null).Select(c =>
            {
                // A copy: the original may belong to a group, which keeps it without this snapshot's note.
                var t = JsonSerializer.Deserialize<SnapshotTerminal>(JsonSerializer.Serialize(c.Terminal, SnapshotStore.JsonOptions), SnapshotStore.JsonOptions)!;
                t.Note = string.IsNullOrWhiteSpace(c.Note) ? null : c.Note.Trim();
                t.Group = c.Group;
                return t;
            }).ToList()
            : null,
        Sessions = picked.Where(c => c.Terminal == null).Select(c => new SnapshotSession
        {
            SessionId = c.SessionId,
            ProjectDir = c.ProjectDir,
            Nickname = c.Nickname,
            Title = c.Title,
            Summary = c.Summary,
            LastActive = c.LastActive,
            Group = c.Group,
            Note = string.IsNullOrWhiteSpace(c.Note) ? null : c.Note.Trim(),
        }).ToList(),
    };
}
