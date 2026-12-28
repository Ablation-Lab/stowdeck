using System.Diagnostics;
using Stowdeck.Models;

namespace Stowdeck.Services;

/// <summary>
/// Your name for a conversation follows it when it goes on under a new ID, as its place in a group does. Claude Code
/// notes that in the old transcript, so the closed sessions you've named are looked at, a few at a time.
/// </summary>
public sealed class NameFollower(NicknameStore names, Func<string, SessionInfo?> lookup, Func<DateTimeOffset>? clock = null)
{
    /// <summary>For one look: with hundreds of names, the rest have their turn at the next one.</summary>
    internal TimeSpan Budget { get; init; } = TimeSpan.FromMilliseconds(250);
    /// <summary>A name whose conversation is gone (Claude Code removes old ones) is seldom worth another search.</summary>
    internal static readonly TimeSpan MissingAgainAfter = TimeSpan.FromMinutes(10);

    private readonly object _gate = new();
    private readonly Func<DateTimeOffset> _now = clock ?? (() => DateTimeOffset.UtcNow);
    private readonly Dictionary<string, DateTimeOffset> _missing = new(StringComparer.OrdinalIgnoreCase);
    private int _next;

    /// <summary>Hands names on where a conversation has a new ID. Returns how many. Throws, as every change does, if one can't be saved.</summary>
    public int Follow(IReadOnlySet<string> open)
    {
        lock (_gate)
        {
            foreach (var id in open) _missing.Remove(id);
            var named = names.Named();
            var time = Stopwatch.StartNew();
            int handedOn = 0;
            for (int i = 0; i < named.Count && (i == 0 || time.Elapsed < Budget); i++) // at least one, so it always gets round
            {
                _next = (_next + 1) % named.Count;
                var (id, before) = named[_next];
                if (open.Contains(id)) continue; // you're still in it
                if (_missing.TryGetValue(id, out var at) && _now() - at < MissingAgainAfter) continue;
                if (lookup(id) == null) { _missing[id] = _now(); continue; }
                _missing.Remove(id);
                // Handed on already, to any step on the way: from there that one's own name goes on, not this older one.
                if (GroupRules.Continuations(id, null, open, (next, _) => lookup(next)) is not { Count: > 0 } went) continue;
                if (went.Contains(before, StringComparer.OrdinalIgnoreCase)) continue;
                if (names.HandOn(id, went[^1])) handedOn++;
            }
            return handedOn;
        }
    }
}
