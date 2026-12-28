using Stowdeck.Models;

namespace Stowdeck.Services;

/// <summary>A session being placed in a group by hand, or seen open: what a group remembers about it.</summary>
public sealed record GroupMember(string Id, string? Folder, string? Title, DateTimeOffset? Started = null);

/// <summary>What you changed in the group box, against how it opened. Null for a name or colour you left alone.</summary>
public sealed record GroupEdit(string? Name, string? Colour, IReadOnlyList<GroupMember> Added, IReadOnlyList<GroupMember> Removed,
    IReadOnlyList<string> AddedFolders, IReadOnlyList<string> RemovedFolders);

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
    /// The conversations a session went on in, one after the other, as far as they exist. Empty when it didn't, or when
    /// the records lead round in a circle.
    /// </summary>
    internal static List<string> Continuations(string id, string? folder, IReadOnlySet<string> openIds, Func<string, string?, SessionInfo?> lookup)
    {
        var went = new List<string>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { id };
        for (int i = 0; i < MaxContinuations; i++)
        {
            if (lookup(went.LastOrDefault() ?? id, folder)?.ContinuedIn is not { } next || !SessionStore.IsValidSessionId(next)) break;
            if (!visited.Add(next)) return new List<string>();
            if (!openIds.Contains(next) && lookup(next, folder) == null) break; // not there (yet)
            went.Add(next);
        }
        return went;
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
            GroupSession? moved = null; // its entry comes along, with any fields of yours in it
            foreach (var g in data.Groups.Where(g => g != target))
                foreach (var entry in g.Sessions.Where(s => Same(s.Id, m.Id)).ToList())
                {
                    moved ??= entry;
                    g.Sessions.Remove(entry);
                    changed = true;
                }
            changed |= NoteByHand(data, m.Id, now);
            if (target == null) continue;
            var existing = target.Sessions.FirstOrDefault(s => Same(s.Id, m.Id));
            if (existing == null)
            {
                moved ??= new GroupSession { Id = m.Id, Folder = m.Folder, Title = m.Title };
                (moved.AddedBy, moved.AddedAt) = (GroupSession.Hand, now);
                target.Sessions.Add(moved);
                changed = true;
            }
            else if (existing.AddedBy != GroupSession.Hand) { existing.AddedBy = GroupSession.Hand; changed = true; }
        }
        return changed;
    }

    private static bool NoteByHand(GroupData data, string id, DateTimeOffset at)
    {
        if (data.ByHand.Any(h => Same(h.Id, id))) return false;
        data.ByHand.Add(new HandledSession { Id = id, At = at });
        return true;
    }

    /// <summary>
    /// Keeps the groups in step with what's open: sessions that continued under a new ID, folder rules, when members
    /// closed, and rule-added members that have been closed for a week. Returns whether anything changed.
    /// </summary>
    /// <param name="open">Sessions running now that have an ID.</param>
    /// <param name="lookup">What a session's transcript says (null when it has gone).</param>
    public static bool Maintain(GroupData data, IReadOnlyCollection<GroupMember> open, Func<string, string?, SessionInfo?> lookup, DateTimeOffset now)
    {
        if (data.Groups.Count == 0) return false;
        bool changed = false;
        var openIds = open.Select(o => o.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

        string? Continuation(string id, string? folder) => Continuations(id, folder, openIds, lookup).LastOrDefault();

        // A session that went on under a new ID: the new one takes its place, unless the old one is open again.
        foreach (var group in data.Groups)
            foreach (var entry in group.Sessions.ToList())
            {
                if (openIds.Contains(entry.Id) || Continuation(entry.Id, entry.Folder) is not { } next) continue;
                bool byHand = data.ByHand.Any(h => Same(h.Id, next));
                var holder = GroupOf(data, next);
                if (holder == null && byHand) continue; // you took the new one out: it isn't put back, and the old one stays
                if (holder?.Sessions.First(s => Same(s.Id, next)) is { } already)
                {
                    // Where it is by your choice, or as firmly as here, it stays. A rule that was quicker gives way to your choice.
                    if (already.AddedBy == GroupSession.Hand || entry.AddedBy != GroupSession.Hand)
                    {
                        group.Sessions.Remove(entry);
                        changed = true;
                        continue;
                    }
                    holder.Sessions.Remove(already);
                }
                if (data.ByHand.Any(h => Same(h.Id, entry.Id))) NoteByHand(data, next, now);
                entry.Id = next;
                entry.ClosedAt = null;
                changed = true;
            }
        // One you took out stays out when it goes on under a new ID.
        foreach (var handled in data.ByHand.ToList())
            if (!openIds.Contains(handled.Id) && GroupOf(data, handled.Id) == null && Continuation(handled.Id, null) is { } next)
                changed |= NoteByHand(data, next, handled.At);

        foreach (var session in open)
        {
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
                var info = lookup(entry.Id, entry.Folder);
                if (entry.ClosedAt is not { } closed)
                {
                    // From when it was first found closed, not from its last message: one that sat idle for a week before a
                    // restart is still wanted after it. (A scan that misses it for a moment is put right by the next one.)
                    entry.ClosedAt = now;
                    entry.Folder = info?.ProjectDir ?? entry.Folder;
                    entry.Title = info?.Title ?? entry.Title;
                    changed = true;
                    continue;
                }
                // It may have been used again while Stowdeck wasn't looking.
                if (info?.LastActive is { } used && used > closed) closed = used;
                if (entry.AddedBy == GroupSession.FolderRule && now - closed > FolderAddedStays)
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

    /// <summary>
    /// Saves what you changed in the group box, and only that: somebody else may have changed the group while it was open.
    /// What you unticked is taken out of this group only, not out of one it has been moved to since. False if the group has gone.
    /// </summary>
    public static bool Edit(GroupData data, string groupId, GroupEdit edit, DateTimeOffset now)
    {
        if (data.Find(groupId) is not { } group) return false;
        if (edit.Name != null) group.Name = edit.Name;
        if (edit.Colour != null) group.Colour = edit.Colour;
        Move(data, edit.Removed.Where(m => GroupOf(data, m.Id) == group).ToList(), null, now);
        Move(data, edit.Added, groupId, now);
        ChangeFolders(data, group, edit.AddedFolders, edit.RemovedFolders, now);
        return true;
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
    /// Adds and removes folders in a group's rule; the others in it stay as they are. A new one counts from now, so sessions
    /// that were there before aren't pulled in. A folder has one rule, so another group gives up one that's added here.
    /// </summary>
    public static void ChangeFolders(GroupData data, SessionGroup group, IEnumerable<string> add, IEnumerable<string> remove, DateTimeOffset now)
    {
        foreach (var gone in remove.ToList()) group.Folders.RemoveAll(f => FolderPath.Same(gone, f.Path));
        foreach (var folder in add.Select(FolderPath.Normalise).OfType<string>().ToList())
        {
            if (group.Folders.Any(f => FolderPath.Same(folder, f.Path))) continue;
            group.Folders.Add(new GroupFolder { Path = folder, Since = now });
            foreach (var other in data.Groups.Where(g => g != group)) other.Folders.RemoveAll(f => FolderPath.Same(folder, f.Path));
        }
    }

    /// <summary>Makes a group's folder rule exactly these folders. One already in it keeps its start date.</summary>
    public static void SetFolders(GroupData data, SessionGroup group, IReadOnlyCollection<string> folders, DateTimeOffset now) =>
        ChangeFolders(data, group, folders, group.Folders.Select(f => f.Path).Where(p => !folders.Any(w => FolderPath.Same(w, p))), now);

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

    /// <summary>
    /// Puts terminals in a group, or takes them out (null). <c>From</c> is the group that holds one now: only that group's
    /// entry is moved, just as it is there. Without it the terminal is new to groups and is added, even beside one that
    /// looks the same, because two alike can both be open (<see cref="MatchLive"/> pairs them off one to one).
    /// </summary>
    public static int MoveTerminals(GroupData data, IEnumerable<(SnapshotTerminal Terminal, string? From)> terminals, string? groupId)
    {
        var target = data.Find(groupId);
        if (groupId != null && target == null) return 0;
        int moved = 0;
        foreach (var (terminal, from) in terminals)
        {
            if (from != null && from == groupId) continue; // already there
            var entry = terminal;
            if (data.Find(from) is { } source && source.Terminals.FindIndex(t => SameTerminal(t, terminal)) is var i and >= 0)
            {
                entry = source.Terminals[i];
                source.Terminals.RemoveAt(i);
            }
            else if (target == null) continue;
            target?.Terminals.Add(entry);
            moved++;
        }
        return moved;
    }
}
