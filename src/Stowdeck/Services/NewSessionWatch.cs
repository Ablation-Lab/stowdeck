using Stowdeck.Models;

namespace Stowdeck.Services;

/// <summary>
/// Follows the sessions "New session" started until they show up under the ID they were given. Should Claude Code not
/// take that ID, the session is looked for by its folder and time; and one that never shows up is said, once.
/// </summary>
public sealed class NewSessionWatch
{
    public sealed record Started(string Id, string Folder, DateTimeOffset At, string? Name);
    /// <summary>What became of one. <paramref name="Id"/> is null when it never showed up.</summary>
    public sealed record Outcome(Started Session, string? Id);

    /// <summary>A session with its own ID shows up within seconds, or once you've answered what it asks in its window.</summary>
    public static readonly TimeSpan SearchAfter = TimeSpan.FromSeconds(30), GiveUpAfter = TimeSpan.FromMinutes(5);

    private readonly List<Started> _waiting = new();
    public bool Any => _waiting.Count > 0;

    public void Add(Started session) => _waiting.Add(session);

    /// <param name="taken">Has a name already, or is being opened by somebody: not the one that's looked for.</param>
    public IReadOnlyList<Outcome> Look(IReadOnlyList<RunningSession> running, DateTimeOffset now, Func<string, bool> taken)
    {
        var done = new List<Outcome>();
        foreach (var s in _waiting.OrderBy(s => s.At).ToList())
        {
            string? id = running.Any(r => Same(r.SessionId, s.Id)) ? s.Id
                : now - s.At < SearchAfter ? null
                : PendingNameMatcher.Find(s.Folder, s.At.AddSeconds(-5), running, other => taken(other) || _waiting.Any(w => Same(w.Id, other)) || done.Any(d => Same(d.Id, other)));
            if (id == null && now - s.At < GiveUpAfter) continue;
            _waiting.Remove(s);
            done.Add(new Outcome(s, id));
        }
        return done;
    }

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
