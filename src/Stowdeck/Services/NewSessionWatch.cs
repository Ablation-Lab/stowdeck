using Stowdeck.Models;

namespace Stowdeck.Services;

/// <summary>
/// Follows the sessions "New session" started until they show up under the ID they were given. One that shows up under
/// another ID is known by the ID on its own command line, so a session somebody else started in the same folder is never
/// taken for it. One that never shows up is said, once.
/// </summary>
/// <param name="commandLine">A process's command line, or null if it can't be read.</param>
public sealed class NewSessionWatch(Func<int, string?>? commandLine = null)
{
    public sealed record Started(string Id, string Folder, DateTimeOffset At, string? Name);
    /// <summary>What became of one. <paramref name="Id"/> is null when it never showed up.</summary>
    public sealed record Outcome(Started Session, string? Id);

    public static readonly TimeSpan GiveUpAfter = TimeSpan.FromMinutes(5);

    private readonly Func<int, string?> _commandLine = commandLine ?? Native.TryGetCommandLine;
    private readonly List<Started> _waiting = new();
    public bool Any => _waiting.Count > 0;

    public void Add(Started session) => _waiting.Add(session);

    public IReadOnlyList<Outcome> Look(IReadOnlyList<RunningSession> running, DateTimeOffset now)
    {
        var done = new List<Outcome>();
        foreach (var s in _waiting.ToList())
        {
            var found = running.FirstOrDefault(r => string.Equals(r.SessionId, s.Id, StringComparison.OrdinalIgnoreCase))
                ?? running.FirstOrDefault(r => SessionStore.IsValidSessionId(r.SessionId) && !(r.StartedAt < s.At.AddSeconds(-5))
                    && _commandLine(r.Pid)?.Contains(s.Id, StringComparison.OrdinalIgnoreCase) == true);
            if (found == null && now - s.At < GiveUpAfter) continue;
            _waiting.Remove(s);
            done.Add(new Outcome(s, found?.SessionId));
        }
        return done;
    }
}
