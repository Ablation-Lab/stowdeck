using Stowdeck.Models;

namespace Stowdeck.Services;

/// <summary>A session being placed in a group by hand, or seen open: what a group remembers about it.</summary>
public sealed record GroupMember(string Id, string? Folder, string? Title, DateTimeOffset? Started = null);

/// <summary>
/// Which group a session is in. One at most; a group chosen by hand always beats a folder rule; a folder rule only adds
/// new sessions, in exactly its folder. All of it works on a <see cref="GroupData"/> in memory (<see cref="GroupStore"/>
/// saves it), and none of it touches a session.
/// </summary>
public static class GroupRules
{
    /// <summary>A session added by a folder rule leaves the group this long after it closed.</summary>
    public static readonly TimeSpan FolderAddedStays = TimeSpan.FromDays(7);
    private const int MaxContinuations = 20;

    private static bool Same(string? a, string? b) => a != null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>The group a session is listed in. If a hand-edited file lists it twice, the first group in your order has it.</summary>
    public static SessionGroup? GroupOf(GroupData data, string? sessionId) =>
        sessionId == null ? null : data.InOrder.FirstOrDefault(g => g.Sessions.Any(s => Same(s.Id, sessionId)));

    /// <summary>The group whose folder rule takes this open session, or null: it's older than the rule, elsewhere, or was placed by hand.</summary>
    public static SessionGroup? RuleFor(GroupData data, GroupMember session)
    {
        if (session.Started is not { } started || data.ByHand.Any(h => Same(h.Id, session.Id))) return null;
        return data.InOrder.FirstOrDefault(g => g.Folders.Any(f => started >= f.Since && FolderPath.Same(f.Path, session.Folder)));
    }

    /// <summary>
    /// Puts sessions in a group by hand (null: takes them out of any group). They keep their place if they're already
    /// there, and folder rules leave them alone from now on.
    /// </summary>
    public static bool Move(GroupData data, IEnumerable<GroupMember> sessions, string? groupId, DateTimeOffset now)
    {
        var target = data.Find(groupId);
        if (groupId != null && target == null) return false; // deleted meanwhile
        bool changed = false;
        foreach (var m in sessions)
        {
            if (!SessionStore.IsValidSessionId(m.Id)) continue;
            foreach (var g in data.Groups.Where(g => g != target)) changed |= g.Sessions.RemoveAll(s => Same(s.Id, m.Id)) > 0;
            if (!data.ByHand.Any(h => Same(h.Id, m.Id))) { data.ByHand.Add(new HandledSession { Id = m.Id, At = now }); changed = true; }
            if (target == null) continue;
            var existing = target.Sessions.FirstOrDefault(s => Same(s.Id, m.Id));
            if (existing == null)
            {
                target.Sessions.Add(new GroupSession { Id = m.Id, AddedBy = GroupSession.Hand, AddedAt = now, Folder = m.Folder, Title = m.Title });
                changed = true;
            }
            else if (existing.AddedBy != GroupSession.Hand) { existing.AddedBy = GroupSession.Hand; changed = true; }
        }
        return changed;
    }

    /// <summary>
    /// Keeps the groups in step with what's open: sessions that continued under a new ID, folder rules, when members
    /// closed, and rule-added members that have been closed for a week. Returns whether anything changed.
    /// </summary>
    /// <param name="open">Sessions running now that have an ID.</param>
    /// <param name="lookup">What a session's transcript says (null when it has gone).</param>
    /// <param name="seenOpen">Sessions seen open since Stowdeck started; added to here.</param>
    public static bool Maintain(GroupData data, IReadOnlyCollection<GroupMember> open, Func<string, string?, SessionInfo?> lookup,
        ISet<string> seenOpen, DateTimeOffset now)
    {
        if (data.Groups.Count == 0) return false;
        bool changed = false;
        var openIds = open.Select(o => o.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

        string? Continuation(string id, string? folder)
        {
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { id };
            string current = id;
            for (int i = 0; i < MaxContinuations; i++)
            {
                if (lookup(current, folder)?.ContinuedIn is not { } next || !SessionStore.IsValidSessionId(next) || !visited.Add(next)) break;
                current = next;
            }
            return Same(current, id) ? null : current;
        }

        // A session that went on under a new ID: the new one takes its place, unless the old one is open again.
        foreach (var group in data.Groups)
            foreach (var entry in group.Sessions.ToList())
            {
                if (openIds.Contains(entry.Id) || Continuation(entry.Id, entry.Folder) is not { } next) continue;
                if (!openIds.Contains(next) && lookup(next, entry.Folder) == null) continue; // the new one isn't there (yet): keep the old
                if (GroupOf(data, next) == null) entry.Id = next;
                else group.Sessions.Remove(entry); // the new one already has a place
                entry.ClosedAt = null;
                changed = true;
            }
        foreach (var handled in data.ByHand.ToList())
            if (!openIds.Contains(handled.Id) && Continuation(handled.Id, null) is { } next && !data.ByHand.Any(h => Same(h.Id, next)))
            {
                data.ByHand.Add(new HandledSession { Id = next, At = handled.At });
                changed = true;
            }

        foreach (var session in open)
        {
            seenOpen.Add(session.Id);
            if (GroupOf(data, session.Id) != null || RuleFor(data, session) is not { } group) continue;
            group.Sessions.Add(new GroupSession { Id = session.Id, AddedBy = GroupSession.FolderRule, AddedAt = now, Folder = session.Folder, Title = session.Title });
            changed = true;
        }

        foreach (var group in data.Groups)
            foreach (var entry in group.Sessions.ToList())
            {
                if (openIds.Contains(entry.Id))
                {
                    if (entry.ClosedAt != null) { entry.ClosedAt = null; changed = true; }
                    continue;
                }
                if (entry.ClosedAt == null)
                {
                    var info = lookup(entry.Id, entry.Folder);
                    entry.ClosedAt = seenOpen.Contains(entry.Id) ? now : info?.LastActive ?? now;
                    entry.Folder = info?.ProjectDir ?? entry.Folder;
                    entry.Title = info?.Title ?? entry.Title;
                    changed = true;
                }
                if (entry.AddedBy == GroupSession.FolderRule && now - entry.ClosedAt > FolderAddedStays)
                {
                    group.Sessions.Remove(entry);
                    changed = true;
                }
            }
        return changed;
    }

    // ------------------------------------------------------------ the groups themselves

    public static SessionGroup Create(GroupData data, string name, string colour)
    {
        var group = new SessionGroup
        {
            Id = SessionGroup.NewId(id => data.Find(id) != null),
            Name = SessionGroup.CleanName(name) ?? "Group",
            Colour = GroupColours.Resolve(colour),
            Order = data.Groups.Count == 0 ? 0 : data.Groups.Max(g => g.Order) + 1,
        };
        data.Groups.Add(group);
        return group;
    }

    /// <summary>Swaps a group with its neighbour. False at the end of the list.</summary>
    public static bool Shift(GroupData data, string groupId, int by)
    {
        var order = data.InOrder.ToList();
        int from = order.FindIndex(g => g.Id == groupId), to = from + by;
        if (from < 0 || to < 0 || to >= order.Count) return false;
        (order[from], order[to]) = (order[to], order[from]);
        for (int i = 0; i < order.Count; i++) order[i].Order = i;
        return true;
    }

    /// <summary>
    /// Sets a group's folder rule to exactly these folders. One already in the rule keeps its start date; a new one counts
    /// from now, so sessions that were there before aren't pulled in. A folder has one rule, so other groups give theirs up.
    /// </summary>
    public static void SetFolders(GroupData data, SessionGroup group, IEnumerable<string> folders, DateTimeOffset now)
    {
        var wanted = folders.Select(FolderPath.Normalise).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        group.Folders.RemoveAll(f => !wanted.Any(w => FolderPath.Same(w, f.Path)));
        foreach (var w in wanted.Where(w => !group.Folders.Any(f => FolderPath.Same(w, f.Path)))) group.Folders.Add(new GroupFolder { Path = w, Since = now });
        foreach (var other in data.Groups.Where(g => g != group)) other.Folders.RemoveAll(f => wanted.Any(w => FolderPath.Same(w, f.Path)));
    }

    // ------------------------------------------------------------ terminals

    /// <summary>The same saved terminal (terminals have no ID, so it's what they'd run and where).</summary>
    public static bool SameTerminal(SnapshotTerminal a, SnapshotTerminal b) =>
        FolderPath.Same(a.ProjectDir, b.ProjectDir) && string.Equals(a.CommandLine, b.CommandLine, StringComparison.OrdinalIgnoreCase) &&
        a.Label == b.Label && a.Shell == b.Shell;

    /// <summary>
    /// Pairs each saved terminal with the running one it stands for (null: closed), each running one at most once. A
    /// program or agent is matched as before (<see cref="TerminalCommands.IsStillRunning"/>). That never counts an idle
    /// shell, so a saved one is matched to an idle shell of the same kind in the same folder.
    /// </summary>
    public static List<T?> MatchLive<T>(IEnumerable<SnapshotTerminal> saved, IEnumerable<T> live, Func<T, SnapshotTerminal> asSaved) where T : class
    {
        var left = live.Select(l => (Live: l, As: asSaved(l))).ToList();
        var result = new List<T?>();
        foreach (var t in saved)
        {
            int i = left.FindIndex(l => SameTerminal(t, l.As)); // the exact one first
            if (i < 0) i = left.FindIndex(l => TerminalCommands.IsStillRunning(t, new[] { l.As }));
            if (i < 0 && t.CommandLine == null) i = left.FindIndex(l => l.As.CommandLine == null && l.As.Shell == t.Shell && FolderPath.Same(l.As.ProjectDir, t.ProjectDir));
            result.Add(i < 0 ? null : left[i].Live);
            if (i >= 0) left.RemoveAt(i);
        }
        return result;
    }

    /// <summary>Every group's terminals in order, each with the running one it stands for.</summary>
    public static List<(SessionGroup Group, SnapshotTerminal Saved, T? Live)> MatchTerminals<T>(GroupData data, IEnumerable<T> live, Func<T, SnapshotTerminal> asSaved) where T : class
    {
        var all = data.InOrder.SelectMany(g => g.Terminals.Select(t => (Group: g, Saved: t))).ToList();
        return all.Zip(MatchLive(all.Select(a => a.Saved), live, asSaved), (a, l) => (a.Group, a.Saved, l)).ToList();
    }

    /// <summary>Puts terminals in a group, or takes them out (null). The same terminal is only ever in one group.</summary>
    public static bool MoveTerminals(GroupData data, IEnumerable<SnapshotTerminal> terminals, string? groupId)
    {
        var target = data.Find(groupId);
        if (groupId != null && target == null) return false;
        bool changed = false;
        foreach (var t in terminals)
        {
            if (target?.Terminals.Any(x => SameTerminal(x, t)) == true) continue;
            var from = data.InOrder.FirstOrDefault(g => g != target && g.Terminals.Any(x => SameTerminal(x, t)));
            if (from != null) { from.Terminals.RemoveAt(from.Terminals.FindIndex(x => SameTerminal(x, t))); changed = true; }
            if (target != null) { target.Terminals.Add(t); changed = true; }
        }
        return changed;
    }
}
