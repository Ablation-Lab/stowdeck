using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shapes;
using Stowdeck.Models;
using Stowdeck.Services;
using Stowdeck.ViewModels;

namespace Stowdeck;

/// <summary>
/// Groups on the Current tab: folding, moving sessions and terminals, the group box, and each heading's buttons. Every
/// change goes through <see cref="GroupStore.Update"/>, and none of them touches a session.
/// </summary>
public partial class MainWindow
{
    private readonly GroupStore _groups;
    /// <summary>Sessions seen open since Stowdeck started, to tell when one has just closed.</summary>
    private readonly HashSet<string> _seenOpen = new(StringComparer.OrdinalIgnoreCase);
    private string? _groupSaveProblem;

    private IEnumerable<GroupHeadingRow> Headings => _currentItems.OfType<GroupHeadingRow>();

    // ------------------------------------------------------------ gathering the list (off the UI thread)

    /// <summary>A read-only scan, the groups brought in step with it, and the list built from both.</summary>
    private (List<IListRow> Rows, List<RunningEntry> Running) GatherCurrent()
    {
        var running = SessionQueries.GetRunning(_scanner, _store);
        var open = running.Where(e => SessionStore.IsValidSessionId(e.Running.SessionId))
            .Select(e => new GroupMember(e.Running.SessionId!, e.ProjectDir, e.Running.Name ?? e.Info?.Title, e.Info?.Started ?? e.Running.StartedAt)).ToList();
        KeepGroupsInStep(open);
        var data = _groups.Current;
        var terminals = data.Groups.Any(g => g.Terminals.Count > 0) ? _terminalScanner.Scan() : new List<TerminalSession>();
        int days = data.Groups.Count > 0 ? CleanupNotice.ReadDays() : 0;
        var inputs = new CurrentListing.Inputs(data, running, ClosedMember, terminals, _names.Get, FolderProbe.Exists)
            { Cleanup = file => CleanupNotice.ForFile(file, days, DateTimeOffset.Now) };
        return (CurrentListing.Build(inputs), running);
    }

    private CurrentListing.ClosedSession ClosedMember(GroupSession entry)
    {
        var file = _store.FindFile(entry.Id, entry.Folder);
        return new CurrentListing.ClosedSession(file == null ? null : _store.GetSessionFromFile(file), file != null);
    }

    private void KeepGroupsInStep(IReadOnlyCollection<GroupMember> open)
    {
        try
        {
            _groups.Update(d => GroupRules.Maintain(d, open, (id, folder) => _store.GetSession(id, folder), _seenOpen, DateTimeOffset.Now));
            _groupSaveProblem = null;
        }
        catch (GroupsUnreadableException) { } // shown above the list (GroupStore.Problem)
        catch (Exception ex)
        {
            if (_groupSaveProblem != ex.Message) App.Log(ex); // once, not every ten seconds
            _groupSaveProblem = ex.Message;
        }
    }

    /// <summary>What the Current tab says about groups: a problem with the file, the hint while there are none, and Fold all.</summary>
    private void ShowGroupState()
    {
        var problem = _groups.Problem ?? (_groupSaveProblem == null ? null : "Your groups couldn't be saved: " + _groupSaveProblem);
        GroupProblem.Text = problem ?? "";
        GroupProblem.Visibility = problem == null ? Visibility.Collapsed : Visibility.Visible;
        bool any = Headings.Any();
        GroupHint.Visibility = !any && problem == null && _currentItems.Count > 0 && _query.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        FoldAllButton.Visibility = any && TabCurrent.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        FoldAllButton.Content = Headings.All(h => h.IsFolded) ? "Unfold all groups" : "Fold all groups";
    }

    /// <summary>Saves a change to the groups and shows it. False (with a message) if it couldn't be saved.</summary>
    private bool ChangeGroups(Func<GroupData, bool> change)
    {
        try
        {
            _groups.Update(change);
            _ = RefreshCurrentAgainAsync();
            return true;
        }
        catch (Exception ex)
        {
            if (ex is not GroupsUnreadableException) App.Log(ex);
            Ask(Message.Note("Couldn't change your groups", ex.Message));
            return false;
        }
    }

    // ------------------------------------------------------------ folding

    internal void Fold(GroupHeadingRow heading)
    {
        SetFolded(new[] { heading }, !heading.IsFolded);
    }

    private void SetFolded(IReadOnlyCollection<GroupHeadingRow> headings, bool fold)
    {
        var ids = headings.Select(h => h.Id).ToHashSet();
        try
        {
            _groups.Update(d =>
            {
                bool changed = false;
                foreach (var g in d.Groups.Where(g => ids.Contains(g.Id) && g.Folded != fold)) { g.Folded = fold; changed = true; }
                if (ids.Contains(null) && d.NotInGroupFolded != fold) { d.NotInGroupFolded = fold; changed = true; }
                return changed;
            });
        }
        catch (Exception ex) { App.Log(ex); } // it still folds, just isn't remembered
        foreach (var h in headings) h.SetFolded(fold);
        foreach (var r in _currentItems.OfType<SessionRow>().Where(r => ids.Contains(r.GroupId))) r.GroupFolded = fold;
        ShowGroupState();
    }

    private void Fold_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: GroupHeadingRow h }) Fold(h);
    }

    private void FoldAll_Click(object sender, RoutedEventArgs e) => SetFolded(Headings.ToList(), !Headings.All(h => h.IsFolded));

    // ------------------------------------------------------------ moving

    private static GroupMember? MemberOf(object row) => row is SessionRow { NameableSessionId: { } id } s ? new GroupMember(id, s.ProjectFolder, s.MainLabel) : null;

    private static SnapshotTerminal? TerminalOf(object row) => row switch
    {
        GroupTerminalRow g => g.Saved,
        TerminalRow { CanSave: true } t => TerminalCommands.ToSnapshot(t.Session),
        _ => null,
    };

    /// <summary>The group a row is in now, wherever the row is shown.</summary>
    private SessionGroup? GroupOfRow(object row, GroupData data) =>
        MemberOf(row) is { } m ? GroupRules.GroupOf(data, m.Id)
        : row is GroupTerminalRow g ? data.Find(g.GroupId)
        : row is TerminalRow t ? data.Find(t.GroupId) : null;

    private void MoveTo(IReadOnlyCollection<object> rows, string? groupId)
    {
        var members = rows.Select(MemberOf).OfType<GroupMember>().ToList();
        // A running terminal that a group already holds is moved as that entry, not added a second time.
        var data = _groups.Current;
        var terminals = rows.Select(r => r is TerminalRow t ? SavedFor(t, data) ?? TerminalOf(t) : TerminalOf(r)).OfType<SnapshotTerminal>().ToList();
        int n = members.Count + terminals.Count;
        if (n == 0) return;
        bool Change(GroupData d) => GroupRules.Move(d, members, groupId, DateTimeOffset.Now) | GroupRules.MoveTerminals(d, terminals, groupId);
        if (!ChangeGroups(Change)) return;
        if (groupId != null && _groups.Current.Find(groupId) == null) { SetAllStatus("That group isn't there any more"); return; }
        var what = n == 1 ? $"“{(rows.First() as IOpenableRow)?.MainLabel ?? terminals.FirstOrDefault()?.Label}”" : terminals.Count == 0 ? $"{n} sessions" : $"{n} rows";
        SetAllStatus(groupId == null ? $"Took {what} out of {(n == 1 ? "its group" : "their groups")}" : $"Moved {what} to {_groups.Current.Find(groupId)?.Name}");
    }

    private SnapshotTerminal? SavedFor(TerminalRow row, GroupData data) =>
        GroupRules.MatchTerminals(data, _terminalRows, r => TerminalCommands.ToSnapshot(r.Session)).FirstOrDefault(m => m.Live == row).Saved;

    /// <summary>The Move to group menu: the groups with their colours, a new one, or none.</summary>
    private void AddMoveMenu(ItemsControl menu, IReadOnlyList<object> rows)
    {
        var data = _groups.Current;
        var problem = _groups.Problem;
        bool movable = rows.Any(r => MemberOf(r) != null || TerminalOf(r) != null);
        var top = AddItem(menu, rows.Count > 1 ? $"Move {rows.Count} to group" : "Move to group", "", () => { }, movable && problem == null,
            problem ?? (movable ? null : rows.All(r => r is TerminalRow) ? "Its folder isn't known, so it can't be kept in a group" : "It has no session ID yet, so it can't be put in a group"));
        if (!top.IsEnabled) return;
        var now = rows.Select(r => GroupOfRow(r, data)?.Id).Distinct().ToList();
        foreach (var g in data.InOrder)
        {
            var id = g.Id;
            var item = AddItem(top, g.Name, "", () => MoveTo(rows, id));
            item.Icon = SwatchIcon(g.Colour);
            item.IsChecked = now.Count == 1 && now[0] == g.Id;
        }
        Divide(top);
        AddItem(top, "New group…", "", () => NewGroup(rows)).Icon = SwatchIcon(null);
        AddItem(top, "Take out of group", "", () => MoveTo(rows, null), now.Any(id => id != null)).Icon = SwatchIcon(null);
    }

    /// <summary>A small square in the group's colour, or the same space left empty so the names line up.</summary>
    private static Rectangle SwatchIcon(string? colour)
    {
        var r = new Rectangle { Width = 10, Height = 10, RadiusX = 3, RadiusY = 3, VerticalAlignment = VerticalAlignment.Center };
        Swatch.SetColour(r, colour == null ? "" : GroupColours.Resolve(colour));
        return r;
    }

    // ------------------------------------------------------------ the group box

    /// <summary>Asks for the group box's answers; replaced in tests.</summary>
    internal Func<GroupWindow, bool> ShowGroupBox { get; set; } = w => w.ShowDialog() == true;

    private void NewGroup_Click(object sender, RoutedEventArgs e) =>
        NewGroup(CurrentList.SelectedItems.Cast<object>().Where(r => r is SessionRow { NameableSessionId: not null } or GroupTerminalRow).ToList());

    private void NewGroup(IReadOnlyCollection<object> selected)
    {
        if (_groups.Problem is { } problem) { Ask(Message.Note("Groups can't be used right now", problem)); return; }
        var data = _groups.Current;
        var terminals = selected.Select(TerminalOf).OfType<SnapshotTerminal>().ToList();
        var box = new GroupWindow(null, Candidates(null, selected, data), GroupColours.Next(data.Groups.Select(g => g.Colour)), RuleElsewhere(data, null), terminals.Count);
        if (IsVisible) box.Owner = this;
        if (!ShowGroupBox(box)) return;
        if (ChangeGroups(d =>
            {
                var g = GroupRules.Create(d, box.GroupName, box.Colour);
                GroupRules.Move(d, box.Ticked.Select(c => c.Member), g.Id, DateTimeOffset.Now);
                GroupRules.MoveTerminals(d, terminals, g.Id);
                GroupRules.SetFolders(d, g, box.Folders, DateTimeOffset.Now);
                return true;
            }))
            SetAllStatus($"Created {box.GroupName}");
    }

    private void EditGroup(string id)
    {
        var data = _groups.Current;
        if (data.Find(id) is not { } group) return;
        var box = new GroupWindow(group, Candidates(group, Array.Empty<object>(), data), group.Colour, RuleElsewhere(data, group));
        if (IsVisible) box.Owner = this;
        if (!ShowGroupBox(box)) return;
        bool found = false;
        if (ChangeGroups(d =>
            {
                if (d.Find(id) is not { } g) return false;
                found = true;
                g.Name = box.GroupName;
                if (box.Colour != GroupColours.Resolve(g.Colour)) g.Colour = box.Colour;
                GroupRules.Move(d, box.Unticked.Select(c => c.Member), null, DateTimeOffset.Now);
                // Only the newly ticked: one a folder rule added stays rule-added unless you move it yourself.
                GroupRules.Move(d, box.Ticked.Select(c => c.Member).Where(m => GroupRules.GroupOf(d, m.Id) != g), id, DateTimeOffset.Now);
                GroupRules.SetFolders(d, g, box.Folders, DateTimeOffset.Now);
                return true;
            }))
            SetAllStatus(found ? $"Saved {box.GroupName}" : "That group isn't there any more");
    }

    /// <summary>The sessions the box offers: the group's own first, then what's selected and everything open.</summary>
    private List<GroupCandidate> Candidates(SessionGroup? group, IEnumerable<object> selected, GroupData data)
    {
        var picked = selected.OfType<SessionRow>().ToList();
        var own = _currentItems.OfType<CurrentRow>().Where(r => group != null && r.GroupId == group.Id);
        var open = _currentItems.OfType<CurrentRow>().Where(r => r.IsOpen);
        var list = new List<GroupCandidate>();
        foreach (var r in own.Concat<SessionRow>(picked).Concat(open))
        {
            if (MemberOf(r) is not { } m || list.Any(c => string.Equals(c.Member.Id, m.Id, StringComparison.OrdinalIgnoreCase))) continue;
            var now = GroupRules.GroupOf(data, m.Id);
            list.Add(new GroupCandidate
            {
                Member = m,
                Label = r.MainLabel,
                Tooltip = r.Tooltip,
                OtherGroup = now != null && now.Id != group?.Id ? now.Name : null,
                IsChecked = group != null ? now?.Id == group.Id : picked.Contains(r),
            });
        }
        return list;
    }

    private static Func<string, string?> RuleElsewhere(GroupData data, SessionGroup? except) =>
        folder => data.InOrder.FirstOrDefault(g => g.Id != except?.Id && g.Folders.Any(f => FolderPath.Same(f.Path, folder)))?.Name;

    // ------------------------------------------------------------ a heading's buttons and menu

    private async void OpenClosed_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: GroupHeadingRow { Id: { } id } }) await OpenGroupAsync(id);
    }

    /// <summary>
    /// Opens everything in a group that's closed. Terminals are listed first with their exact commands, as when a snapshot is
    /// opened, and only the ticked ones run.
    /// </summary>
    internal async Task OpenGroupAsync(string id)
    {
        if (_launching) { SetAllStatus("Still opening the previous sessions…"); return; }
        var rows = _currentItems.OfType<SessionRow>().Where(r => r.GroupId == id && !r.IsOpen && r.CanOpen).ToList();
        var items = rows.Select(r => r.ToLaunchItem()).OfType<LaunchItem>().ToList();
        var terminals = rows.OfType<GroupTerminalRow>().Select(r => r.Saved).ToList();
        if (terminals.Count > 0)
        {
            var dlg = new TerminalRunWindow(PlansFor(terminals, await LiveTerminalsAsync()), items.Count, "Open", "this group") { Owner = this };
            if (dlg.ShowDialog() != true) return;
            items.AddRange(InGroup(dlg.Items, _groups.Current.Find(id)));
        }
        if (await ReopenAsync(items, LaunchGuard.OpenGroup) != null) _ = RefreshCurrentAgainAsync();
    }

    private static List<LaunchItem> InGroup(IEnumerable<LaunchItem> items, SessionGroup? group) =>
        items.Select(i => i with { Group = LaunchGroup.From(group) }).ToList();

    /// <summary>
    /// Says which group's window each session belongs in, from the groups as they are now. A new session in a folder with a
    /// rule goes with the group it's about to join. Only Windows Terminal tabs use this.
    /// </summary>
    private List<LaunchItem> InGroupWindows(IEnumerable<LaunchItem> items)
    {
        var data = _groups.Current;
        return items.Select(i => i.Group != null || !i.IsClaude ? i : i with
        {
            Group = LaunchGroup.From(i.SessionId != null ? GroupRules.GroupOf(data, i.SessionId)
                : data.InOrder.FirstOrDefault(g => g.Folders.Any(f => FolderPath.Same(f.Path, i.ProjectDir)))),
        }).ToList();
    }

    private void SaveGroup_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: GroupHeadingRow { Id: { } id } }) SaveGroup(id);
    }

    /// <summary>Saves one group as a snapshot: its sessions (open and closed) and terminals. It's named after the group, like any snapshot of one group.</summary>
    private void SaveGroup(string id)
    {
        var candidates = new List<SaveCandidate>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in _currentItems.OfType<SessionRow>().Where(r => r.GroupId == id))
        {
            if (r is GroupTerminalRow t) candidates.Add(CandidateFor(t));
            else if (r is CurrentRow { FileGone: false, ProjectDir: not null } c && (c.Info == null || seen.Add(c.SessionId!)) && (c.IsOpen || c.CanOpen)) candidates.Add(CandidateFor(c, tick: true));
        }
        ShowSaveDialog(candidates);
    }

    private SaveCandidate CandidateFor(GroupTerminalRow t) => new()
    {
        ProjectDir = t.Saved.ProjectDir,
        Title = t.Saved.Label,
        Terminal = t.Saved,
        IsRunning = t.IsOpen,
        IsChecked = true,
        Group = GroupFor(t.GroupId),
    };

    private SnapshotGroup? GroupFor(string? groupId) => SnapshotGroup.From(_groups.Current.Find(groupId));

    private SaveCandidate CandidateFor(CurrentRow row, bool tick) => new()
    {
        SessionId = row.Info != null ? row.SessionId : null, // no transcript yet => it opens as a fresh session
        ProjectDir = row.ProjectDir!,
        Nickname = row.Nickname,
        Title = row.Info?.Title,
        Summary = row.Info?.LastPrompt,
        LastActive = row.LastActive,
        IsRunning = row.IsOpen,
        IsChecked = tick,
        Group = GroupFor(row.GroupId),
    };

    internal ContextMenu BuildGroupMenu(GroupHeadingRow h)
    {
        var menu = new ContextMenu();
        AddItem(menu, h.IsFolded ? "Unfold" : "Fold", "", () => Fold(h));
        if (h.Id is not { } id) return menu;
        var order = _groups.Current.InOrder.Select(g => g.Id).ToList();
        int at = order.IndexOf(id);
        Divide(menu);
        AddItem(menu, "Rename and edit…", "F2", () => EditGroup(id));
        AddItem(menu, "Move up", "", () => ChangeGroups(d => GroupRules.Shift(d, id, -1)), at > 0);
        AddItem(menu, "Move down", "", () => ChangeGroups(d => GroupRules.Shift(d, id, 1)), at >= 0 && at < order.Count - 1);
        Divide(menu);
        AddItem(menu, "Delete group…", "Del", () => DeleteGroup(id));
        return menu;
    }

    private void DeleteGroup(string id)
    {
        if (_groups.Current.Find(id) is not { } group) return;
        int n = group.Sessions.Count;
        var body = (n == 0 ? "It has no sessions in it." : $"Only the group goes. {(n == 1 ? "Its session isn't" : $"Its {n} sessions aren't")} touched: open windows stay open, and every conversation is kept.") +
                   (group.Terminals.Count > 0 ? $"\n\nThe {(group.Terminals.Count == 1 ? "terminal" : $"{group.Terminals.Count} terminals")} saved in it will be forgotten; ones that are running keep running." : "");
        if (Ask(Message.Confirm($"Delete the group “{group.Name}”?", body, "Delete group", safe: true)) != 0) return;
        if (ChangeGroups(d => d.Groups.RemoveAll(g => g.Id == id) > 0)) SetAllStatus($"Deleted the group {group.Name}. Its sessions weren't touched.");
    }

    private void RemoveFromGroup(SessionRow row)
    {
        if (row.NameableSessionId is { } id && ChangeGroups(d => GroupRules.Move(d, new[] { new GroupMember(id, null, null) }, null, DateTimeOffset.Now)))
            SetAllStatus($"Removed “{row.MainLabel}” from {row.GroupName ?? "its group"}");
    }

    /// <summary>Keys on a heading: Enter or Space folds it, Left and Right fold and unfold, F2 edits, Del deletes.</summary>
    private bool HeadingKey(GroupHeadingRow h, Key key)
    {
        switch (key)
        {
            case Key.Enter or Key.Space: Fold(h); return true;
            case Key.Left when !h.IsFolded: SetFolded(new[] { h }, true); return true;
            case Key.Right when h.IsFolded: SetFolded(new[] { h }, false); return true;
            case Key.F2 when h.Id != null: EditGroup(h.Id); return true;
            case Key.Delete when h.Id != null: DeleteGroup(h.Id); return true;
            default: return false;
        }
    }
}
